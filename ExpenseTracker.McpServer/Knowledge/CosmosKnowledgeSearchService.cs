using System.Net;
using System.Security.Cryptography;
using System.Text;
using ExpenseTracker.McpServer.Entities;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

namespace ExpenseTracker.McpServer.Knowledge;

public sealed class CosmosKnowledgeSearchService : IKnowledgeSearchService
{
    private const int DefaultLimit = 5;
    private const int MaximumLimit = 10;
    private const int ExpectedVectorDimensions = 768;

    private readonly Container _container;
    private readonly IEmbeddingGenerator _embeddingGenerator;
    private readonly MarkdownKnowledgeLoader _chunkLoader;
    private readonly ILogger<CosmosKnowledgeSearchService> _logger;
    private readonly double _minSimilarity;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private volatile bool _synced;

    public CosmosKnowledgeSearchService(
        CosmosClient cosmosClient,
        IEmbeddingGenerator embeddingGenerator,
        MarkdownKnowledgeLoader chunkLoader,
        IOptions<CosmosOptions> cosmosOptions,
        IOptions<KnowledgeOptions> knowledgeOptions,
        ILogger<CosmosKnowledgeSearchService> logger)
    {
        var cosmos = cosmosOptions.Value;
        _container = cosmosClient.GetContainer(cosmos.DatabaseName, cosmos.ContainerName);
        _embeddingGenerator = embeddingGenerator;
        _chunkLoader = chunkLoader;
        _logger = logger;
        _minSimilarity = knowledgeOptions.Value.MinSimilarity;

        _chunkLoader.KnowledgeChanged += () => _synced = false;
    }

    public async Task<IReadOnlyList<KnowledgeMatch>> SearchAsync(
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<KnowledgeMatch>();

        var resultLimit = Math.Clamp(limit <= 0 ? DefaultLimit : limit, 1, MaximumLimit);

        await EnsureSyncedAsync(cancellationToken);

        var queryEmbedding = await _embeddingGenerator.GenerateEmbeddingAsync(query, cancellationToken);
        if (queryEmbedding.Length != ExpectedVectorDimensions)
        {
            throw new InvalidOperationException(
                $"Query embedding dimension ({queryEmbedding.Length}) does not match {ExpectedVectorDimensions}.");
        }

        var sql = new QueryDefinition(
            "SELECT TOP @limit c.source, c.section, c.content, " +
            "VectorDistance(c.embedding, @queryVector) AS distance " +
            "FROM c " +
            "ORDER BY VectorDistance(c.embedding, @queryVector)")
            .WithParameter("@limit", resultLimit)
            .WithParameter("@queryVector", queryEmbedding);

        var matches = new List<KnowledgeMatch>();
        using var iterator = _container.GetItemQueryIterator<CosmosSearchResult>(sql);
        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var item in page)
            {
                // Cosmos DB VectorDistance with cosine returns distance [0, 2] where 0 = identical.
                var similarity = 1.0 - item.Distance;
                if (similarity >= _minSimilarity)
                {
                    matches.Add(new KnowledgeMatch(
                        item.Source,
                        item.Section,
                        item.Content,
                        Math.Round(similarity, 4)));
                }
            }
        }

        return matches;
    }

    private async Task EnsureSyncedAsync(CancellationToken cancellationToken)
    {
        if (_synced) return;

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (_synced) return;

            var chunks = await _chunkLoader.GetChunksAsync(cancellationToken);
            if (chunks.Count == 0)
            {
                _synced = true;
                return;
            }

            var existing = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var iterator = _container.GetItemQueryIterator<CosmosHashRecord>(
                "SELECT c.id, c.source FROM c"))
            {
                while (iterator.HasMoreResults)
                {
                    var page = await iterator.ReadNextAsync(cancellationToken);
                    foreach (var doc in page)
                        existing[doc.Id] = doc.Source;
                }
            }

            var desired = chunks
                .Select(c => new { Chunk = c, Hash = ComputeContentHash(c) })
                .ToList();

            var desiredHashes = desired.Select(d => d.Hash).ToHashSet(StringComparer.Ordinal);

            var deletedCount = 0;
            foreach (var (id, source) in existing)
            {
                if (!desiredHashes.Contains(id))
                {
                    try
                    {
                        await _container.DeleteItemAsync<CosmosKnowledgeDocument>(
                            id, new PartitionKey(source), cancellationToken: cancellationToken);
                        deletedCount++;
                    }
                    catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { }
                }
            }

            var insertedCount = 0;
            foreach (var item in desired)
            {
                if (existing.ContainsKey(item.Hash))
                    continue;

                var embedding = await _embeddingGenerator.GenerateEmbeddingAsync(
                    $"{item.Chunk.Source} | {item.Chunk.Section}\n\n{item.Chunk.Content}",
                    cancellationToken);

                if (embedding.Length != ExpectedVectorDimensions)
                {
                    throw new InvalidOperationException(
                        $"Embedding dimension mismatch for '{item.Chunk.Source}': expected {ExpectedVectorDimensions}, got {embedding.Length}.");
                }

                var doc = new CosmosKnowledgeDocument
                {
                    Id = item.Hash,
                    Source = item.Chunk.Source,
                    Section = item.Chunk.Section,
                    Content = item.Chunk.Content,
                    ContentHash = item.Hash,
                    Embedding = embedding,
                    UpdatedAtUtc = DateTime.UtcNow
                };

                await _container.UpsertItemAsync(
                    doc, new PartitionKey(doc.Source), cancellationToken: cancellationToken);
                insertedCount++;
            }

            _synced = true;
            _logger.LogInformation(
                "Cosmos DB vector store synced: {TotalChunks} chunks ({Inserted} inserted, {Deleted} deleted).",
                desired.Count, insertedCount, deletedCount);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private static string ComputeContentHash(KnowledgeChunk chunk)
    {
        var payload = $"{chunk.Source}\n{chunk.Section}\n{chunk.Content}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes);
    }

    private sealed class CosmosHashRecord
    {
        [JsonProperty("id")] public string Id { get; init; } = string.Empty;
        [JsonProperty("source")] public string Source { get; init; } = string.Empty;
    }

    private sealed class CosmosSearchResult
    {
        [JsonProperty("source")] public string Source { get; init; } = string.Empty;
        [JsonProperty("section")] public string Section { get; init; } = string.Empty;
        [JsonProperty("content")] public string Content { get; init; } = string.Empty;
        [JsonProperty("distance")] public double Distance { get; init; }
    }

    private sealed class CosmosKnowledgeDocument
    {
        [JsonProperty("id")] public string Id { get; init; } = string.Empty;
        [JsonProperty("source")] public string Source { get; init; } = string.Empty;
        [JsonProperty("section")] public string Section { get; init; } = string.Empty;
        [JsonProperty("content")] public string Content { get; init; } = string.Empty;
        [JsonProperty("contentHash")] public string ContentHash { get; init; } = string.Empty;
        [JsonProperty("embedding")] public float[] Embedding { get; init; } = Array.Empty<float>();
        [JsonProperty("updatedAtUtc")] public DateTime UpdatedAtUtc { get; init; }
    }
}
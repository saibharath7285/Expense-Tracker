using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExpenseTracker.McpServer.Entities;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.McpServer.Knowledge;

/// <summary>
/// Stores and searches knowledge chunks in Azure Cosmos DB for NoSQL
/// using native vector indexing and similarity search.
/// </summary>
public sealed class CosmosKnowledgeSearchService : IKnowledgeSearchService
{
    private const int DefaultLimit = 5;
    private const int MaximumLimit = 10;
    private const int ExpectedVectorDimensions = 768;
    private const string ContainerId = "knowledge";
    private const string PartitionKey = "/source";

    private readonly Container _container;
    private readonly IEmbeddingGenerator _embeddingGenerator;
    private readonly MarkdownKnowledgeLoader _chunkLoader;
    private readonly ILogger<CosmosKnowledgeSearchService> _logger;
    private readonly double _minSimilarity;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private volatile bool _synced;

    public CosmosKnowledgeSearchService(
        CosmosClient cosmosClient,
        string databaseId,
        IEmbeddingGenerator embeddingGenerator,
        MarkdownKnowledgeLoader chunkLoader,
        IOptions<KnowledgeOptions> options,
        ILogger<CosmosKnowledgeSearchService> logger)
    {
        _embeddingGenerator = embeddingGenerator ?? throw new ArgumentNullException(nameof(embeddingGenerator));
        _chunkLoader = chunkLoader ?? throw new ArgumentNullException(nameof(chunkLoader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _minSimilarity = options.Value.MinSimilarity;

        var database = cosmosClient.GetDatabase(databaseId);
        _container = database.GetContainer(ContainerId);

        _chunkLoader.KnowledgeChanged += () => _synced = false;
    }

    public async Task<IReadOnlyList<KnowledgeMatch>> SearchAsync(
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<KnowledgeMatch>();
        }

        var resultLimit = Math.Clamp(
            limit <= 0 ? DefaultLimit : limit,
            1,
            MaximumLimit);

        await EnsureSyncedAsync(cancellationToken);

        var queryEmbedding = await _embeddingGenerator.GenerateEmbeddingAsync(query, cancellationToken);
        if (queryEmbedding.Length != ExpectedVectorDimensions)
        {
            throw new InvalidOperationException(
                $"Query embedding dimension ({queryEmbedding.Length}) does not match stored vector dimension ({ExpectedVectorDimensions}).");
        }

        return await QueryVectorMatchesAsync(queryEmbedding, resultLimit, cancellationToken);
    }

    private async Task EnsureSyncedAsync(CancellationToken cancellationToken)
    {
        if (_synced)
        {
            return;
        }

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (_synced)
            {
                return;
            }

            var chunks = await _chunkLoader.GetChunksAsync(cancellationToken);
            if (chunks.Count == 0)
            {
                _synced = true;
                return;
            }

            var existingHashes = await GetExistingHashesAsync(cancellationToken);
            var desired = chunks
                .Select(chunk => new
                {
                    Chunk = chunk,
                    Hash = ComputeContentHash(chunk)
                })
                .ToList();

            var desiredHashSet = desired.Select(d => d.Hash).ToHashSet(StringComparer.Ordinal);
            var staleHashes = existingHashes.Keys.Where(h => !desiredHashSet.Contains(h)).ToList();

            if (staleHashes.Count > 0)
            {
                foreach (var hash in staleHashes)
                {
                    try
                    {
                        var itemId = existingHashes[hash];
                        await _container.DeleteItemAsync<KnowledgeDocument>(
                            itemId.ToString(),
                            new PartitionKey(staleHashes.FirstOrDefault() ?? "unknown"),
                            cancellationToken: cancellationToken);
                    }
                    catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
                    {
                        // Already deleted
                    }
                }
            }

            var insertedCount = 0;
            foreach (var item in desired)
            {
                if (existingHashes.ContainsKey(item.Hash))
                {
                    continue;
                }

                var embedding = await _embeddingGenerator.GenerateEmbeddingAsync(
                    FormatChunkForEmbedding(item.Chunk),
                    cancellationToken);

                if (embedding.Length != ExpectedVectorDimensions)
                {
                    throw new InvalidOperationException(
                        $"Embedding dimension mismatch for '{item.Chunk.Source}': expected {ExpectedVectorDimensions}, got {embedding.Length}.");
                }

                var document = new KnowledgeDocument
                {
                    Id = Guid.NewGuid(),
                    Source = item.Chunk.Source,
                    Section = item.Chunk.Section,
                    Content = item.Chunk.Content,
                    ContentHash = item.Hash,
                    Embedding = embedding
                };

                await _container.CreateItemAsync(document, new PartitionKey(document.Source), cancellationToken: cancellationToken);
                insertedCount++;
            }

            _synced = true;

            _logger.LogInformation(
                "Cosmos DB vector store synced: {TotalChunks} chunks ({Inserted} inserted, {Deleted} deleted).",
                desired.Count,
                insertedCount,
                staleHashes.Count);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<IReadOnlyList<KnowledgeMatch>> QueryVectorMatchesAsync(
        float[] queryEmbedding,
        int limit,
        CancellationToken cancellationToken)
    {
        var queryText = $@"
            SELECT TOP @limit 
                c.source AS Source,
                c.section AS Section,
                c.content AS Content,
                VectorDistance(c.embedding, @queryVector) AS Similarity
            FROM c
            WHERE VectorDistance(c.embedding, @queryVector) > @minSimilarity
            ORDER BY VectorDistance(c.embedding, @queryVector)";

        var queryDefinition = new QueryDefinition(queryText)
            .WithParameter("@limit", limit)
            .WithParameter("@queryVector", queryEmbedding)
            .WithParameter("@minSimilarity", _minSimilarity);

        var matches = new List<KnowledgeMatch>();
        using var feedIterator = _container.GetItemQueryIterator<KnowledgeMatchResult>(queryDefinition);

        while (feedIterator.HasMoreResults)
        {
            var response = await feedIterator.ReadNextAsync(cancellationToken);
            foreach (var item in response)
            {
                matches.Add(new KnowledgeMatch(
                    item.Source,
                    item.Section,
                    item.Content,
                    Math.Round(item.Similarity, 4)));
            }
        }

        return matches;
    }

    private async Task<Dictionary<string, Guid>> GetExistingHashesAsync(CancellationToken cancellationToken)
    {
        var hashes = new Dictionary<string, Guid>(StringComparer.Ordinal);

        var query = new QueryDefinition("SELECT c.id, c.contentHash FROM c");
        using var feedIterator = _container.GetItemQueryIterator<ContentHashResult>(query);

        while (feedIterator.HasMoreResults)
        {
            var response = await feedIterator.ReadNextAsync(cancellationToken);
            foreach (var item in response)
            {
                if (!string.IsNullOrWhiteSpace(item.ContentHash))
                {
                    hashes[item.ContentHash.Trim()] = Guid.Parse(item.Id);
                }
            }
        }

        return hashes;
    }

    private static string FormatChunkForEmbedding(KnowledgeChunk chunk)
    {
        return $"{chunk.Source} | {chunk.Section}\n\n{chunk.Content}";
    }

    private static string ComputeContentHash(KnowledgeChunk chunk)
    {
        var payload = $"{chunk.Source}\n{chunk.Section}\n{chunk.Content}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes);
    }

    private sealed class KnowledgeDocument
    {
        public Guid Id { get; set; }
        public string Source { get; set; } = string.Empty;
        public string Section { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string ContentHash { get; set; } = string.Empty;
        public float[] Embedding { get; set; } = Array.Empty<float>();
    }

    private sealed class ContentHashResult
    {
        public string Id { get; set; } = string.Empty;
        public string ContentHash { get; set; } = string.Empty;
    }

    private sealed class KnowledgeMatchResult
    {
        public string Source { get; set; } = string.Empty;
        public string Section { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public double Similarity { get; set; }
    }
}

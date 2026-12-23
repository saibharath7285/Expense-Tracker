using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExpenseTracker.API.Entities.DBConstants;
using ExpenseTracker.McpServer.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ExpenseTracker.McpServer.Knowledge;

public sealed class PostgresKnowledgeSearchService : IKnowledgeSearchService
{
    private const int DefaultLimit = 5;
    private const int MaximumLimit = 10;
    private const int ExpectedVectorDimensions = 768;

    private readonly string _connectionString;
    private readonly IEmbeddingGenerator _embeddingGenerator;
    private readonly MarkdownKnowledgeLoader _chunkLoader;
    private readonly ILogger<PostgresKnowledgeSearchService> _logger;
    private readonly double _minSimilarity;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private volatile bool _synced;

    public PostgresKnowledgeSearchService(
        string connectionString,
        IEmbeddingGenerator embeddingGenerator,
        MarkdownKnowledgeLoader chunkLoader,
        IOptions<KnowledgeOptions> options,
        ILogger<PostgresKnowledgeSearchService> logger)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Connection string cannot be empty.", nameof(connectionString));
        }

        _connectionString = connectionString;
        _embeddingGenerator = embeddingGenerator;
        _chunkLoader = chunkLoader;
        _logger = logger;
        _minSimilarity = options.Value.MinSimilarity;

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

        var resultLimit = Math.Clamp(limit <= 0 ? DefaultLimit : limit, 1, MaximumLimit);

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

            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(cancellationToken);

            var existingHashes = await GetExistingHashesAsync(conn, cancellationToken);
            var desired = chunks
                .Select(chunk => new { Chunk = chunk, Hash = ComputeContentHash(chunk) })
                .ToList();

            var desiredHashSet = desired.Select(d => d.Hash).ToHashSet(StringComparer.Ordinal);
            var staleHashes = existingHashes.Where(h => !desiredHashSet.Contains(h)).ToList();

            if (staleHashes.Count > 0)
            {
                await DeleteStaleChunksAsync(conn, staleHashes, cancellationToken);
            }

            var insertedCount = 0;
            foreach (var item in desired)
            {
                if (existingHashes.Contains(item.Hash))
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

                await InsertChunkAsync(conn, item.Chunk, item.Hash, embedding, cancellationToken);
                insertedCount++;
            }

            _synced = true;

            _logger.LogInformation(
                "PostgreSQL pgvector store synced: {TotalChunks} chunks ({Inserted} inserted, {Deleted} deleted).",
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
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.SEARCH_KNOWLEDGE_CHUNKS, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        cmd.Parameters.AddWithValue("p_query_embedding_json", FormatVectorJson(queryEmbedding));
        cmd.Parameters.AddWithValue("p_limit", limit);
        cmd.Parameters.AddWithValue("p_min_similarity", _minSimilarity);

        var matches = new List<KnowledgeMatch>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            matches.Add(new KnowledgeMatch(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                Math.Round(reader.IsDBNull(3) ? 0d : reader.GetDouble(3), 4)));
        }

        return matches;
    }

    private static async Task<HashSet<string>> GetExistingHashesAsync(
        NpgsqlConnection conn,
        CancellationToken cancellationToken)
    {
        var hashes = new HashSet<string>(StringComparer.Ordinal);

        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.GET_KNOWLEDGE_CHUNK_HASHES, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            hashes.Add(reader.GetString(0).Trim());
        }

        return hashes;
    }

    private static async Task DeleteStaleChunksAsync(
        NpgsqlConnection conn,
        IReadOnlyList<string> staleHashes,
        CancellationToken cancellationToken)
    {
        foreach (var hash in staleHashes)
        {
            await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.DELETE_KNOWLEDGE_CHUNK_BY_HASH, conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("p_content_hash", hash);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task InsertChunkAsync(
        NpgsqlConnection conn,
        KnowledgeChunk chunk,
        string contentHash,
        float[] embedding,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.INSERT_KNOWLEDGE_CHUNK, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        cmd.Parameters.AddWithValue("p_source", chunk.Source);
        cmd.Parameters.AddWithValue("p_section", chunk.Section);
        cmd.Parameters.AddWithValue("p_content", chunk.Content);
        cmd.Parameters.AddWithValue("p_content_hash", contentHash);
        cmd.Parameters.AddWithValue("p_embedding_json", FormatVectorJson(embedding));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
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

    private static string FormatVectorJson(float[] vector)
    {
        var sb = new StringBuilder(vector.Length * 10 + 2);
        sb.Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(vector[i].ToString("G9", CultureInfo.InvariantCulture));
        }
        sb.Append(']');
        return sb.ToString();
    }
}
namespace ExpenseTracker.McpServer.Entities;

/// <summary>
/// Configuration options for Azure Cosmos DB connection.
/// </summary>
public sealed class CosmosOptions
{
    public const string SectionName = "Cosmos";

    /// <summary>
    /// Azure Cosmos DB account endpoint URI.
    /// Example: https://your-account.documents.azure.com:443/
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>
    /// Azure Cosmos DB account key (primary or secondary).
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Database name to use for storing knowledge chunks.
    /// Defaults to "ExpenseTrackerDb" if not specified.
    /// </summary>
    public string DatabaseName { get; set; } = "ExpenseTrackerDb";

    /// <summary>
    /// Container name for knowledge chunks.
    /// Defaults to "KnowledgeChunks" if not specified.
    /// </summary>
    public string ContainerName { get; set; } = "KnowledgeChunks";
}

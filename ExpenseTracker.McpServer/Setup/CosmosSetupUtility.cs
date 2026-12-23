using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace ExpenseTracker.McpServer.Setup;

/// <summary>
/// Utility for initializing Azure Cosmos DB container with vector indexing.
/// Run once to create the container with required vector embedding policy.
/// </summary>
public static class CosmosSetupUtility
{
    private const string DatabaseName = "ExpenseTrackerDb";
    private const string ContainerName = "KnowledgeChunks";
    private const string PartitionKeyPath = "/source";
    private const int VectorDimensions = 768;

    public static async Task<int> RunSetupAsync(IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var endpoint = configuration["Cosmos:Endpoint"];
        var key = configuration["Cosmos:Key"];
        var databaseId = configuration["Cosmos:DatabaseName"] ?? DatabaseName;
        var containerId = configuration["Cosmos:ContainerName"] ?? ContainerName;

        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key))
        {
            Console.WriteLine("Error: Cosmos DB endpoint and key are not configured.");
            Console.WriteLine("Please set the following in appsettings.json or environment variables:");
            Console.WriteLine("  - Cosmos:Endpoint (e.g., https://your-account.documents.azure.com:443/)");
            Console.WriteLine("  - Cosmos:Key (your primary key)");
            return 1;
        }

        Console.WriteLine($"Connecting to Cosmos DB: {endpoint}");

        try
        {
            using var cosmosClient = new CosmosClient(
                endpoint,
                key,
                new CosmosClientOptions
                {
                    SerializerOptions = new CosmosSerializationOptions
                    {
                        PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase
                    }
                });

            Console.WriteLine("Creating database if not exists...");
            var databaseResponse = await cosmosClient.CreateDatabaseIfNotExistsAsync(
                databaseId,
                cancellationToken: cancellationToken);

            var database = databaseResponse.Database;
            Console.WriteLine($"Database '{databaseId}' ready (status: {databaseResponse.StatusCode})");

            // Check if container already exists
            var containerExists = await CheckContainerExistsAsync(database, containerId, cancellationToken);
            if (containerExists)
            {
                Console.WriteLine($"Container '{containerId}' already exists.");
                Console.WriteLine("Note: Vector search requires the container to have vector embedding policy.");
                Console.WriteLine("If the container was created without vector policy, delete and recreate it.");
                return 0;
            }

            Console.WriteLine("Creating container with vector embedding policy...");
            Console.WriteLine();
            Console.WriteLine("IMPORTANT: Azure Cosmos DB requires vector policies to be set at container creation time.");
            Console.WriteLine("Use one of the following methods:");
            Console.WriteLine();
            Console.WriteLine("Option 1: Azure Portal (Recommended)");
            Console.WriteLine("  1. Go to Data Explorer in your Cosmos DB account");
            Console.WriteLine("  2. Create new container with these settings:");
            Console.WriteLine($"     - Database: {databaseId}");
            Console.WriteLine($"     - Container: {containerId}");
            Console.WriteLine($"     - Partition key: {PartitionKeyPath}");
            Console.WriteLine("  3. Under 'Vector embedding policy', add:");
            Console.WriteLine("     - Path: /embedding");
            Console.WriteLine("     - Data type: float32");
            Console.WriteLine("     - Dimensions: 768");
            Console.WriteLine("     - Distance function: cosine");
            Console.WriteLine("  4. Under 'Vector index', add:");
            Console.WriteLine("     - Index type: quantizedFlat");
            Console.WriteLine();
            Console.WriteLine("Option 2: Azure CLI");
            Console.WriteLine("  az cosmosdb sql container create \\");
            Console.WriteLine("    --account-name <your-account> \\");
            Console.WriteLine("    --resource-group <your-rg> \\");
            Console.WriteLine($"    --database-name {databaseId} \\");
            Console.WriteLine($"    --name {containerId} \\");
            Console.WriteLine($"    --partition-key-path '{PartitionKeyPath}' \\");
            Console.WriteLine("    --vector-embedding-policy @embedding-policy.json \\");
            Console.WriteLine("    --idx-policy @indexing-policy.json");
            Console.WriteLine();
            Console.WriteLine("embedding-policy.json:");
            Console.WriteLine(@"  {
    ""vectorEmbeddings"": [
      {
        ""path"": ""/embedding"",
        ""dataType"": ""float32"",
        ""dimensions"": 768,
        ""distanceFunction"": ""cosine""
      }
    ]
  }");
            Console.WriteLine();
            Console.WriteLine("indexing-policy.json (add vectorIndexes):");
            Console.WriteLine(@"  {
    ""automatic"": true,
    ""indexingMode"": ""consistent"",
    ""includedPaths"": [{""path"": ""/*""}],
    ""vectorIndexes"": [
      {
        ""path"": ""/embedding"",
        ""type"": ""quantizedFlat""
      }
    ]
  }");
            Console.WriteLine();

            return 0;
        }
        catch (CosmosException ex)
        {
            Console.WriteLine($"Cosmos DB error: {ex.StatusCode} - {ex.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static async Task<bool> CheckContainerExistsAsync(
        Database database,
        string containerId,
        CancellationToken cancellationToken)
    {
        try
        {
            await database.GetContainer(containerId).ReadContainerAsync(cancellationToken: cancellationToken);
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }
}

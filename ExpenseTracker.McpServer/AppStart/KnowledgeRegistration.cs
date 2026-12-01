using ExpenseTracker.McpServer.Entities;
using ExpenseTracker.McpServer.Knowledge;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.McpServer.AppStart;

public static class KnowledgeRegistration
{
    public static IServiceCollection RegisterKnowledgeServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<OllamaOptions>(configuration.GetSection(OllamaOptions.SectionName));
        services.Configure<GeminiEmbeddingOptions>(configuration.GetSection(GeminiEmbeddingOptions.SectionName));
        services.Configure<KnowledgeOptions>(configuration.GetSection(KnowledgeOptions.SectionName));
        services.Configure<CosmosOptions>(configuration.GetSection(CosmosOptions.SectionName));

        // Register embedding generator (comment/uncomment to switch between Gemini and Ollama, matching ServiceRegistration.cs)
        services.AddHttpClient<IEmbeddingGenerator, GeminiEmbeddingGenerator>((serviceProvider, httpClient) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<GeminiEmbeddingOptions>>().Value;
            httpClient.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
            httpClient.Timeout = TimeSpan.FromSeconds(options.EmbeddingTimeoutSeconds);
        });

        // services.AddHttpClient<IEmbeddingGenerator, OllamaEmbeddingGenerator>((serviceProvider, httpClient) =>
        // {
        //     var options = serviceProvider.GetRequiredService<IOptions<OllamaOptions>>().Value;
        //     if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpointUri) ||
        //         (endpointUri.Scheme != Uri.UriSchemeHttp && endpointUri.Scheme != Uri.UriSchemeHttps))
        //     {
        //         throw new InvalidOperationException($"Invalid Ollama endpoint: '{options.Endpoint}'.");
        //     }
        //
        //     httpClient.BaseAddress = new Uri(endpointUri, "/");
        //     httpClient.Timeout = TimeSpan.FromSeconds(options.EmbeddingTimeoutSeconds);
        // });

        // Register Markdown knowledge loader
        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<KnowledgeOptions>>().Value;
            var knowledgeDirectory = string.IsNullOrWhiteSpace(options.Path)
                ? Path.Combine(AppContext.BaseDirectory, "Knowledge")
                : options.Path;

            return new MarkdownKnowledgeLoader(
                knowledgeDirectory,
                serviceProvider.GetRequiredService<ILogger<MarkdownKnowledgeLoader>>());
        });

        // Register Cosmos DB client
        services.AddSingleton(serviceProvider =>
        {
            var cosmosOptions = serviceProvider.GetRequiredService<IOptions<CosmosOptions>>().Value;

            if (string.IsNullOrWhiteSpace(cosmosOptions.Endpoint) ||
                string.IsNullOrWhiteSpace(cosmosOptions.Key))
            {
                // Return null if Cosmos is not configured - will fall back to SQL
                return null!;
            }

            return new CosmosClient(
                cosmosOptions.Endpoint,
                cosmosOptions.Key,
                new CosmosClientOptions
                {
                    SerializerOptions = new CosmosSerializationOptions
                    {
                        PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase
                    }
                });
        });

        // Register knowledge search service (Cosmos DB or SQL Server fallback)
        services.AddSingleton<IKnowledgeSearchService>(serviceProvider =>
        {
            var cosmosClient = serviceProvider.GetService<CosmosClient>();
            var embeddingGenerator = serviceProvider.GetRequiredService<IEmbeddingGenerator>();
            var chunkLoader = serviceProvider.GetRequiredService<MarkdownKnowledgeLoader>();
            var knowledgeOptions = serviceProvider.GetRequiredService<IOptions<KnowledgeOptions>>();
            var cosmosOptionsMonitor = serviceProvider.GetRequiredService<IOptions<CosmosOptions>>();
            var cosmosOptions = cosmosOptionsMonitor.Value;

            // Use Cosmos DB if configured
            if (cosmosClient is not null &&
                !string.IsNullOrWhiteSpace(cosmosOptions.Endpoint) &&
                !string.IsNullOrWhiteSpace(cosmosOptions.Key))
            {
                var logger = serviceProvider.GetRequiredService<ILogger<CosmosKnowledgeSearchService>>();

                return new CosmosKnowledgeSearchService(
                    cosmosClient,
                    embeddingGenerator,
                    chunkLoader,
                    cosmosOptionsMonitor,
                    knowledgeOptions,
                    logger);
            }

            // Fall back to SQL Server
            var connectionString = serviceProvider.GetRequiredService<IConfiguration>()
                .GetConnectionString("AdventureWorksConnection")
                ?? throw new InvalidOperationException(
                    "Neither Cosmos DB nor SQL Server connection is configured. " +
                    "Configure CosmosDB (Cosmos:Endpoint, Cosmos:Key) or ensure 'AdventureWorksConnection' connection string exists.");

            var sqlLogger = serviceProvider.GetRequiredService<ILogger<SqlKnowledgeSearchService>>();

            return new SqlKnowledgeSearchService(
                connectionString,
                embeddingGenerator,
                chunkLoader,
                knowledgeOptions,
                sqlLogger);
        });

        return services;
    }
}

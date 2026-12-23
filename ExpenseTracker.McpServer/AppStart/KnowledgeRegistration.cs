using ExpenseTracker.McpServer.Entities;
using ExpenseTracker.McpServer.Knowledge;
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
        services.Configure<GeminiEmbeddingOptions>(configuration.GetSection(GeminiEmbeddingOptions.SectionName));
        services.Configure<KnowledgeOptions>(configuration.GetSection(KnowledgeOptions.SectionName));

        // Register Gemini as the default embedding generator
        services.AddHttpClient<IEmbeddingGenerator, GeminiEmbeddingGenerator>((serviceProvider, httpClient) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<GeminiEmbeddingOptions>>().Value;
            httpClient.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
            httpClient.Timeout = TimeSpan.FromSeconds(options.EmbeddingTimeoutSeconds);
        });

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

        // Register SQL Server vector knowledge search service
        services.AddSingleton<IKnowledgeSearchService>(serviceProvider =>
        {

            var embeddingGenerator = serviceProvider.GetRequiredService<IEmbeddingGenerator>();
            var chunkLoader = serviceProvider.GetRequiredService<MarkdownKnowledgeLoader>();
            var knowledgeOptions = serviceProvider.GetRequiredService<IOptions<KnowledgeOptions>>();

            var connectionString = serviceProvider.GetRequiredService<IConfiguration>()
                .GetConnectionString("AdventureWorksConnection")
                ?? throw new InvalidOperationException(
                    "SQL Server connection string 'AdventureWorksConnection' is not configured.");

            var sqlLogger = serviceProvider.GetRequiredService<ILogger<SqlKnowledgeSearchService>>();

            var config = serviceProvider.GetRequiredService<IConfiguration>();
            var provider = config["Database:Provider"] ?? "SqlServer";

            if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
            {
                var pgConnectionString = config.GetConnectionString("PostgresConnection")
                    ?? config.GetConnectionString("AdventureWorksConnection")
                    ?? throw new InvalidOperationException("PostgreSQL connection string is not configured.");

                var pgLogger = serviceProvider.GetRequiredService<ILogger<PostgresKnowledgeSearchService>>();
                return new PostgresKnowledgeSearchService(
                    pgConnectionString,
                    embeddingGenerator,
                    chunkLoader,
                    knowledgeOptions,
                    pgLogger);
            }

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

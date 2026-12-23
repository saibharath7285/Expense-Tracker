using ExpenseTracker.API.AppStart;
using ExpenseTracker.McpServer.AppStart;
using ExpenseTracker.McpServer.Setup;
using ExpenseTracker.McpServer.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

// Check for setup mode
if (args.Length > 0 && args[0] == "--setup-cosmos")
{
    var configuration = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: false)
        .Build();

    var exitCode = await CosmosSetupUtility.RunSetupAsync(configuration);
    Environment.Exit(exitCode);
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

if (string.IsNullOrEmpty(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://localhost:5005");
}

// 1. Wire database, repositories, services, and RAG knowledge services
builder.Services.RegisterDataContext(builder.Configuration);
builder.Services.RegisterRepositories();
builder.Services.RegisterServices();
builder.Services.RegisterKnowledgeServices(builder.Configuration);

// 2. Register MCP Server with stateless Streamable HTTP transport and tools
builder.Services.AddMcpServer()
    .WithHttpTransport(options =>
    {
        options.SessionMode = HttpServerSessionMode.Stateless;
    })
    .WithTools<ExpenseTrackerTools>()
    .WithTools<KnowledgeTools>();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapMcp("/mcp");

await app.RunAsync();
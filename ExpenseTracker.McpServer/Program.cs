using System.Security.Cryptography;
using System.Text;
using ExpenseTracker.API.AppStart;
using ExpenseTracker.McpServer.AppStart;
using ExpenseTracker.McpServer.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

AppContext.SetSwitch("Npgsql.EnableStoredProcedureCompatMode", true);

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
builder.Services.RegisterServices(builder.Configuration);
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

// Optional shared secret protection for /mcp when Mcp:ApiKey (Mcp__ApiKey) is configured
var configuredMcpApiKey = app.Configuration["Mcp:ApiKey"];
if (!string.IsNullOrWhiteSpace(configuredMcpApiKey))
{
    var expectedKeyBytes = Encoding.UTF8.GetBytes(configuredMcpApiKey);
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            if (!context.Request.Headers.TryGetValue("X-Mcp-Api-Key", out var providedKeyValues))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("Missing MCP API key.");
                return;
            }

            var providedKeyBytes = Encoding.UTF8.GetBytes(providedKeyValues.ToString());
            if (!CryptographicOperations.FixedTimeEquals(expectedKeyBytes, providedKeyBytes))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("Invalid MCP API key.");
                return;
            }
        }

        await next();
    });
}

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapMcp("/mcp");

await app.RunAsync();
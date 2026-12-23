using ExpenseTracker.API.AppStart;
using ExpenseTracker.API.Contracts;
using ExpenseTracker.API.Services;
using Microsoft.AspNetCore.HttpOverrides;

AppContext.SetSwitch("Npgsql.EnableStoredProcedureCompatMode", true);

var builder = WebApplication.CreateBuilder(args);

// Allow Angular frontend to call this API (configurable via Cors:AllowedOrigins)
var allowedOriginsRaw = builder.Configuration["Cors:AllowedOrigins"];
var defaultOrigins = new[] { "http://localhost:4200", "https://localhost:7150", "http://localhost:5150" };
var allowedOrigins = string.IsNullOrWhiteSpace(allowedOriginsRaw)
    ? defaultOrigins
    : allowedOriginsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular", policy =>
    {
        if (allowedOrigins.Length == 1 && allowedOrigins[0] == "*")
        {
            policy.AllowAnyOrigin()
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
        else
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
    });
});

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.RegisterDataContext(builder.Configuration);
builder.Services.RegisterRepositories();
builder.Services.RegisterServices(builder.Configuration);

var mcpServerUrl =
    builder.Configuration["Mcp:ServerUrl"]
    ?? builder.Configuration["Mcp:Endpoint"]
    ?? "http://localhost:5005/mcp";
var mcpApiKey = builder.Configuration["Mcp:ApiKey"];

builder.Services.AddSingleton<IMcpTestClient>(
    new McpTestClient(mcpServerUrl, mcpApiKey));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment() && allowedOrigins.Length == 1 && allowedOrigins[0] == "*")
{
    app.Logger.LogWarning("CORS is configured with wildcard '*' outside Development. Restrict Cors:AllowedOrigins to your frontend origin.");
}

// Configure the HTTP request pipeline.
var swaggerEnabled = app.Environment.IsDevelopment()
    || builder.Configuration.GetValue<bool>("Swagger:Enabled");

if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Expense Tracker API v1");
        c.RoutePrefix = string.Empty;
    });
}

if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseCors("AllowAngular");

app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapControllers();

app.Run();

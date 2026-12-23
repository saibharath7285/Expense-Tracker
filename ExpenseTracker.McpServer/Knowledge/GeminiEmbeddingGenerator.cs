using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExpenseTracker.McpServer.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.McpServer.Knowledge;

public sealed class GeminiEmbeddingGenerator : IEmbeddingGenerator
{
    private const int ExpectedDimensions = 768;

    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly ILogger<GeminiEmbeddingGenerator> _logger;

    public GeminiEmbeddingGenerator(
        HttpClient httpClient,
        IOptions<GeminiEmbeddingOptions> options,
        ILogger<GeminiEmbeddingGenerator> logger)
    {
        _httpClient = httpClient;
        _apiKey = !string.IsNullOrWhiteSpace(options.Value.ApiKey)
            ? options.Value.ApiKey
            : Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty;
        _model = string.IsNullOrWhiteSpace(options.Value.EmbeddingModel)
            ? "gemini-embedding-001"
            : options.Value.EmbeddingModel;
        _logger = logger;
    }

    public async Task<float[]> GenerateEmbeddingAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException(
                "Text is required to generate an embedding.",
                nameof(text));
        }

        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new InvalidOperationException(
                "Gemini API key is not configured. Set 'Gemini:ApiKey' in ExpenseTracker.McpServer User Secrets or GEMINI_API_KEY.");
        }

        var requestBody = new
        {
            content = new
            {
                parts = new[]
                {
                    new { text }
                }
            },
            outputDimensionality = ExpectedDimensions
        };

        var serializedRequest = JsonSerializer.Serialize(requestBody);
        using var requestContent = new StringContent(
            serializedRequest,
            Encoding.UTF8,
            "application/json");

        var url = $"v1beta/models/{_model}:embedContent";
        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = requestContent
        };
        requestMessage.Headers.Add("x-goog-api-key", _apiKey);

        using var response = await _httpClient.SendAsync(
            requestMessage,
            cancellationToken);

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError(
                "Gemini embedding request failed with status {StatusCode} for model {Model}: {Body}",
                response.StatusCode,
                _model,
                responseBody);

            throw new HttpRequestException(
                $"Gemini embedding request failed with status code {(int)response.StatusCode}.");
        }

        var embeddingResponse = JsonSerializer.Deserialize<GeminiEmbeddingResponse>(
            responseBody,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        var values = embeddingResponse?.Embedding?.Values;
        if (values is null || values.Length == 0)
        {
            throw new InvalidOperationException("Gemini returned no embedding values.");
        }

        return NormalizeL2(values);
    }

    private static float[] NormalizeL2(float[] vector)
    {
        double sumSquares = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            sumSquares += (double)vector[i] * vector[i];
        }

        var norm = Math.Sqrt(sumSquares);
        if (norm <= 0)
        {
            return vector;
        }

        var normalized = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++)
        {
            normalized[i] = (float)(vector[i] / norm);
        }

        return normalized;
    }

    private sealed class GeminiEmbeddingResponse
    {
        [JsonPropertyName("embedding")]
        public GeminiEmbeddingValues? Embedding { get; init; }
    }

    private sealed class GeminiEmbeddingValues
    {
        [JsonPropertyName("values")]
        public float[]? Values { get; init; }
    }
}

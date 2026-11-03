using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AgritechPortal.Services;

public class GeminiService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly List<string> _models;

    private const string ApiBase =
        "https://generativelanguage.googleapis.com/v1beta/models";

    private const int MaxAttemptsPerModel = 3;

    public GeminiService(HttpClient httpClient, IConfiguration config)
    {
        _httpClient = httpClient;
        _apiKey = config["Gemini:ApiKey"] ?? string.Empty;

        var primary  = config["Gemini:ModelId"] ?? "gemini-3.6-flash";
        var fallback = config["Gemini:FallbackModelId"] ?? "gemini-3.5-flash-lite";

        _models = new List<string> { primary };

        if (!string.IsNullOrWhiteSpace(fallback) && fallback != primary)
            _models.Add(fallback);

        if (string.IsNullOrWhiteSpace(_apiKey))
            Console.WriteLine("⚠️  Gemini API key missing — AI calls will return empty.");
    }

    // Warm-up entry point used by Program.cs
    public Task<string> GetChatResponse(string prompt)
        => ChatAsync(null, prompt);

    public Task<string> ChatAsync(
        string? systemPrompt,
        string userMessage,
        int? maxOutputTokens = null,
        double temperature = 0.3)
        => SendAsync(systemPrompt, userMessage, maxOutputTokens, temperature, jsonMode: false);

    public Task<string> ChatJsonAsync(
        string? systemPrompt,
        string userMessage,
        int? maxOutputTokens = null,
        double temperature = 0.1)
        => SendAsync(systemPrompt, userMessage, maxOutputTokens, temperature, jsonMode: true);

    private async Task<string> SendAsync(
        string? systemPrompt,
        string userMessage,
        int? maxOutputTokens,
        double temperature,
        bool jsonMode)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
            return string.Empty;

        foreach (var model in _models)
        {
            for (int attempt = 1; attempt <= MaxAttemptsPerModel; attempt++)
            {
                try
                {
                    var body = BuildRequestBody(
                        systemPrompt, userMessage, maxOutputTokens, temperature, jsonMode);

                    var json = JsonSerializer.Serialize(body);

                    using var request = new HttpRequestMessage(
                        HttpMethod.Post,
                        $"{ApiBase}/{model}:generateContent");

                    request.Headers.Add("x-goog-api-key", _apiKey);
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");

                    var sw = Stopwatch.StartNew();
                    using var response = await _httpClient.SendAsync(request);
                    var responseText = await response.Content.ReadAsStringAsync();
                    sw.Stop();

                    Console.WriteLine(
                        $"🕐 Gemini [{model}] responded in {sw.Elapsed.TotalSeconds:F1}s (HTTP {(int)response.StatusCode}, attempt {attempt}/{MaxAttemptsPerModel})");

                    if (response.IsSuccessStatusCode)
                        return ExtractText(responseText);

                    var status = (int)response.StatusCode;

                    if (status is 400 or 401 or 403)
                    {
                        Console.WriteLine($"⚠️ Gemini [{model}] fatal {status}: {Truncate(responseText, 300)}");
                        return string.Empty;
                    }

                    if (status == 404)
                    {
                        Console.WriteLine($"⚠️ Gemini [{model}] not found on this key, trying fallback...");
                        break; // next model
                    }

                    Console.WriteLine($"⚠️ Gemini [{model}] error {status}: {Truncate(responseText, 300)}");

                    if (attempt < MaxAttemptsPerModel)
                    {
                        var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1))
                                  + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 500));

                        Console.WriteLine($"⏳ Retrying [{model}] in {delay.TotalSeconds:F1}s...");
                        await Task.Delay(delay);
                    }
                }
                catch (TaskCanceledException)
                {
                    Console.WriteLine($"⚠️ Gemini [{model}] timeout (attempt {attempt}/{MaxAttemptsPerModel})");

                    if (attempt < MaxAttemptsPerModel)
                        await Task.Delay(TimeSpan.FromSeconds(attempt));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"⚠️ Gemini [{model}] exception: {ex.Message}");

                    if (attempt < MaxAttemptsPerModel)
                        await Task.Delay(TimeSpan.FromSeconds(attempt));
                }
            }
        }

        Console.WriteLine("❌ All Gemini models/attempts failed.");
        return string.Empty;
    }

    private static string ExtractText(string responseText)
    {
        using var doc = JsonDocument.Parse(responseText);

        if (!doc.RootElement.TryGetProperty("candidates", out var candidates)
            || candidates.GetArrayLength() == 0)
            return string.Empty;

        var first = candidates[0];

        if (!first.TryGetProperty("content", out var content)
            || !content.TryGetProperty("parts", out var parts))
            return string.Empty;

        var sb = new StringBuilder();

        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("thought", out var thought)
                && thought.ValueKind == JsonValueKind.True)
                continue;

            if (part.TryGetProperty("text", out var textElem))
                sb.Append(textElem.GetString());
        }

        return sb.ToString().Trim();
    }

    private static object BuildRequestBody(
        string? systemPrompt,
        string userMessage,
        int? maxOutputTokens,
        double temperature,
        bool jsonMode)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = temperature,

            // Gemini 3.x thinks by default. "low" cuts latency and token
            // usage without hurting farm Q&A quality.
            ["thinkingConfig"] = new { thinkingLevel = "low" }
        };

        if (maxOutputTokens.HasValue)
            generationConfig["maxOutputTokens"] = maxOutputTokens.Value;

        if (jsonMode)
            generationConfig["responseMimeType"] = "application/json";

        var body = new Dictionary<string, object>
        {
            ["contents"] = new object[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = userMessage } }
                }
            },
            ["generationConfig"] = generationConfig
        };

        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            body["systemInstruction"] = new
            {
                parts = new[] { new { text = systemPrompt } }
            };
        }

        return body;
    }

    private static string Truncate(string value, int max)
        => string.IsNullOrEmpty(value) || value.Length <= max
            ? value
            : value.Substring(0, max) + "…";
}
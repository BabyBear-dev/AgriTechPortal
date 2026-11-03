using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AgritechPortal.Data;
using AgritechPortal.Models;

namespace AgritechPortal.Services;

public class AIDecisionEngine
{
    private readonly HttpClient _httpClient;
    private readonly AppDbContext _db;
    private readonly ILogger<AIDecisionEngine> _logger;
    private readonly GeminiService _gemini;
    private readonly string _geminiModel;

    public AIDecisionEngine(
        HttpClient httpClient,
        AppDbContext db,
        ILogger<AIDecisionEngine> logger,
        IConfiguration config)
    {
        _httpClient = httpClient;
        _db = db;
        _logger = logger;
        _geminiModel = config["Gemini:ModelId"] ?? "gemini-3.6-flash";
        _gemini = new GeminiService(httpClient, config);
    }

    public async Task<Recommendation?> GenerateRecommendationAsync(int zoneId)
    {
        try
        {
            var zone = await _db.Zones
                .Include(z => z.SensorReadings)
                .FirstOrDefaultAsync(z => z.Id == zoneId);

            if (zone == null)
            {
                _logger.LogWarning("Zone {ZoneId} not found", zoneId);
                return null;
            }

            var latestReadings = zone.SensorReadings
                .GroupBy(r => r.ReadingType)
                .Select(g => g.OrderByDescending(r => r.Timestamp).First())
                .ToList();

            if (!latestReadings.Any())
            {
                _logger.LogWarning("No sensor data for zone {ZoneId}", zoneId);
                return null;
            }

            var readingsText = string.Join("\n", latestReadings.Select(r =>
                $"  - {r.ReadingType}: {r.Value}{r.Unit}"));

            var systemPrompt = "You output ONLY valid JSON. No markdown, no code fences, no explanation.";

            var prompt = $@"Analyze greenhouse sensor data and return JSON.

Crop: {zone.Crop}
Stage: {zone.GrowthStage}
Readings:
{readingsText}

Return exactly this JSON structure:
{{""title"": ""short title"", ""description"": ""actionable advice"", ""confidence"": 75, ""evidence"": [""sensor: value""], ""reasoning"": ""why""}}";

            var raw = await _gemini.ChatJsonAsync(
                systemPrompt,
                prompt,
                maxOutputTokens: 300,
                temperature: 0.1);

            if (string.IsNullOrEmpty(raw))
            {
                _logger.LogError("Gemini returned empty response for zone {ZoneId}", zoneId);
                return null;
            }

            int start = raw.IndexOf('{');
            int end = raw.LastIndexOf('}') + 1;
            if (start >= 0 && end > start)
                raw = raw.Substring(start, end - start);

            using var aiDoc = JsonDocument.Parse(raw);
            var root = aiDoc.RootElement;

            var rec = new Recommendation
            {
                ZoneId = zoneId,
                Title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "Recommendation" : "Recommendation",
                Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
                Confidence = root.TryGetProperty("confidence", out var c) ? c.GetInt32() : 50,
                Status = "pending",
                CreatedAt = DateTime.UtcNow
            };

            var evidence = root.TryGetProperty("evidence", out var ev)
                ? ev.EnumerateArray().Select(e => e.GetString() ?? "").ToList()
                : new List<string>();

            var reasoning = root.TryGetProperty("reasoning", out var re) ? re.GetString() ?? "" : "";

            rec.ActionParams = JsonSerializer.Serialize(new { evidence, reasoning });

            _db.Recommendations.Add(rec);
            await _db.SaveChangesAsync();

            _logger.LogInformation(
                "Generated recommendation for zone {ZoneId}: {Title} (model: {Model})",
                zoneId, rec.Title, _geminiModel);

            return rec;
        }
        catch (JsonException jex)
        {
            _logger.LogError(jex, "AI returned invalid JSON for zone {ZoneId}", zoneId);
            return null;
        }
        catch (TaskCanceledException)
        {
            _logger.LogError("AI timed out for zone {ZoneId}", zoneId);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate recommendation for zone {ZoneId}", zoneId);
            return null;
        }
    }
}
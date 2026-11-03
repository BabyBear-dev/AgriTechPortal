using AgritechPortal.Data;
using AgritechPortal.Services;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using Microsoft.AspNetCore.Authentication; // 👈 ADDED: Required for Authentication

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
        options.JsonSerializerOptions.WriteIndented = false;
    });
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// ============================================================
// HTTP clients
// ============================================================

builder.Services.AddHttpClient<AiAssistantService>(c =>
{
    c.Timeout = TimeSpan.FromMinutes(2);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("AgritechPortal/1.0 (school project)");
});

builder.Services.AddHttpClient<AIDecisionEngine>(c =>
{
    c.Timeout = TimeSpan.FromMinutes(2);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("AgritechPortal/1.0 (school project)");
});

builder.Services.AddHttpClient<WeatherApiService>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("AgritechPortal/1.0 (school project)");
});

builder.Services.AddHttpClient<WeatherSyncService>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("AgritechPortal/1.0 (school project)");
});

builder.Services.AddHttpClient<PerenualService>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("AgritechPortal/1.0 (school project)");
    c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});

// ============================================================
// Scoped services
// ============================================================

builder.Services.AddScoped<EmailService>();
builder.Services.AddScoped<AiAssistantService>();
builder.Services.AddScoped<WeatherSyncService>();
builder.Services.AddScoped<AIDecisionEngine>();
builder.Services.AddScoped<PredictiveHarvestService>();
builder.Services.AddScoped<DataIngestionService>();
builder.Services.AddScoped<WeatherApiService>();
builder.Services.AddScoped<FarmMemoryService>();

// ============================================================
// Authentication & Authorization
// ============================================================
// 👇 ADDED: This registers the custom header handler
builder.Services.AddAuthentication("HeaderAuth")
    .AddScheme<AuthenticationSchemeOptions, AgritechPortal.Auth.HeaderAuthenticationHandler>("HeaderAuth", null);

builder.Services.AddAuthorization();

// ============================================================
// CORS
// ============================================================

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(
            "http://localhost:3000",
            "http://127.0.0.1:5500",
            "http://localhost:5000",
            "http://localhost:5030",
            "https://wizard-sanitary-halved.ngrok-free.dev"
        )
        .AllowAnyHeader()
        .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors("AllowFrontend");
app.UseDefaultFiles();
app.UseStaticFiles();

// 👇 CHANGED: Replaced the old custom middleware with proper Auth setup
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// ============================================================
// Warm-up: Gemini + SearXNG + Perenual
// ============================================================
_ = Task.Run(async () =>
{
    var geminiKey       = app.Configuration["Gemini:ApiKey"] ?? "";
    var geminiModel     = app.Configuration["Gemini:ModelId"] ?? "gemini-3.6-flash"; 
    var searxngUrl      = app.Configuration["SearXNG:BaseUrl"] ?? "http://localhost:8888";
    var searxngEnabled  = app.Configuration.GetValue<bool>("SearXNG:Enabled", true);
    var perenualKey     = app.Configuration["Perenual:ApiKey"] ?? "";
    var perenualEnabled = app.Configuration.GetValue<bool>("Perenual:Enabled", true);
    const string userAgent = "AgritechPortal/1.0 (school project)";

    Console.WriteLine("─────────────────────────────────────────────");
    Console.WriteLine($"🤖 AI mode: Gemini ({geminiModel})");
    Console.WriteLine($"🌐 Web search: {(searxngEnabled ? $"ENABLED ({searxngUrl})" : "DISABLED")}");
    Console.WriteLine($"🌱 Perenual: {(perenualEnabled && !string.IsNullOrEmpty(perenualKey) ? "ENABLED" : "DISABLED (no key or disabled)")}");
    Console.WriteLine("─────────────────────────────────────────────");

    // 1. Gemini warm-up
    if (!string.IsNullOrEmpty(geminiKey))
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

            var gemini = new GeminiService(client, app.Configuration);

            var sw = Stopwatch.StartNew();
            await gemini.GetChatResponse("hi");
            sw.Stop();

            Console.WriteLine($"🔥 Gemini warm-up OK in {sw.Elapsed.TotalSeconds:F1}s (model: {geminiModel})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️  Gemini warm-up failed: {ex.Message}");
        }
    }
    else
    {
        Console.WriteLine("⚠️  No Gemini API key configured");
    }

    // 2. SearXNG check
    if (searxngEnabled)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

            var resp = await client.GetAsync($"{searxngUrl}/search?q=test&format=json");

            Console.WriteLine(resp.IsSuccessStatusCode
                ? $"🔥 SearXNG warm-up OK ({searxngUrl})"
                : $"⚠️  SearXNG HTTP {(int)resp.StatusCode} — check settings.yml has 'json' in formats");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️  SearXNG unreachable: {ex.Message}");
        }
    }

    // 3. Perenual check
    if (perenualEnabled && !string.IsNullOrEmpty(perenualKey))
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

            var sw = Stopwatch.StartNew();
            var resp = await client.GetAsync(
                $"https://perenual.com/api/species-list?key={perenualKey}&q=tomato");
            sw.Stop();

            Console.WriteLine(resp.IsSuccessStatusCode
                ? $"🔥 Perenual warm-up OK in {sw.Elapsed.TotalSeconds:F1}s"
                : $"⚠️  Perenual HTTP {(int)resp.StatusCode} — check API key or endpoint version");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️  Perenual unreachable: {ex.Message}");
        }
    }

    Console.WriteLine("─────────────────────────────────────────────");
});

app.Run();
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Luma.Infrastructure.Coach;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Foods;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Luma.Api.IntegrationTests;

public sealed class MutableClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
}

/// <summary>Stands in for USDA FoodData Central. Values are the USDA SR Legacy entry for raw bananas (fdcId 173944).</summary>
public sealed class FakeFoodProvider : IFoodDataProvider
{
    public string SourceName => FoodSources.Usda;

    public Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ExternalFood>>(query.Contains("banana", StringComparison.OrdinalIgnoreCase)
            ? [new ExternalFood(FoodSources.Usda, "173944", "SR Legacy", "Bananas, raw", null, null, null,
                new Dictionary<NutrientKind, double>
                {
                    [NutrientKind.EnergyKcal] = 89, [NutrientKind.Protein] = 1.09, [NutrientKind.Carbohydrate] = 22.8,
                    [NutrientKind.Fat] = 0.33, [NutrientKind.Fibre] = 2.6,
                })]
            : []);
}

public sealed class FakeCoach : ICoachModelClient
{
    public string? LastSystemPrompt { get; private set; }
    public IReadOnlyList<CoachTurn>? LastConversation { get; private set; }

    public Task<CoachModelReply> ReplyAsync(string systemPrompt, IReadOnlyList<CoachTurn> conversation, CancellationToken ct)
    {
        LastSystemPrompt = systemPrompt;
        LastConversation = conversation;
        return Task.FromResult(new CoachModelReply(CoachOutcome.Answered, "Try Greek yogurt with banana."));
    }
}

public sealed class LumaApiFactory : WebApplicationFactory<Program>
{
    public MutableClock Clock { get; } = new();
    public FakeCoach Coach { get; } = new();

    public const string ConnectionString = "Host=localhost;Port=5432;Database=luma_test;Username=luma";

    public LumaApiFactory()
    {
        // Fresh schema for every test run.
        using var db = new LumaDbContext(new DbContextOptionsBuilder<LumaDbContext>().UseNpgsql(ConnectionString).Options,
            Microsoft.AspNetCore.DataProtection.DataProtectionProvider.Create("reset"), TimeProvider.System);
        db.Database.EnsureDeleted();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Luma", ConnectionString);
        builder.UseSetting("Auth:SigningKey", "integration-tests-signing-key-0123456789abcdef");
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("DataProtection:KeysPath", Path.Combine(Path.GetTempPath(), "luma-test-keys"));
        builder.UseSetting("RateLimits:AuthPerMinute", "10000");
        builder.UseSetting("RateLimits:CoachPerMinute", "10000");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(Clock);
            s.RemoveAll<IFoodDataProvider>();
            s.AddSingleton<IFoodDataProvider, FakeFoodProvider>();
            s.RemoveAll<ICoachModelClient>();
            s.AddSingleton<ICoachModelClient>(Coach);
        });
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Registers a new user, signs in, and (optionally) grants consents.</summary>
    public async Task<HttpClient> NewUserAsync(bool healthConsent = true, bool aiConsent = false, string? language = null)
    {
        var client = CreateClient();
        if (language is not null) client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        var reg = await client.PostAsJsonAsync("/api/auth/register",
            new { email = $"user-{Guid.NewGuid():N}@example.test", password = "correct-horse-battery" }, Json);
        reg.EnsureSuccessStatusCode();
        var auth = await reg.Content.ReadFromJsonAsync<JsonElement>(Json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        if (healthConsent) (await client.PostAsJsonAsync("/api/consents", new { type = "HealthDataProcessing", granted = true }, Json)).EnsureSuccessStatusCode();
        if (aiConsent) (await client.PostAsJsonAsync("/api/consents", new { type = "AiCoach", granted = true }, Json)).EnsureSuccessStatusCode();
        return client;
    }

    public LumaDbContext CreateDbContext() => Services.CreateScope().ServiceProvider.GetRequiredService<LumaDbContext>();
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<LumaApiFactory>
{
    public const string Name = "api";
}

public static class Profiles
{
    /// <summary>30-year-old, 180 cm, 80 kg, moderately active, weight loss. Expected target 2350 kcal.</summary>
    public static object Metric(DateOnly today, object[]? flags = null, double heightCm = 180, string goal = "LoseWeight", int age = 30) => new
    {
        dateOfBirth = today.AddYears(-age),
        measurements = new { system = "Metric", heightCm, weightKg = 80 },
        physiologicalCalculationProfile = "Male",
        activityLevel = "ModeratelyActive",
        primaryGoal = goal,
        macroPreference = "Balanced",
        dietaryPattern = "Vegetarian",
        dietaryPreferences = new[] { "lactose_free" },
        allergies = new[] { "peanut" },
        safetyQuestionnaireCompleted = true,
        safetyFlags = flags ?? [],
    };
}

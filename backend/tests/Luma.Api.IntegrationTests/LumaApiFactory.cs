using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Luma.Infrastructure.Ai;
using Luma.Infrastructure.Coach;
using Luma.Nutrition.FoodLogging;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Email;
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

/// <summary>
/// Stands in for USDA FoodData Central. Banana values and portions are the USDA SR Legacy entry (fdcId 173944).
/// The other foods are fixed test fixtures.
/// </summary>
public sealed class FakeFoodProvider : IFoodDataProvider
{
    public string SourceCode => FoodSources.UsdaCode;
    public bool IsFallback => true;

    private static Dictionary<NutrientKind, double> N(double kcal, double p, double c, double f, double fibre) => new()
    {
        [NutrientKind.EnergyKcal] = kcal, [NutrientKind.Protein] = p, [NutrientKind.Carbohydrate] = c, [NutrientKind.Fat] = f, [NutrientKind.Fibre] = fibre,
    };

    public static readonly ExternalFood[] All =
    [
        new(FoodSources.UsdaCode, "173944", "SR Legacy", "Bananas, raw", null, BaseUnit.Gram, null, null, null, N(89, 1.09, 22.8, 0.33, 2.6), []),
        new(FoodSources.UsdaCode, "168878", "SR Legacy", "Rice, white, long-grain, regular, cooked", null, BaseUnit.Gram, null, null, null, N(130, 2.69, 28.17, 0.28, 0.4), []),
        new(FoodSources.UsdaCode, "171477", "SR Legacy", "Chicken, broilers or fryers, breast, meat only, cooked, grilled", null, BaseUnit.Gram, null, null, null, N(165, 31.02, 0, 3.57, 0), []),
        new(FoodSources.UsdaCode, "900002", "SR Legacy", "Kohlrabi, raw", null, BaseUnit.Gram, null, null, null, N(27, 1.7, 6.2, 0.1, 3.6), []),
        new(FoodSources.UsdaCode, "900001", "Survey (FNDDS)", "Salad, mixed greens", null, BaseUnit.Gram, null, null, null, N(20, 1.5, 3.6, 0.2, 2.0), []),
        new(FoodSources.UsdaCode, "2098640", "Branded", "ORANGE JUICE", "PRAIRIE FARMS", BaseUnit.Millilitre, "072730292413", 240, "8 OZA",
            N(46, 0.83, 10.83, 0, 0), [new ExternalPortion("1 serving (8 oza)", 240)]),
    ];

    public int SearchCalls { get; private set; }

    /// <summary>Simulates USDA rate limiting (HTTP 429).</summary>
    public bool Unavailable { get; set; }

    public Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct)
    {
        SearchCalls++;
        if (Unavailable) throw new HttpRequestException("Response status code does not indicate success: 429 (Too Many Requests).");
        var words = query.ToLowerInvariant().Split(' ', ',').Where(w => w.Length > 2).ToArray();
        return Task.FromResult<IReadOnlyList<ExternalFood>>(All
            .Where(f => words.Any(w => (f.Name + " " + f.Brand).ToLowerInvariant().Contains(w.TrimEnd('s')))).ToList());
    }

    public Task<IReadOnlyList<ExternalPortion>> GetPortionsAsync(string sourceFoodId, CancellationToken ct) => Unavailable
        ? throw new HttpRequestException("429")
        : Task.FromResult<IReadOnlyList<ExternalPortion>>(sourceFoodId == "173944"
            ? [new ExternalPortion("1 medium (7\" to 7-7/8\" long)", 118), new ExternalPortion("1 cup, sliced", 150)]
            : []);

    public Task<ExternalFood?> LookupBarcodeAsync(string barcode, CancellationToken ct) =>
        Task.FromResult(All.FirstOrDefault(f => f.Barcode is { } b && b.TrimStart('0') == barcode.TrimStart('0')));
}

/// <summary>Stands in for the AI. Returns a fixed interpretation; never returns nutrition values (it can't).</summary>
public sealed class FakeMealUnderstanding : IMealUnderstandingService
{
    public string? LastText { get; private set; }
    public byte[]? LastImage { get; private set; }
    private int calls;
    public int Calls => calls;

    /// <summary>When set, every call returns this outcome without a value (simulated AI failure).</summary>
    public AiOutcome? FailWith { get; set; }

    /// <summary>Simulated AI latency, so concurrent requests overlap.</summary>
    public TimeSpan Delay { get; set; }

    public async Task<AiResult<ParsedMeal>> ParseTextAsync(string text, string language, CancellationToken ct)
    {
        Interlocked.Increment(ref calls);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
        if (FailWith is { } fail) return new AiResult<ParsedMeal>(fail, null);
        return Parse(text);
    }

    private AiResult<ParsedMeal> Parse(string text)
    {
        LastText = text;
        if (text.Contains("arroz"))
        {
            // English name matches the USDA fixture perfectly; the Portuguese name only partly matches TACO.
            return (new AiResult<ParsedMeal>(AiOutcome.Ok, new ParsedMeal
            {
                MealType = "Lunch",
                Items = [new() { Name = "rice, white, long-grain, regular, cooked", LocalName = "arroz, branco, cozido", Quantity = 150, Unit = "g", Confidence = "high" }],
            }));
        }

        if (text.Contains("mango slices"))
        {
            return (new AiResult<ParsedMeal>(AiOutcome.Ok, new ParsedMeal
            {
                Items = [new() { Name = "mango, pulp, raw", Quantity = 3, Unit = "slice", EstimatedGrams = 120, Confidence = "medium" }],
            }));
        }

        if (text.Contains("breakfast"))
        {
            return (new AiResult<ParsedMeal>(AiOutcome.Ok, new ParsedMeal
            {
                MealType = "Breakfast",
                Items =
                [
                    new() { Name = "bread, whole wheat", Quantity = 2, Unit = "slice", Confidence = "high" },
                    new() { Name = "banana, raw", Quantity = 1, Unit = "portion", PortionDescription = "medium", Confidence = "high" },
                ],
            }));
        }

        var items = new List<ParsedMealItem>
        {
            new() { Name = "rice, white, cooked", Quantity = 100, Unit = "g", CookingMethod = "boiled", Confidence = "high" },
            new() { Name = "chicken breast, grilled", Quantity = 120, Unit = "g", CookingMethod = "grilled", Confidence = "high" },
            new() { Name = "salad, mixed greens", Quantity = 80, Unit = "g", CookingMethod = "raw", Confidence = "high" },
        };
        if (text.Contains("smoothie")) items.Add(new() { Name = "dragonfruit smoothie", Quantity = 1, Unit = "glass", Confidence = "medium" });
        if (text.Contains("weird")) items.Add(new() { Name = "mystery", Quantity = -5, Unit = "g" });
        return (new AiResult<ParsedMeal>(AiOutcome.Ok, new ParsedMeal { MealType = "lunch", Items = items }));
    }

    public async Task<AiResult<ParsedMeal>> AnalyzePhotoAsync(byte[] image, string mediaType, string language, CancellationToken ct)
    {
        Interlocked.Increment(ref calls);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
        if (FailWith is { } fail) return new AiResult<ParsedMeal>(fail, null);
        LastImage = image;
        return (new AiResult<ParsedMeal>(AiOutcome.Ok, new ParsedMeal
        {
            Items =
            [
                new() { Name = "bananas", Quantity = 120, Unit = "g", QuantityMin = 90, QuantityMax = 160, CookingMethod = "raw", Confidence = "medium" },
                new() { Name = "rice, white, cooked", Quantity = 150, Unit = "g", QuantityMin = 100, QuantityMax = 200, Confidence = "low", SeparateDish = true },
            ],
        }));
    }
}

public sealed class FakeCoach : ICoachModelClient
{
    public string? LastSystemPrompt { get; private set; }
    public IReadOnlyList<CoachTurn>? LastConversation { get; private set; }
    private int calls;
    public int Calls => calls;

    /// <summary>Outcome of the next replies (default Answered).</summary>
    public CoachOutcome Outcome { get; set; } = CoachOutcome.Answered;

    public const string DefaultReply = "Try Greek yogurt with banana.";

    /// <summary>Text of the next answered replies. Tests that change it set it back to <see cref="DefaultReply"/>.</summary>
    public string ReplyText { get; set; } = DefaultReply;

    public Task<CoachModelReply> ReplyAsync(string systemPrompt, IReadOnlyList<CoachTurn> conversation, CancellationToken ct)
    {
        Interlocked.Increment(ref calls);
        LastSystemPrompt = systemPrompt;
        LastConversation = conversation;
        return Task.FromResult(Outcome == CoachOutcome.Answered
            ? new CoachModelReply(CoachOutcome.Answered, ReplyText)
            : new CoachModelReply(Outcome, null));
    }
}

public sealed class FakeEmailSender : IEmailSender
{
    private readonly List<EmailMessage> sent = [];
    public bool Fail { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (Fail) throw new InvalidOperationException("SMTP down");
        lock (sent) sent.Add(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> To(string address)
    {
        lock (sent) return sent.Where(m => m.To == address).ToList();
    }
}

public sealed class LumaApiFactory : WebApplicationFactory<Program>
{
    public FakeEmailSender Email { get; } = new();
    public MutableClock Clock { get; } = new();
    public FakeCoach Coach { get; } = new();
    public FakeMealUnderstanding Ai { get; } = new();
    public FakeFoodProvider Foods { get; } = new();
    public string PhotoPath { get; } = Path.Combine(Path.GetTempPath(), "luma-test-photos-" + Guid.NewGuid().ToString("N"));

    public const string WebhookSecret = "Bearer test-webhook-secret";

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
        builder.UseSetting("RateLimits:AiPerMinute", "10000");
        builder.UseSetting("MembershipRules:FreeInteractionsPerNetworkPerDay", "1000000"); // every test client shares 127.0.0.1
        builder.UseSetting("Photos:Path", PhotoPath);
        builder.UseSetting("Photos:RunRetentionWorker", "false");
        builder.UseSetting("FoodDatasets:ImportOnStartup", "false");
        builder.UseSetting("RevenueCat:WebhookAuthorization", WebhookSecret);
        builder.UseSetting("Membership:AllowTestActivation", "true");
        builder.UseSetting("Membership:TestAccounts:0", TesterEmail);
        builder.UseSetting("Membership:AdsEnabled", "true"); // ad rules are tested; production default is off
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(Clock);
            s.RemoveAll<IFoodDataProvider>();
            s.AddSingleton<IFoodDataProvider>(Foods);
            s.RemoveAll<IMealUnderstandingService>();
            s.AddSingleton<IMealUnderstandingService>(Ai);
            s.RemoveAll<ICoachModelClient>();
            s.AddSingleton<ICoachModelClient>(Coach);
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender>(Email);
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

    /// <summary>Deletes the client's account, confirming with the password <see cref="NewUserAsync"/> uses.</summary>
    public static Task<HttpResponseMessage> DeleteAccountAsync(HttpClient client, string password = "correct-horse-battery") =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/me") { Content = JsonContent.Create(new { password }) });

    /// <summary>The one account allowed to use test activation in these tests.</summary>
    public const string TesterEmail = "tester@example.test";

    /// <summary>Signs in as <see cref="TesterEmail"/>, registering it the first time.</summary>
    public async Task<HttpClient> TesterAsync()
    {
        var client = CreateClient();
        var body = new { email = TesterEmail, password = "correct-horse-battery" };
        var res = await client.PostAsJsonAsync("/api/auth/register", body, Json);
        if (res.StatusCode == System.Net.HttpStatusCode.Conflict) res = await client.PostAsJsonAsync("/api/auth/login", body, Json);
        res.EnsureSuccessStatusCode();
        var auth = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        (await client.PostAsJsonAsync("/api/consents", new { type = "HealthDataProcessing", granted = true }, Json)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Makes the client's account Premium the way production does: a RevenueCat purchase webhook.</summary>
    public Task MakePremiumAsync(HttpClient client, int days = 7) => RevenueCatEventAsync(client, "INITIAL_PURCHASE", Clock.GetUtcNow().AddDays(days));

    /// <summary>Ends the client's Premium now (RevenueCat EXPIRATION).</summary>
    public Task EndPremiumAsync(HttpClient client) => RevenueCatEventAsync(client, "EXPIRATION", Clock.GetUtcNow());

    private async Task RevenueCatEventAsync(HttpClient client, string type, DateTimeOffset expires)
    {
        var token = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        var userId = token.Subject;
        var webhook = CreateClient();
        webhook.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", WebhookSecret);
        var now = Clock.GetUtcNow();
        var res = await webhook.PostAsJsonAsync("/api/webhooks/revenuecat", new
        {
            api_version = "1.0",
            @event = new
            {
                id = Guid.NewGuid().ToString(), type, environment = "PRODUCTION", app_user_id = userId,
                entitlement_ids = new[] { "premium" }, product_id = "luma_premium_monthly", store = "APP_STORE",
                event_timestamp_ms = now.ToUnixTimeMilliseconds(), expiration_at_ms = expires.ToUnixTimeMilliseconds(),
            },
        }, Json);
        res.EnsureSuccessStatusCode();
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
    /// <summary>30-year-old, 180 cm, 80 kg, moderately active, weight loss. Expected target 2260 kcal.</summary>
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

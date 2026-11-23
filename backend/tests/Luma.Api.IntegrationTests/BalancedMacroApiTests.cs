using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

/// <summary>
/// Balanced Macro Personalization Engine (spec v1.1) through the API.
/// Set LUMA_WRITE_EXAMPLES=&lt;folder&gt; to save the responses used in docs/balanced-macro/04-example-api-responses.md.
/// </summary>
[Collection(ApiCollection.Name)]
public class BalancedMacroApiTests(LumaApiFactory api)
{
    private static async Task<JsonElement> PutProfile(HttpClient c, object profile, string? example = null)
    {
        var res = await c.PutAsJsonAsync("/api/profile", profile, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
        await SaveExample(example, body.GetProperty("target"));
        return body;
    }

    private static async Task SaveExample(string? name, JsonElement body)
    {
        var folder = Environment.GetEnvironmentVariable("LUMA_WRITE_EXAMPLES");
        if (name is null || string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, name + ".json"),
            JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    private static object Profile(DateOnly today, object measurements, string macro = "Balanced", string? exerciseType = null,
        int? sessions = null, string sex = "Male", string activity = "ModeratelyActive", object[]? flags = null) => new
    {
        dateOfBirth = today.AddYears(-30),
        measurements,
        physiologicalCalculationProfile = sex,
        activityLevel = activity,
        primaryGoal = "LoseWeight",
        macroPreference = macro,
        exerciseType,
        exerciseSessionsPerWeek = sessions,
        safetyQuestionnaireCompleted = true,
        safetyFlags = flags ?? [],
    };

    [Fact]
    public async Task Target_IncludesValidatedMacroResult_AndHistoryKeepsIt()
    {
        var c = await api.NewUserAsync();
        var t = (await PutProfile(c, Profiles.Metric(api.Clock.Today), "balanced-default")).GetProperty("target");

        Assert.Equal(176, t.GetProperty("proteinGrams").GetInt32()); // 2.2 g/kg x 80 kg (rule set 2026.11.4)
        Assert.Equal(59, t.GetProperty("fatGrams").GetInt32()); // lowered from 30 % so carbohydrate reaches 45 %
        Assert.Equal(256, t.GetProperty("carbohydrateGrams").GetInt32()); // the remaining energy, 45 % of 2260
        Assert.Equal(25, t.GetProperty("fibreGrams").GetInt32());

        var m = t.GetProperty("macros");
        Assert.Equal("Balanced", m.GetProperty("strategy").GetString());
        Assert.Equal("AdjustedWithinRules", m.GetProperty("referenceStatus").GetString()); // fat moved to fit the carbohydrate reference
        Assert.True(m.GetProperty("isPrescriptive").GetBoolean());
        Assert.Equal(2259, m.GetProperty("macroEnergyKcal").GetInt32());
        var basis = m.GetProperty("proteinBasis");
        Assert.Equal(80, basis.GetProperty("referenceWeightKg").GetDouble());
        Assert.Equal("CurrentWeight", basis.GetProperty("method").GetString());
        Assert.Equal(2.2, basis.GetProperty("appliedGramsPerKg").GetDouble());
        Assert.Equal(45, m.GetProperty("carbohydrateReferencePercent").GetProperty("minimum").GetDouble());

        // GET current rebuilds the response from the stored calculation (CalculationHistory.ResultJson).
        var current = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json);
        Assert.Equal(m.GetRawText(), current.GetProperty("macros").GetRawText());
    }

    [Fact]
    public async Task ExerciseAndImperialReferenceWeight_ArePersonalisedAndStored()
    {
        var c = await api.NewUserAsync();
        await api.MakePremiumAsync(c); // non-Balanced strategies are Premium
        // 5 ft 9 in, 300 lb (BMI 44): a provided reference weight of 187.4 lb (85 kg).
        var body = await PutProfile(c, Profile(api.Clock.Today,
            new { system = "Imperial", heightFeet = 5, heightInches = 9, weightLb = 300, referenceWeightLb = 187.4 },
            macro: "HigherProtein", exerciseType: "Strength", sessions: 4), "higher-protein-strength-review");

        var profile = body.GetProperty("profile");
        Assert.Equal("Strength", profile.GetProperty("exerciseType").GetString());
        Assert.Equal(4, profile.GetProperty("exerciseSessionsPerWeek").GetInt32());
        Assert.Equal(85.0, profile.GetProperty("referenceWeightKg").GetDouble(), 1);
        Assert.Equal(187.4, profile.GetProperty("referenceWeightLb").GetDouble());

        var m = body.GetProperty("target").GetProperty("macros");
        Assert.Equal("Provided", m.GetProperty("proteinBasis").GetProperty("method").GetString());
        Assert.Equal(2.2, m.GetProperty("proteinBasis").GetProperty("appliedGramsPerKg").GetDouble());
        // 2.2 g/kg is already the maximum (rule set 2026.11.4), so training offers no higher review option.
        Assert.True(!m.TryGetProperty("proteinReview", out var review) || review.ValueKind == JsonValueKind.Null);
        Assert.DoesNotContain("protein_review_available", m.GetProperty("flags").EnumerateArray().Select(f => f.GetString()));

        var again = await c.GetFromJsonAsync<JsonElement>("/api/profile", Json);
        Assert.Equal("Strength", again.GetProperty("exerciseType").GetString());
    }

    [Fact]
    public async Task CarbohydrateOutsideReference_IsFlaggedAndExplained()
    {
        var c = await api.NewUserAsync();
        await api.MakePremiumAsync(c); // non-Balanced strategies are Premium
        var t = (await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 160, weightKg = 75 },
            macro: "HigherProtein", sex: "Female", activity: "Sedentary"), "carbohydrate-below-reference-adjusted")).GetProperty("target");

        var m = t.GetProperty("macros");
        Assert.Equal("AdjustedWithinRules", m.GetProperty("referenceStatus").GetString());
        Assert.Contains("carbohydrate_below_reference", m.GetProperty("flags").EnumerateArray().Select(f => f.GetString()));
        var codes = t.GetProperty("explanationCodes").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("carbohydrate_below_reference", codes);
        Assert.Contains("macro_alternative_fat", codes);
    }

    [Fact]
    public async Task InvalidReferenceWeight_ReturnsValidationError_NoTarget()
    {
        var c = await api.NewUserAsync();
        var t = (await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 180, weightKg = 80, referenceWeightKg = 120 }),
            "invalid-reference-weight")).GetProperty("target");

        Assert.Equal("InvalidInput", t.GetProperty("safetyStatus").GetString());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("dailyCalories").ValueKind);
        Assert.Equal(JsonValueKind.Null, t.GetProperty("macros").ValueKind);
        var error = t.GetProperty("validationErrors")[0];
        Assert.Equal("referenceWeight", error.GetProperty("field").GetString());
        Assert.Equal("implausible_for_height", error.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ExerciseSessionsWithoutType_IsUnsupported()
    {
        var c = await api.NewUserAsync();
        var t = (await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 180, weightKg = 80 }, sessions: 3)))
            .GetProperty("target");
        Assert.Equal("InvalidInput", t.GetProperty("safetyStatus").GetString());
        Assert.Equal("required_with_exercise_sessions", t.GetProperty("validationErrors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task ImplausibleExerciseFrequency_IsRejectedByTheApi()
    {
        var c = await api.NewUserAsync();
        var res = await c.PutAsJsonAsync("/api/profile",
            Profile(api.Clock.Today, new { system = "Metric", heightCm = 180, weightKg = 80 }, exerciseType: "Strength", sessions: 30), Json);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task SafetyFlag_GetsNoMacros()
    {
        var c = await api.NewUserAsync();
        var t = (await PutProfile(c, Profiles.Metric(api.Clock.Today, ["ChronicKidneyDisease"]), "referral-no-macros")).GetProperty("target");
        Assert.Equal("ReferralRecommended", t.GetProperty("safetyStatus").GetString());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("proteinGrams").ValueKind);
        Assert.Equal(JsonValueKind.Null, t.GetProperty("macros").ValueKind);
    }

    [Fact]
    public async Task Coach_ReceivesValidatedMacroResult_WithoutReferenceWeight()
    {
        var c = await api.NewUserAsync(aiConsent: true);
        await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 175, weightKg = 140, referenceWeightKg = 85 },
            exerciseType: "Strength", sessions: 3));

        var res = await c.PostAsJsonAsync("/api/coach/messages", new { messages = new[] { new { fromUser = true, text = "How much protein?" } } }, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var macros = (await res.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("contextUsed").GetProperty("officialMacros");
        await SaveExample("coach-official-macros", macros);
        Assert.Equal(187, macros.GetProperty("proteinGrams").GetInt32()); // 85 kg x 2.2 g/kg
        Assert.Equal("Provided", macros.GetProperty("referenceWeightMethod").GetString());
        Assert.True(macros.GetProperty("isPrescriptive").GetBoolean());

        var prompt = api.Coach.LastSystemPrompt!;
        Assert.Contains("\"officialMacros\"", prompt);
        Assert.Contains("recalculate it", prompt);
        Assert.DoesNotContain("referenceWeightKg", prompt);
        Assert.DoesNotContain("\"85", prompt);
    }

    // ------------------------------------------------------------------ Premium strategies

    private static async Task<JsonElement> Current(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json);

    private static string Strategy(JsonElement target) => target.GetProperty("macros").GetProperty("strategy").GetString()!;

    [Theory]
    [InlineData("HigherProtein")]
    [InlineData("LowerCarbohydrate")]
    [InlineData("HigherCarbohydrate")]
    public async Task FreeUser_CannotChooseAPremiumStrategy(string strategy)
    {
        var c = await api.NewUserAsync();
        await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 175, weightKg = 85 }));
        var res = await c.PutAsJsonAsync("/api/profile", Profile(api.Clock.Today, new { system = "Metric", heightCm = 175, weightKg = 85 }, macro: strategy), Json);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("premium_required", (await res.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("code").GetString());
        Assert.Equal("Balanced", (await c.GetFromJsonAsync<JsonElement>("/api/profile", Json)).GetProperty("macroPreference").GetString());
        Assert.Equal("Balanced", Strategy(await Current(c)));
    }

    [Fact]
    public async Task FreeUser_GetsBalanced_FirstProfileWithAPremiumStrategyIsRefused()
    {
        var c = await api.NewUserAsync();
        var res = await c.PutAsJsonAsync("/api/profile", Profile(api.Clock.Today, new { system = "Metric", heightCm = 175, weightKg = 85 }, macro: "LowerCarbohydrate"), Json);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/profile")).StatusCode); // nothing saved
    }

    [Fact]
    public async Task PremiumStrategy_FallsBackToBalancedWhenPremiumEnds_AndReturnsWithPremium()
    {
        var c = await api.NewUserAsync();
        var measurements = new { system = "Metric", heightCm = 175, weightKg = 85 };
        await api.MakePremiumAsync(c);
        var premium = (await PutProfile(c, Profile(api.Clock.Today, measurements, macro: "HigherProtein"))).GetProperty("target");
        Assert.Equal("HigherProtein", Strategy(premium));

        await api.EndPremiumAsync(c);
        var free = await Current(c);
        Assert.Equal("Balanced", Strategy(free));
        Assert.Contains("macro_strategy_requires_premium", free.GetProperty("explanationCodes").EnumerateArray().Select(e => e.GetString()));
        // Since rule set 2026.11.2 Balanced also starts at 1.6 g/kg, so the fallback is shown by the strategy, not by less protein.
        Assert.True(free.GetProperty("proteinGrams").GetInt32() <= premium.GetProperty("proteinGrams").GetInt32());
        // Calories don't depend on the strategy; macros still add up.
        Assert.Equal(premium.GetProperty("dailyCalories").GetInt32(), free.GetProperty("dailyCalories").GetInt32());

        // The choice is kept, and a Free user can still edit the rest of the profile without being blocked.
        Assert.Equal("HigherProtein", (await c.GetFromJsonAsync<JsonElement>("/api/profile", Json)).GetProperty("macroPreference").GetString());
        var edited = (await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 175, weightKg = 84 }, macro: "HigherProtein"))).GetProperty("target");
        Assert.Equal("Balanced", Strategy(edited));

        await api.MakePremiumAsync(c);
        Assert.Equal("HigherProtein", Strategy(await Current(c)));
    }

    [Fact]
    public async Task ServerRecalculates_TheClientCannotSupplyMacroValues()
    {
        var c = await api.NewUserAsync();
        await PutProfile(c, Profile(api.Clock.Today, new { system = "Metric", heightCm = 175, weightKg = 85 }));
        var before = await Current(c);
        // There is no endpoint that accepts target numbers; "calculate" takes no body values.
        var res = await c.PostAsJsonAsync("/api/nutrition/calculate", new { proteinGrams = 400, dailyCalories = 900, strategy = "HigherProtein" }, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var after = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(before.GetProperty("proteinGrams").GetInt32(), after.GetProperty("proteinGrams").GetInt32());
        Assert.Equal(before.GetProperty("dailyCalories").GetInt32(), after.GetProperty("dailyCalories").GetInt32());
        Assert.Equal("Balanced", Strategy(after));
    }
}

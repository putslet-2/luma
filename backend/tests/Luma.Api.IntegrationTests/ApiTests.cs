using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class TargetAndSafetyTests(LumaApiFactory api)
{
    private static async Task<JsonElement> Put(HttpClient c, object profile)
    {
        var res = await c.PutAsJsonAsync("/api/profile", profile, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("target");
    }

    [Fact] // Acceptance 1, 3, 4
    public async Task ValidProfile_GetsTarget_WithRange_AndConsistentMacros()
    {
        var c = await api.NewUserAsync();
        var t = await Put(c, Profiles.Metric(api.Clock.Today));

        Assert.Equal("Approved", t.GetProperty("safetyStatus").GetString());
        Assert.Equal(2260, t.GetProperty("dailyCalories").GetInt32());
        Assert.Equal(2150, t.GetProperty("minimumCaloriesInRange").GetInt32());
        Assert.Equal(2370, t.GetProperty("maximumCaloriesInRange").GetInt32());
        var energy = 4 * t.GetProperty("proteinGrams").GetInt32() + 4 * t.GetProperty("carbohydrateGrams").GetInt32() + 9 * t.GetProperty("fatGrams").GetInt32();
        Assert.InRange(energy, 2258, 2262);
        Assert.Equal("1.4.0", t.GetProperty("calculationVersion").GetString());
        Assert.Equal("2026.11.4-draft", t.GetProperty("ruleSetVersion").GetString());
        Assert.False(t.GetProperty("ruleSetClinicallyReviewed").GetBoolean());

        var current = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json);
        Assert.Equal(2260, current.GetProperty("dailyCalories").GetInt32());
        var history = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/history", Json);
        Assert.Equal(1, history.GetArrayLength());
    }

    [Fact]
    public async Task ImperialProfile_MatchesMetric()
    {
        var c = await api.NewUserAsync();
        var t = await Put(c, new
        {
            dateOfBirth = api.Clock.Today.AddYears(-30),
            measurements = new { system = "Imperial", heightFeet = 5, heightInches = 10.866, weightLb = 176.37 }, // 180 cm, 80 kg
            physiologicalCalculationProfile = "Male", activityLevel = "ModeratelyActive", primaryGoal = "LoseWeight",
            safetyQuestionnaireCompleted = true,
        });
        Assert.Equal(2260, t.GetProperty("dailyCalories").GetInt32());
        var profile = await c.GetFromJsonAsync<JsonElement>("/api/profile", Json);
        Assert.Equal("Imperial", profile.GetProperty("measurementSystem").GetString());
        Assert.Equal(176.4, profile.GetProperty("currentWeightLb").GetDouble());
    }

    [Theory] // Acceptance 2
    [InlineData("Pregnant")]
    [InlineData("EatingDisorderHistory")]
    public async Task UnsafeProfile_GetsNoTarget(string flag)
    {
        var c = await api.NewUserAsync();
        var t = await Put(c, Profiles.Metric(api.Clock.Today, [flag]));
        Assert.Equal("ReferralRecommended", t.GetProperty("safetyStatus").GetString());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("dailyCalories").ValueKind);
        Assert.Equal(JsonValueKind.Null, t.GetProperty("estimatedBmrKcal").ValueKind);
    }

    [Fact]
    public async Task Under18_GetsNoTarget() =>
        Assert.Equal("ReferralRecommended", (await Put(await api.NewUserAsync(), Profiles.Metric(api.Clock.Today, age: 16))).GetProperty("safetyStatus").GetString());

    [Fact]
    public async Task ImplausibleHeight_IsInvalid_NoTarget()
    {
        var t = await Put(await api.NewUserAsync(), Profiles.Metric(api.Clock.Today, heightCm: 400));
        Assert.Equal("InvalidInput", t.GetProperty("safetyStatus").GetString());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("dailyCalories").ValueKind);
    }

    [Fact]
    public async Task MixedUnits_AreRejected()
    {
        var c = await api.NewUserAsync();
        var res = await c.PutAsJsonAsync("/api/profile", new
        {
            measurements = new { system = "Metric", heightCm = 180, weightLb = 176 }, safetyQuestionnaireCompleted = true,
        }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact] // Acceptance 9
    public async Task Portuguese_Explanations()
    {
        var c = await api.NewUserAsync(language: "pt-BR");
        var t = await Put(c, Profiles.Metric(api.Clock.Today));
        Assert.Contains(t.GetProperty("explanation").EnumerateArray(), e => e.GetString()!.Contains("kcal/dia"));
    }

    [Fact]
    public async Task SafetyFlags_AreEncryptedAtRest()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profiles.Metric(api.Clock.Today, ["Pregnant"]));
        await using var db = api.CreateDbContext();
        var raw = await db.Database.SqlQueryRaw<string>("select safety_flags_encrypted as \"Value\" from health.profiles").ToListAsync();
        Assert.NotEmpty(raw);
        Assert.All(raw, v => Assert.DoesNotContain("Pregnant", v));
    }
}

[Collection(ApiCollection.Name)]
public class AccessControlTests(LumaApiFactory api)
{
    [Fact]
    public async Task NoToken_Is401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/dashboard")).StatusCode);

    [Fact]
    public async Task NoHealthConsent_Is403()
    {
        var c = await api.NewUserAsync(healthConsent: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).StatusCode);
    }

    [Fact]
    public async Task WithdrawnConsent_BlocksHealthEndpoints()
    {
        var c = await api.NewUserAsync();
        await c.PostAsJsonAsync("/api/consents", new { type = "HealthDataProcessing", granted = false }, Json);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task UsersCannotTouchEachOthersMealItems()
    {
        var a = await api.NewUserAsync();
        var b = await api.NewUserAsync();
        var food = (await a.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json))[0];
        var meal = await (await a.PostAsJsonAsync("/api/meals", new { date = api.Clock.Today, mealType = "Snack", items = new[] { new { foodId = food.GetProperty("id").GetGuid(), grams = 100 } } }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var itemId = meal.GetProperty("meal").GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/api/meals/items/{itemId}")).StatusCode);
    }
}

[Collection(ApiCollection.Name)]
public class FoodTrackingTests(LumaApiFactory api)
{
    [Fact] // Acceptance 5
    public async Task FoodEntries_UpdateDailyTotals_AndDashboard()
    {
        var c = await api.NewUserAsync();
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);
        var today = api.Clock.Today;

        var foods = await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json);
        var banana = foods.EnumerateArray().First(f => f.GetProperty("name").GetString() == "Bananas, raw");
        Assert.Equal("USDA FoodData Central", banana.GetProperty("source").GetString());
        Assert.True(banana.GetProperty("isVerifiedSource").GetBoolean());

        var meal = await (await c.PostAsJsonAsync("/api/meals", new { date = today, mealType = "Breakfast", items = new[] { new { foodId = banana.GetProperty("id").GetGuid(), grams = 120 } } }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var item = meal.GetProperty("meal").GetProperty("items")[0];
        Assert.Equal(106.8, item.GetProperty("calories").GetDouble()); // 89 kcal/100 g x 1.2

        // Second item in the same meal (exercises insert through navigation on an existing meal).
        await c.PostAsJsonAsync("/api/meals", new { date = today, mealType = "Breakfast", items = new[] { new { foodId = banana.GetProperty("id").GetGuid(), grams = 100 } } }, Json);
        var daily = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={today:yyyy-MM-dd}", Json);
        Assert.Equal(195.8, daily.GetProperty("totals").GetProperty("calories").GetDouble());

        // Correct the portion, then correct the values.
        var id = item.GetProperty("id").GetGuid();
        var patched = await (await c.PatchAsJsonAsync($"/api/meals/items/{id}", new { grams = 240 }, Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(213.6, patched.GetProperty("calories").GetDouble());
        var corrected = await (await c.PatchAsJsonAsync($"/api/meals/items/{id}", new { correctedValues = new { calories = 200, proteinGrams = 2, carbohydrateGrams = 50, fatGrams = 1, fibreGrams = 6 } }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(corrected.GetProperty("isUserCorrected").GetBoolean());

        var dash = await c.GetFromJsonAsync<JsonElement>($"/api/dashboard?date={today:yyyy-MM-dd}", Json);
        Assert.Equal(289.0, dash.GetProperty("consumed").GetProperty("calories").GetDouble());
        Assert.Equal(1971.0, dash.GetProperty("remainingCalories").GetDouble());
        Assert.Equal(2150, dash.GetProperty("target").GetProperty("minimumCaloriesInRange").GetInt32());
        Assert.Equal(5, dash.GetProperty("progress").GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/meals/items/{id}")).StatusCode);
        daily = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={today:yyyy-MM-dd}", Json);
        Assert.Equal(89.0, daily.GetProperty("totals").GetProperty("calories").GetDouble());

        var history = await c.GetFromJsonAsync<JsonElement>($"/api/meals/history?from={today.AddDays(-7):yyyy-MM-dd}&to={today:yyyy-MM-dd}", Json);
        Assert.Equal(1, history.GetArrayLength());
    }

    [Fact]
    public async Task UserFoods_AreLabelledUnverified()
    {
        var c = await api.NewUserAsync();
        var food = await (await c.PostAsJsonAsync("/api/foods", new { name = "Grandma's banana bread", energyKcalPer100g = 320, proteinPer100g = 5, carbohydratePer100g = 50, fatPer100g = 11, fibrePer100g = 2 }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.False(food.GetProperty("isVerifiedSource").GetBoolean());
        Assert.Equal("User-entered", food.GetProperty("source").GetString());
    }
}

[Collection(ApiCollection.Name)]
public class WeeklyReviewTests(LumaApiFactory api)
{
    /// <summary>Creates the profile <paramref name="daysAgo"/> days in the past, then logs data daily up to today.</summary>
    private async Task<HttpClient> UserWithHistory(int daysAgo, Func<int, double> weightOnDay)
    {
        // Sign up and create the profile "in the past", so the target's effective date is daysAgo days ago, then
        // sign in again today (tokens are checked against the same clock, so the old one has expired by now).
        var c = api.CreateClient();
        var credentials = new { email = $"user-{Guid.NewGuid():N}@example.test", password = "correct-horse-battery" };
        var realNow = api.Clock.Now;
        try
        {
            api.Clock.Now = realNow.AddDays(-daysAgo);
            var reg = await c.PostAsJsonAsync("/api/auth/register", credentials, Json);
            reg.EnsureSuccessStatusCode();
            c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
                (await reg.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString());
            (await c.PostAsJsonAsync("/api/consents", new { type = "HealthDataProcessing", granted = true }, Json)).EnsureSuccessStatusCode();
            (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();
        }
        finally
        {
            api.Clock.Now = realNow;
        }

        var login = await c.PostAsJsonAsync("/api/auth/login", credentials, Json);
        login.EnsureSuccessStatusCode();
        c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString());

        for (var i = daysAgo - 1; i >= 0; i--)
        {
            var date = api.Clock.Today.AddDays(-i);
            (await c.PostAsJsonAsync("/api/weight-entries", new { date, weight = weightOnDay(daysAgo - 1 - i), unit = "Metric" }, Json)).EnsureSuccessStatusCode();
            (await c.PutAsync($"/api/meals/days/{date:yyyy-MM-dd}/complete", null)).EnsureSuccessStatusCode();
        }

        return c;
    }

    [Fact] // Acceptance 6
    public async Task OneWeekWithBigChange_DoesNotProposeChange()
    {
        var c = await UserWithHistory(7, d => d == 6 ? 76 : 80);
        var review = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/weekly-review", Json);
        Assert.Equal("InsufficientData", review.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, review.GetProperty("proposal").ValueKind);
    }

    [Fact] // Acceptance 6, 7
    public async Task Plateau_ProposesChange_ThatRequiresConfirmation()
    {
        var c = await UserWithHistory(28, _ => 80);
        var review = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/weekly-review", Json);
        Assert.Equal("AdjustmentProposed", review.GetProperty("status").GetString());
        Assert.True(review.GetProperty("requiresUserConfirmation").GetBoolean());
        Assert.Equal(2160, review.GetProperty("proposal").GetProperty("proposedTarget").GetProperty("dailyCalories").GetInt32());

        // Nothing changes until the user accepts.
        Assert.Equal(2260, (await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json)).GetProperty("dailyCalories").GetInt32());

        // Asking again returns the same stored review rather than a new one.
        var again = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/weekly-review", Json);
        Assert.Equal(review.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());

        var id = review.GetProperty("id").GetGuid();
        var accepted = await c.PostAsync($"/api/nutrition/weekly-review/{id}/accept", null);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(2160, (await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json)).GetProperty("dailyCalories").GetInt32());

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/api/nutrition/weekly-review/{id}/accept", null)).StatusCode);
        var history = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/history", Json);
        Assert.Contains(history.EnumerateArray(), h => h.GetProperty("trigger").GetString() == "WeeklyReviewAccepted");
    }

    [Fact]
    public async Task RejectedProposal_KeepsTarget()
    {
        var c = await UserWithHistory(28, _ => 80);
        var review = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/weekly-review", Json);
        var id = review.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"/api/nutrition/weekly-review/{id}/reject", null)).StatusCode);
        Assert.Equal(2260, (await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json)).GetProperty("dailyCalories").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/api/nutrition/weekly-review/{id}/accept", null)).StatusCode);
    }

    [Fact]
    public async Task WeeklyProgress_IsReadOnly()
    {
        var c = await UserWithHistory(28, _ => 80);
        var progress = await c.GetFromJsonAsync<JsonElement>("/api/progress/weekly", Json);
        Assert.Equal(JsonValueKind.Null, progress.GetProperty("id").ValueKind);
        Assert.False(progress.GetProperty("requiresUserConfirmation").GetBoolean());
        Assert.Equal(4, progress.GetProperty("weeks").GetArrayLength());
    }
}

[Collection(ApiCollection.Name)]
public class CoachTests(LumaApiFactory api)
{
    private static object Ask(string text) => new { messages = new[] { new { fromUser = true, text } } };

    [Fact] // Acceptance 8
    public async Task Coach_ReceivesValidatedTargets_AndMinimisedContext()
    {
        var c = await api.NewUserAsync(aiConsent: true);
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);

        var res = await c.PostAsJsonAsync("/api/coach/messages", Ask("What could I have for dinner?"), Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(2260, body.GetProperty("contextUsed").GetProperty("officialTargets").GetProperty("dailyCalories").GetInt32());

        var prompt = api.Coach.LastSystemPrompt!;
        Assert.Contains("\"dailyCalories\":2260", prompt);
        Assert.Contains("peanut", prompt);
        Assert.Contains("Never calculate, estimate, adjust or suggest different calorie or macro targets", prompt);
        Assert.DoesNotContain("dateOfBirth", prompt);
        Assert.DoesNotContain("safetyFlags", prompt);
    }

    [Fact]
    public async Task Coach_ForReferralUser_HasNoCalorieTargets()
    {
        var c = await api.NewUserAsync(aiConsent: true);
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today, ["EatingDisorderHistory"]), Json);
        await c.PostAsJsonAsync("/api/coach/messages", Ask("How many calories should I eat?"), Json);
        var prompt = api.Coach.LastSystemPrompt!;
        Assert.Contains("\"officialTargets\":null", prompt);
        Assert.Contains("NO automated calorie or macro targets", prompt);
        Assert.DoesNotContain("EatingDisorder", prompt);
    }

    [Fact]
    public async Task Coach_RequiresAiConsent()
    {
        var c = await api.NewUserAsync(aiConsent: false);
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/api/coach/messages", Ask("hi"), Json)).StatusCode);
    }
}

[Collection(ApiCollection.Name)]
public class PrivacyTests(LumaApiFactory api)
{
    [Fact]
    public async Task DeletingTheAccount_NeedsThePassword()
    {
        var c = await api.NewUserAsync();
        var userId = (await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json)).GetProperty("account").GetProperty("id").GetGuid();
        Assert.False((await c.DeleteAsync("/api/me")).IsSuccessStatusCode); // no password at all (415/400)
        var wrong = await LumaApiFactory.DeleteAccountAsync(c, "not-my-password");
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode); // 403, so the app doesn't sign out on a typo
        Assert.Equal("password_incorrect", (await wrong.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("code").GetString());
        await using (var db = api.CreateDbContext()) Assert.True(await db.Accounts.AnyAsync(a => a.Id == userId));

        Assert.Equal(HttpStatusCode.NoContent, (await LumaApiFactory.DeleteAccountAsync(c)).StatusCode);
        await using (var db = api.CreateDbContext()) Assert.False(await db.Accounts.AnyAsync(a => a.Id == userId));
    }

    [Fact]
    public async Task ConsentToAnOlderPolicyVersion_IsAskedAgain()
    {
        var c = await api.NewUserAsync();
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();
        var userId = (await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json)).GetProperty("account").GetProperty("id").GetGuid();
        await using (var db = api.CreateDbContext())
        {
            await db.Consents.Where(x => x.UserId == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.PolicyVersion, "2025-01"));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/profile")).StatusCode);
        var consents = await c.GetFromJsonAsync<JsonElement>("/api/consents", Json);
        Assert.False(consents.EnumerateArray().Single(x => x.GetProperty("type").GetString() == "HealthDataProcessing").GetProperty("granted").GetBoolean());

        (await c.PostAsJsonAsync("/api/consents", new { type = "HealthDataProcessing", granted = true }, Json)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task HealthyWeightRange_FollowsAgeAndHeight_AndNeedsHealthConsent()
    {
        var c = await api.NewUserAsync();
        var today = api.Clock.Today;
        var adult = await (await c.PostAsJsonAsync("/api/nutrition/healthy-weight-range", new { dateOfBirth = today.AddYears(-36), heightCm = 168 }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(53, adult.GetProperty("minimumKg").GetDouble());
        Assert.Equal(70, adult.GetProperty("maximumKg").GetDouble());
        Assert.False(adult.GetProperty("olderAdult").GetBoolean());

        var older = await (await c.PostAsJsonAsync("/api/nutrition/healthy-weight-range", new { dateOfBirth = today.AddYears(-65), heightFeet = 5, heightInches = 6 }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(older.GetProperty("olderAdult").GetBoolean());
        Assert.Equal(22, older.GetProperty("minimumBmi").GetDouble());

        var teen = await c.PostAsJsonAsync("/api/nutrition/healthy-weight-range", new { dateOfBirth = today.AddYears(-16), heightCm = 168 }, Json);
        Assert.Equal(HttpStatusCode.NoContent, teen.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/nutrition/healthy-weight-range", new { dateOfBirth = today.AddYears(-36) }, Json)).StatusCode);

        // Nothing about the person was stored.
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/profile")).StatusCode);

        // Home shows the same range next to the goal, from the saved profile.
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(today, heightCm: 168, age: 36), Json);
        var weight = (await c.GetFromJsonAsync<JsonElement>($"/api/dashboard?date={today:yyyy-MM-dd}", Json)).GetProperty("home").GetProperty("weight");
        Assert.Equal(53, weight.GetProperty("healthyRange").GetProperty("minimumKg").GetDouble());
        Assert.Equal(70, weight.GetProperty("healthyRange").GetProperty("maximumKg").GetDouble());

        var noConsent = await api.NewUserAsync(healthConsent: false);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await noConsent.PostAsJsonAsync("/api/nutrition/healthy-weight-range", new { dateOfBirth = today.AddYears(-36), heightCm = 168 }, Json)).StatusCode);
    }

    [Fact]
    public async Task SecondWeighInOnTheSameDay_CorrectsTheFirst_AndCanBeDeleted()
    {
        var c = await api.NewUserAsync();
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);
        var first = await (await c.PostAsJsonAsync("/api/weight-entries", new { date = api.Clock.Today, weight = 87.6, unit = "Metric" }, Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(JsonValueKind.Null, first.GetProperty("previousWeightKg").ValueKind);

        var fixedEntry = await (await c.PostAsJsonAsync("/api/weight-entries", new { date = api.Clock.Today, weight = 78.6, unit = "Metric" }, Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(87.6, fixedEntry.GetProperty("previousWeightKg").GetDouble());
        Assert.Equal(first.GetProperty("id").GetGuid(), fixedEntry.GetProperty("id").GetGuid());

        var list = await c.GetFromJsonAsync<JsonElement>("/api/weight-entries", Json);
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal(78.6, list[0].GetProperty("weightKg").GetDouble());

        // A different day is a new entry.
        await c.PostAsJsonAsync("/api/weight-entries", new { date = api.Clock.Today.AddDays(-1), weight = 79, unit = "Metric" }, Json);
        Assert.Equal(2, (await c.GetFromJsonAsync<JsonElement>("/api/weight-entries", Json)).GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/weight-entries/{fixedEntry.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(1, (await c.GetFromJsonAsync<JsonElement>("/api/weight-entries", Json)).GetArrayLength());
    }

    [Fact]
    public async Task Export_ThenDelete_RemovesEverything()
    {
        var c = await api.NewUserAsync();
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = api.Clock.Today, weight = 80, unit = "Metric" }, Json);

        var export = await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json);
        Assert.Equal(1, export.GetProperty("weightEntries").GetArrayLength());
        Assert.Equal(1, export.GetProperty("calculationHistory").GetArrayLength());
        var userId = export.GetProperty("account").GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAccountAsync(c)).StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.Accounts.AnyAsync(a => a.Id == userId));
        Assert.False(await db.Profiles.AnyAsync(p => p.UserId == userId));
        Assert.False(await db.WeightEntries.AnyAsync(w => w.UserId == userId));
        Assert.False(await db.CalculationHistory.AnyAsync(h => h.UserId == userId));
        Assert.False(await db.AuditEvents.AnyAsync(a => a.UserId == userId));

        // The deleted account's token no longer works.
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/consents")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/consents", new { type = "HealthDataProcessing", granted = true }, Json)).StatusCode);
    }
}

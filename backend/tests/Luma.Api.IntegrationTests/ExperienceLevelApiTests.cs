using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

/// <summary>Beginner / Intermediate / Advanced and the first name: stored on the profile, presentation only.</summary>
[Collection(ApiCollection.Name)]
public class ExperienceLevelApiTests(LumaApiFactory api)
{
    private JsonObject Profile(object? extra = null)
    {
        var body = JsonSerializer.SerializeToNode(Profiles.Metric(api.Clock.Today), Json)!.AsObject();
        if (extra is not null)
            foreach (var (k, v) in JsonSerializer.SerializeToNode(extra, Json)!.AsObject()) body[k] = v?.DeepClone();
        return body;
    }

    private static async Task<JsonElement> Put(HttpClient c, JsonObject body)
    {
        var res = await c.PutAsJsonAsync("/api/profile", body, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>(Json);
    }

    private static async Task<JsonElement> GetProfile(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/profile", Json);

    [Fact]
    public async Task NewProfile_DefaultsToIntermediate_WithNoName()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile());
        var p = await GetProfile(c);
        Assert.Equal("Intermediate", p.GetProperty("experienceLevel").GetString());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("firstName").ValueKind);
    }

    [Fact]
    public async Task Onboarding_StoresTheChosenLevelAndName()
    {
        var c = await api.NewUserAsync();
        var saved = await Put(c, Profile(new { experienceLevel = "Beginner", firstName = "  Ana  " }));
        Assert.Equal("Beginner", saved.GetProperty("profile").GetProperty("experienceLevel").GetString());
        Assert.Equal("Ana", saved.GetProperty("profile").GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task EditingTheProfileWithoutThem_KeepsLevelAndName_EmptyNameRemovesIt()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile(new { experienceLevel = "Advanced", firstName = "Bia" }));
        await Put(c, Profile()); // an older app version that doesn't send them
        var p = await GetProfile(c);
        Assert.Equal("Advanced", p.GetProperty("experienceLevel").GetString());
        Assert.Equal("Bia", p.GetProperty("firstName").GetString());

        await Put(c, Profile(new { firstName = "" }));
        Assert.Equal(JsonValueKind.Null, (await GetProfile(c)).GetProperty("firstName").ValueKind);
    }

    [Fact]
    public async Task InvalidLevelOrLongName_AreRejected()
    {
        var c = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/profile", Profile(new { experienceLevel = "Expert" }), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/profile", Profile(new { firstName = new string('a', 51) }), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/profile/experience-level", new { }, Json)).StatusCode);
    }

    [Theory]
    [InlineData("Beginner")]
    [InlineData("Intermediate")]
    [InlineData("Advanced")]
    public async Task ChangingTheLevel_InSettings_NeverChangesTheTargets(string level)
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile());
        var before = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json);
        var history = (await c.GetFromJsonAsync<JsonElement>("/api/nutrition/history", Json)).GetArrayLength();

        var res = await c.PutAsJsonAsync("/api/profile/experience-level", new { experienceLevel = level }, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(level, (await res.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("experienceLevel").GetString());

        var after = await c.GetFromJsonAsync<JsonElement>("/api/nutrition/targets/current", Json);
        foreach (var field in new[] { "dailyCalories", "minimumCaloriesInRange", "maximumCaloriesInRange", "proteinGrams", "carbohydrateGrams", "fatGrams", "fibreGrams" })
            Assert.Equal(before.GetProperty(field).GetInt32(), after.GetProperty(field).GetInt32());
        Assert.Equal(before.GetProperty("targetId").GetGuid(), after.GetProperty("targetId").GetGuid());
        Assert.Equal(history, (await c.GetFromJsonAsync<JsonElement>("/api/nutrition/history", Json)).GetArrayLength()); // no recalculation
    }

    [Fact]
    public async Task SameProfile_AtEveryLevel_GivesIdenticalTargets()
    {
        var targets = new List<JsonElement>();
        foreach (var level in new[] { "Beginner", "Intermediate", "Advanced" })
        {
            var c = await api.NewUserAsync();
            targets.Add((await Put(c, Profile(new { experienceLevel = level }))).GetProperty("target"));
        }

        foreach (var field in new[] { "dailyCalories", "proteinGrams", "carbohydrateGrams", "fatGrams", "fibreGrams", "safetyStatus" })
            Assert.Single(targets.Select(t => t.GetProperty(field).ToString()).Distinct());
    }

    [Fact]
    public async Task ExperienceLevel_NeedsSignInConsentAndAProfile()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await api.CreateClient().PutAsJsonAsync("/api/profile/experience-level", new { experienceLevel = "Beginner" }, Json)).StatusCode);
        var noConsent = await api.NewUserAsync(healthConsent: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await noConsent.PutAsJsonAsync("/api/profile/experience-level", new { experienceLevel = "Beginner" }, Json)).StatusCode);
        var noProfile = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await noProfile.PutAsJsonAsync("/api/profile/experience-level", new { experienceLevel = "Beginner" }, Json)).StatusCode);
    }

    // ------------------------------------------------------------------ Home data on the dashboard

    private async Task<JsonElement> Home(HttpClient c, DateOnly? date = null) =>
        (await c.GetFromJsonAsync<JsonElement>($"/api/dashboard?date={date ?? api.Clock.Today:yyyy-MM-dd}", Json)).GetProperty("home");

    [Fact]
    public async Task Dashboard_Home_WithNothingRecorded_UsesTheProfileWeight_AndSaysNothingWasLogged()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile(new { firstName = "Clara", experienceLevel = "Beginner" }));
        var home = await Home(c);
        Assert.Equal("Clara", home.GetProperty("firstName").GetString());
        Assert.Equal("Beginner", home.GetProperty("experienceLevel").GetString());
        Assert.Equal("LoseWeight", home.GetProperty("goal").GetString());
        var w = home.GetProperty("weight");
        Assert.Equal(80, w.GetProperty("startKg").GetDouble());
        Assert.Equal(JsonValueKind.Null, w.GetProperty("latestKg").ValueKind); // not recorded, not invented
        Assert.Equal(JsonValueKind.Null, w.GetProperty("trendKgPerWeek").ValueKind);
        Assert.False(w.GetProperty("weighedToday").GetBoolean());
        Assert.Equal(0, home.GetProperty("mealsLoggedToday").GetInt32());
        Assert.False(home.GetProperty("activityLoggedToday").GetBoolean());
    }

    [Fact]
    public async Task Dashboard_Home_ShowsFirstAndLatestWeight_MealsAndActivityToday()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile());
        var today = api.Clock.Today;
        await c.PostAsJsonAsync("/api/weight-entries", new { date = today.AddDays(-14), weight = 82.0, unit = "Metric" }, Json);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = today.AddDays(-7), weight = 81.0, unit = "Metric" }, Json);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = today, weight = 80.4, unit = "Metric" }, Json);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = today.AddDays(3), weight = 79.0, unit = "Metric" }, Json); // future: ignored for today
        await c.PostAsJsonAsync("/api/activity-entries", new { date = today, activityType = "walk", minutes = 25 }, Json);
        await c.PostAsJsonAsync("/api/activity-entries", new { date = today, activityType = "yoga", minutes = 15 }, Json);
        var banana = (await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json)).EnumerateArray().First().GetProperty("id").GetGuid();
        foreach (var meal in new[] { "Breakfast", "Snack" })
            (await c.PostAsJsonAsync("/api/meals", new { date = today, mealType = meal, items = new[] { new { foodId = banana, grams = 100 } } }, Json)).EnsureSuccessStatusCode();

        var home = await Home(c);
        var w = home.GetProperty("weight");
        Assert.Equal(82, w.GetProperty("startKg").GetDouble());
        Assert.Equal(today.AddDays(-14), DateOnly.Parse(w.GetProperty("startDate").GetString()!));
        Assert.Equal(80.4, w.GetProperty("latestKg").GetDouble());
        Assert.True(w.GetProperty("weighedToday").GetBoolean());
        Assert.Equal(JsonValueKind.Null, w.GetProperty("targetKg").ValueKind); // this profile has no target weight
        Assert.Equal(2, home.GetProperty("mealsLoggedToday").GetInt32());
        Assert.Equal(40, home.GetProperty("activityMinutesToday").GetInt32());
        Assert.True(home.GetProperty("activityLoggedToday").GetBoolean());
    }

    [Fact]
    public async Task Dashboard_Home_GivesTheLastEarlierDayWithFood_ForAWelcomeBack()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile(new { firstName = "Eva" }));
        var today = api.Clock.Today;
        Assert.Equal(JsonValueKind.Null, (await Home(c)).GetProperty("lastMealDate").ValueKind); // nothing logged yet

        var banana = (await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json)).EnumerateArray().First().GetProperty("id").GetGuid();
        foreach (var day in new[] { today.AddDays(-9), today.AddDays(-4), today })
            (await c.PostAsJsonAsync("/api/meals", new { date = day, mealType = "Lunch", items = new[] { new { foodId = banana, grams = 100 } } }, Json)).EnsureSuccessStatusCode();

        // Today's own meals don't count: the question is when the person was last here before today.
        Assert.Equal(today.AddDays(-4), DateOnly.Parse((await Home(c)).GetProperty("lastMealDate").GetString()!));
    }

    [Fact]
    public async Task Dashboard_Home_OnlyShowsTheSignedInPersonsData()
    {
        var a = await api.NewUserAsync();
        await Put(a, Profile(new { firstName = "Alice" }));
        await a.PostAsJsonAsync("/api/weight-entries", new { date = api.Clock.Today, weight = 70.0, unit = "Metric" }, Json);
        var b = await api.NewUserAsync();
        await Put(b, Profile(new { firstName = "Bruno" }));

        var home = await Home(b);
        Assert.Equal("Bruno", home.GetProperty("firstName").GetString());
        Assert.Equal(JsonValueKind.Null, home.GetProperty("weight").GetProperty("latestKg").ValueKind);
    }

    [Fact]
    public async Task ExportIncludesLevelAndName()
    {
        var c = await api.NewUserAsync();
        await Put(c, Profile(new { firstName = "Dora", experienceLevel = "Beginner" }));
        var profile = (await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json)).GetProperty("profile");
        Assert.Equal("Dora", profile.GetProperty("firstName").GetString());
        Assert.Equal("Beginner", profile.GetProperty("experienceLevel").GetString());
        await using var db = api.CreateDbContext();
        Assert.True(await db.Profiles.AnyAsync(p => p.FirstName == "Dora"));
    }
}

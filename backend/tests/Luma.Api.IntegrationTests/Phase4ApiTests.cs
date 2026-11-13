using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class Phase4ApiTests(LumaApiFactory api)
{
    private static async Task<JsonElement> Get(HttpClient c, string url) => await c.GetFromJsonAsync<JsonElement>(url, Json);

    private static async Task<Guid> BananaAsync(HttpClient c) =>
        (await Get(c, "/api/foods/search?q=banana")).EnumerateArray().First().GetProperty("id").GetGuid();

    private static async Task<Guid> OwnFoodAsync(HttpClient c, string name, double kcal, double protein, double? fibre = 1) =>
        (await (await c.PostAsJsonAsync("/api/foods", new { name, energyKcalPer100g = kcal, proteinPer100g = protein, carbohydratePer100g = 20, fatPer100g = 3, fibrePer100g = fibre }, Json))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();

    private static object Ask(string text) => new { messages = new[] { new { fromUser = true, text } } };

    // ------------------------------------------------------------ portion guide

    [Fact]
    public async Task PortionGuide_IsFree_NeedsOnlySignIn_AndIsTranslated()
    {
        var c = await api.NewUserAsync(healthConsent: false);
        var en = await Get(c, "/api/learn/portion-guide");
        Assert.Equal(["palm", "fist", "cupped-hand", "thumb"], en.GetProperty("hands").EnumerateArray().Select(h => h.GetProperty("id").GetString()));
        Assert.Equal("meals-portions", en.GetProperty("lessonId").GetString());
        Assert.False(en.GetProperty("reviewed").GetBoolean());
        var beans = en.GetProperty("groups").EnumerateArray().SelectMany(g => g.GetProperty("items").EnumerateArray()).Single(i => i.GetProperty("id").GetString() == "beans");
        var ladle = beans.GetProperty("measures")[0];
        Assert.Equal("Ladle", ladle.GetProperty("measure").GetString());
        Assert.Equal("ladle", ladle.GetProperty("name").GetString());
        Assert.Equal(100, ladle.GetProperty("amount").GetDouble());

        var ptClient = await api.NewUserAsync(healthConsent: false, language: "pt-BR");
        var pt = await Get(ptClient, "/api/learn/portion-guide");
        Assert.Equal("Palma da mão", pt.GetProperty("hands")[0].GetProperty("name").GetString());
        var ptBeans = pt.GetProperty("groups").EnumerateArray().SelectMany(g => g.GetProperty("items").EnumerateArray()).Single(i => i.GetProperty("id").GetString() == "beans");
        Assert.Equal("Feijão cozido", ptBeans.GetProperty("food").GetString());
        Assert.Equal("concha", ptBeans.GetProperty("measures")[0].GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/learn/portion-guide")).StatusCode);
    }

    // ------------------------------------------------------------ food comparison

    [Fact]
    public async Task Compare_ScalesBothFoods_AndExplainsDifferencesNeutrally()
    {
        var c = await api.NewUserAsync();
        var bread = await OwnFoodAsync(c, "Seed bread", 260, 10, fibre: 7);
        var cake = await OwnFoodAsync(c, "Sponge cake", 380, 5, fibre: 1);
        var res = await c.GetAsync($"/api/foods/compare?a={bread}&b={cake}&amount=50");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(50, body.GetProperty("amount").GetDouble());
        Assert.True(body.GetProperty("sameUnit").GetBoolean());
        Assert.Equal("Seed bread", body.GetProperty("a").GetProperty("food").GetProperty("name").GetString());
        Assert.Equal(130, body.GetProperty("a").GetProperty("values").GetProperty("energyKcal").GetInt32());
        Assert.Equal(190, body.GetProperty("b").GetProperty("values").GetProperty("energyKcal").GetInt32());
        var text = body.GetProperty("sentences").EnumerateArray().Select(s => s.GetProperty("text").GetString()).ToList();
        Assert.Contains("Sponge cake has about 60 kcal more than Seed bread in 50 g.", text);
        Assert.Contains("Seed bread has 2.5 g more protein.", text);
        Assert.Contains("Seed bread has 3 g more fibre.", text);
        Assert.Contains(text, t => t!.StartsWith("Seed bread was entered by you"));
        Assert.Equal("No food is good or bad on its own. What matters is how it fits into your day.", text[^1]);
    }

    [Fact]
    public async Task Compare_DefaultsTo100_WorksWithDatabaseFoods_AndSpeaksPortuguese()
    {
        var c = await api.NewUserAsync(language: "pt-BR");
        var banana = await BananaAsync(c);
        var own = await OwnFoodAsync(c, "Pão caseiro", 280, 9);
        var body = await Get(c, $"/api/foods/compare?a={banana}&b={own}");
        Assert.Equal(100, body.GetProperty("amount").GetDouble());
        Assert.True(body.GetProperty("a").GetProperty("food").GetProperty("isVerifiedSource").GetBoolean());
        var codes = body.GetProperty("sentences").EnumerateArray().Select(s => s.GetProperty("code").GetString()).ToList();
        Assert.Contains("compare_energy_more", codes);
        Assert.DoesNotContain(body.GetProperty("sentences").EnumerateArray(), s => s.GetProperty("code").GetString() == "compare_user_food" && s.GetProperty("text").GetString()!.Contains("anana"));
        Assert.Contains(body.GetProperty("sentences").EnumerateArray(), s => s.GetProperty("text").GetString()!.Contains("a mais"));
    }

    [Fact]
    public async Task Compare_RejectsBadInput_AndOtherPeoplesFoods()
    {
        var c = await api.NewUserAsync();
        var mine = await OwnFoodAsync(c, "My granola", 450, 10);
        var banana = await BananaAsync(c);
        foreach (var amount in new[] { "0", "2001", "-5" })
        {
            var bad = await c.GetAsync($"/api/foods/compare?a={mine}&b={banana}&amount={amount}");
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Contains("compare_amount_invalid", await bad.Content.ReadAsStringAsync());
        }

        var same = await c.GetAsync($"/api/foods/compare?a={mine}&b={mine}");
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        Assert.Contains("compare_same_food", await same.Content.ReadAsStringAsync());

        var other = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/foods/compare?a={mine}&b={banana}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/foods/compare?a={Guid.NewGuid()}&b={banana}")).StatusCode);

        var noConsent = await api.NewUserAsync(healthConsent: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await noConsent.GetAsync($"/api/foods/compare?a={banana}&b={mine}")).StatusCode);
    }

    // ------------------------------------------------------------ coach

    [Theory]
    [InlineData("Beginner", "EXPERIENCE LEVEL: Beginner", "Use everyday words")]
    [InlineData("Intermediate", "EXPERIENCE LEVEL: Intermediate", "include the key numbers")]
    [InlineData("Advanced", "EXPERIENCE LEVEL: Advanced", "use grams, kcal")]
    public async Task Coach_ExplainsForTheUsersLevel_ButKeepsTheSameTargetsAndRules(string level, string marker, string style)
    {
        var c = await api.NewUserAsync(aiConsent: true);
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);
        (await c.PutAsJsonAsync("/api/profile/experience-level", new { experienceLevel = level }, Json)).EnsureSuccessStatusCode();

        var body = await (await c.PostAsJsonAsync("/api/coach/messages", Ask("What could I have for dinner?"), Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(level, body.GetProperty("contextUsed").GetProperty("experienceLevel").GetString());
        Assert.Equal(2350, body.GetProperty("contextUsed").GetProperty("officialTargets").GetProperty("dailyCalories").GetInt32());

        var prompt = api.Coach.LastSystemPrompt!;
        Assert.Contains(marker, prompt);
        Assert.Contains(style, prompt);
        Assert.Contains("never changes the targets, the safety rules", prompt);
        Assert.Contains("Never calculate, estimate, adjust or suggest different calorie or macro targets", prompt);
        Assert.Contains("nutrients-protein: Protein", prompt);
    }

    [Fact]
    public async Task Coach_LessonLinks_AreCheckedAgainstTheAcademy_AndRemovedFromTheText()
    {
        var c = await api.NewUserAsync(aiConsent: true, language: "pt-BR");
        await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json);
        api.Coach.ReplyText = "Inclua feijão no almoço.\nLESSONS: nutrients-fibre, not-a-lesson";
        try
        {
            var body = await (await c.PostAsJsonAsync("/api/coach/messages", Ask("Como comer mais fibras?"), Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
            Assert.Equal("Inclua feijão no almoço.", body.GetProperty("reply").GetString());
            var lesson = Assert.Single(body.GetProperty("lessons").EnumerateArray());
            Assert.Equal("nutrients-fibre", lesson.GetProperty("id").GetString());
            Assert.Equal("Fibras", lesson.GetProperty("title").GetString());
            Assert.True(lesson.GetProperty("minutes").GetInt32() > 0);
            Assert.Contains("nutrients-fibre: Fibras", api.Coach.LastSystemPrompt!);
        }
        finally
        {
            api.Coach.ReplyText = FakeCoach.DefaultReply;
        }

        var plain = await (await c.PostAsJsonAsync("/api/coach/messages", Ask("Oi"), Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(FakeCoach.DefaultReply, plain.GetProperty("reply").GetString());
        Assert.Empty(plain.GetProperty("lessons").EnumerateArray());
    }
}

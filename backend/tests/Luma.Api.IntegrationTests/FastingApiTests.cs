using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class FastingApiTests(LumaApiFactory api)
{
    private async Task<HttpClient> User(object[]? flags = null, bool ai = false)
    {
        var c = await api.NewUserAsync(aiConsent: ai);
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today, flags, goal: "MaintainWeight"), Json)).EnsureSuccessStatusCode();
        return c;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Json);
    private static object Plan(string protocol = "SixteenEight") => new { protocol, eatingWindowStart = "12:00" };

    [Fact]
    public async Task EligibleUser_PlansStartsAndEndsAFast()
    {
        var c = await User();
        var overview = await c.GetFromJsonAsync<JsonElement>("/api/fasting", Json);
        Assert.Equal("Eligible", overview.GetProperty("eligibility").GetString());
        Assert.Equal(3, overview.GetProperty("allowedProtocols").GetArrayLength());

        var plan = await Body(await c.PutAsJsonAsync("/api/fasting/plan", Plan(), Json));
        Assert.Equal(16, plan.GetProperty("fastingHours").GetInt32());
        Assert.Equal(8, plan.GetProperty("eatingHours").GetInt32());

        var started = await c.PostAsJsonAsync("/api/fasting/start", new { }, Json);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/fasting/start", new { }, Json)).StatusCode);

        var running = await c.GetFromJsonAsync<JsonElement>("/api/fasting", Json);
        Assert.True(running.GetProperty("current").GetProperty("active").GetBoolean());

        var ended = await Body(await c.PostAsync("/api/fasting/end", null));
        Assert.Equal("EndedEarly", ended.GetProperty("endReason").GetString()); // ending early is allowed, never blocked
        var after = await c.GetFromJsonAsync<JsonElement>("/api/fasting", Json);
        Assert.False(after.GetProperty("current").GetProperty("active").GetBoolean());
        Assert.Equal(1, after.GetProperty("recent").GetArrayLength());
    }

    [Fact]
    public async Task StartingInThePast_WithinTheTarget_CompletesOnEnd()
    {
        var c = await User();
        await c.PutAsJsonAsync("/api/fasting/plan", Plan("FourteenTen"), Json);
        var started = await c.PostAsJsonAsync("/api/fasting/start", new { startedAt = api.Clock.Now.AddHours(-14) }, Json);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        Assert.Equal("Completed", (await Body(await c.PostAsync("/api/fasting/end", null))).GetProperty("endReason").GetString());
    }

    [Theory]
    [InlineData(-17)] // further back than the plan allows
    [InlineData(2)]   // in the future
    public async Task InvalidStartTimes_AreRejected(int hours)
    {
        var c = await User();
        await c.PutAsJsonAsync("/api/fasting/plan", Plan(), Json);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/fasting/start", new { startedAt = api.Clock.Now.AddHours(hours) }, Json)).StatusCode);
    }

    [Theory]
    [InlineData("Pregnant")]
    [InlineData("EatingDisorderHistory")]
    [InlineData("DiabetesOnGlucoseLoweringMedication")]
    public async Task IneligibleUsers_CannotPlanOrStart(string flag)
    {
        var c = await User([flag]);
        var overview = await c.GetFromJsonAsync<JsonElement>("/api/fasting", Json);
        Assert.Equal("NotRecommended", overview.GetProperty("eligibility").GetString());
        Assert.Equal(0, overview.GetProperty("allowedProtocols").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/api/fasting/plan", Plan(), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/api/fasting/start", new { }, Json)).StatusCode);
    }

    [Fact]
    public async Task NewSafetyFlag_StopsPlanAndRunningFast()
    {
        var c = await User();
        await c.PutAsJsonAsync("/api/fasting/plan", Plan(), Json);
        await c.PostAsJsonAsync("/api/fasting/start", new { }, Json);

        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today, ["Pregnant"], goal: "MaintainWeight"), Json)).EnsureSuccessStatusCode();

        var overview = await c.GetFromJsonAsync<JsonElement>("/api/fasting", Json);
        Assert.False(overview.GetProperty("current").GetProperty("active").GetBoolean());
        Assert.False(overview.GetProperty("plan").GetProperty("active").GetBoolean());
        Assert.Equal("SafetyStopped", overview.GetProperty("recent")[0].GetProperty("endReason").GetString());
    }

    [Fact]
    public async Task FastsAreStoppedAutomatically_AfterTheHardLimit()
    {
        var c = await User();
        await c.PutAsJsonAsync("/api/fasting/plan", Plan(), Json);
        await c.PostAsJsonAsync("/api/fasting/start", new { }, Json);
        var realNow = api.Clock.Now;
        try
        {
            api.Clock.Now = realNow.AddHours(25);
            var overview = await c.GetFromJsonAsync<JsonElement>("/api/fasting", Json);
            Assert.False(overview.GetProperty("current").GetProperty("active").GetBoolean());
            var last = overview.GetProperty("recent")[0];
            Assert.Equal("AutoStopped", last.GetProperty("endReason").GetString());
            Assert.Equal(24, last.GetProperty("durationHours").GetDouble());
        }
        finally
        {
            api.Clock.Now = realNow;
        }
    }

    [Fact]
    public async Task UnsupportedProtocol_IsRejected()
    {
        var c = await User();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/fasting/plan", new { protocol = "TwentyFour", eatingWindowStart = "12:00" }, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/fasting/plan", new { protocol = "SixteenEight", eatingWindowStart = "25:00" }, Json)).StatusCode);
    }

    [Fact]
    public async Task Coach_SeesFastingPlan_OnlyWhenChosen()
    {
        var c = await User(ai: true);
        await c.PostAsJsonAsync("/api/coach/messages", new { messages = new[] { new { fromUser = true, text = "Should I fast?" } } }, Json);
        Assert.Contains("\"fasting\":null", api.Coach.LastSystemPrompt);
        Assert.Contains("do not suggest fasting or skipping meals", api.Coach.LastSystemPrompt);

        await c.PutAsJsonAsync("/api/fasting/plan", Plan("FourteenTen"), Json);
        await c.PostAsJsonAsync("/api/coach/messages", new { messages = new[] { new { fromUser = true, text = "What can I eat when my window opens?" } } }, Json);
        Assert.Contains("\"protocol\":\"FourteenTen\"", api.Coach.LastSystemPrompt);
        Assert.Contains("\"fastingHours\":14", api.Coach.LastSystemPrompt);
    }
}

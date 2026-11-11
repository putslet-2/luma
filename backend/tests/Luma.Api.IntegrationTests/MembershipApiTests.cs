using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class MembershipApiTests(LumaApiFactory api)
{
    private static readonly byte[] Png = TestImages.Png(withMetadata: false);

    private async Task<(HttpClient Client, Guid UserId)> User(object[]? flags = null)
    {
        var c = await api.NewUserAsync(aiConsent: true);
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today, flags), Json)).EnsureSuccessStatusCode();
        var export = await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json);
        return (c, export.GetProperty("account").GetProperty("id").GetGuid());
    }

    private static async Task<HttpResponseMessage> Photo(HttpClient c)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "photo", "meal.png");
        return await c.PostAsync("/api/meals/analyze-photo", form);
    }

    private static object Coach(string text) => new { messages = new[] { new { fromUser = true, text } } };

    private HttpClient Webhook()
    {
        var w = api.CreateClient();
        w.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", WebhookSecret);
        return w;
    }

    private static object Event(string id, string type, Guid user, DateTimeOffset? expires, DateTimeOffset at, string environment = "PRODUCTION",
        string[]? entitlements = null) => new
    {
        api_version = "1.0",
        @event = new
        {
            id, type, environment, app_user_id = user.ToString(), aliases = new[] { user.ToString() },
            entitlement_ids = entitlements ?? ["premium"], product_id = "luma_premium_monthly", store = "APP_STORE",
            event_timestamp_ms = at.ToUnixTimeMilliseconds(), expiration_at_ms = expires?.ToUnixTimeMilliseconds(),
        },
    };

    private async Task<string> Plan(HttpClient c) => (await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("plan").GetString()!;

    [Fact]
    public async Task FreeUser_GetsThreePhotoAnalysesPerWeek_ThenPaywall()
    {
        var (c, _) = await User();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
        var blocked = await Photo(c);
        Assert.Equal(HttpStatusCode.PaymentRequired, blocked.StatusCode);
        Assert.Equal("premium_required", (await blocked.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("code").GetString());

        var overview = await c.GetFromJsonAsync<JsonElement>("/api/membership", Json);
        var photo = overview.GetProperty("allowances").EnumerateArray().Single(a => a.GetProperty("feature").GetString() == "PhotoAnalysis");
        Assert.Equal(3, photo.GetProperty("used").GetInt32());
        Assert.Equal(0, photo.GetProperty("remaining").GetInt32());
        Assert.True(overview.GetProperty("showAds").GetBoolean());

        // Text description stays free and unlimited.
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "rice chicken salad" }, Json)).StatusCode);
    }

    [Fact]
    public async Task Allowance_ResetsNextWeek()
    {
        var (c, _) = await User();
        for (var i = 0; i < 3; i++) await Photo(c);
        var realNow = api.Clock.Now;
        try
        {
            api.Clock.Now = realNow.AddDays(7);
            Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
        }
        finally
        {
            api.Clock.Now = realNow;
        }
    }

    [Fact]
    public async Task FreeUser_GetsFiveCoachMessagesPerWeek()
    {
        var (c, _) = await User();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/coach/messages", Coach("hi"), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await c.PostAsJsonAsync("/api/coach/messages", Coach("hi"), Json)).StatusCode);
    }

    [Fact]
    public async Task Premium_IsUnlimited_AndHasNoAds()
    {
        var (c, _) = await User();
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/membership/test-activate?days=7", null)).StatusCode);
        for (var i = 0; i < 6; i++) Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
        var overview = await c.GetFromJsonAsync<JsonElement>("/api/membership", Json);
        Assert.Equal("Premium", overview.GetProperty("plan").GetString());
        Assert.False(overview.GetProperty("showAds").GetBoolean());
    }

    [Fact]
    public async Task ReferralUsers_SeeNoAds()
    {
        var (c, _) = await User(["EatingDisorderHistory"]);
        Assert.False((await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("showAds").GetBoolean());
    }

    [Fact]
    public async Task Webhook_RequiresTheSharedSecret()
    {
        var (_, user) = await User();
        var anon = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/webhooks/revenuecat", Event("evt-noauth", "INITIAL_PURCHASE", user, api.Clock.Now.AddDays(30), api.Clock.Now), Json)).StatusCode);
        anon.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/webhooks/revenuecat", Event("evt-wrong", "INITIAL_PURCHASE", user, api.Clock.Now.AddDays(30), api.Clock.Now), Json)).StatusCode);
    }

    [Fact]
    public async Task Webhook_PurchaseCancellationExpiration_Lifecycle()
    {
        var (c, user) = await User();
        var w = Webhook();
        var now = api.Clock.Now;
        var expiry = now.AddDays(30);

        Assert.Equal(HttpStatusCode.OK, (await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-1", "INITIAL_PURCHASE", user, expiry, now), Json)).StatusCode);
        Assert.Equal("Premium", await Plan(c));

        // Cancelling keeps access until the paid period ends.
        await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-2", "CANCELLATION", user, expiry, now.AddMinutes(1)), Json);
        Assert.Equal("Premium", await Plan(c));

        // Duplicate delivery of the purchase is ignored.
        Assert.Equal(HttpStatusCode.OK, (await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-1", "INITIAL_PURCHASE", user, expiry, now), Json)).StatusCode);

        await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-3", "EXPIRATION", user, expiry, now.AddMinutes(2)), Json);
        Assert.Equal("Free", await Plan(c));

        // A late, older renewal event must not bring access back.
        await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-4", "RENEWAL", user, now.AddDays(60), now.AddSeconds(30)), Json);
        Assert.Equal("Free", await Plan(c));
    }

    [Fact]
    public async Task Webhook_IgnoresSandbox_OtherEntitlements_AndUnknownUsers()
    {
        var (c, user) = await User();
        var w = Webhook();
        var now = api.Clock.Now;
        await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-sb", "INITIAL_PURCHASE", user, now.AddDays(30), now, environment: "SANDBOX"), Json);
        await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{user}-other", "INITIAL_PURCHASE", user, now.AddDays(30), now, entitlements: ["something_else"]), Json);
        Assert.Equal("Free", await Plan(c));

        var unknown = await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event("evt-unknown", "INITIAL_PURCHASE", Guid.NewGuid(), now.AddDays(30), now), Json);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode); // acknowledged so RevenueCat doesn't retry forever
    }

    [Fact]
    public async Task Webhook_Transfer_MovesPremium()
    {
        var (a, userA) = await User();
        var (b, userB) = await User();
        var w = Webhook();
        var now = api.Clock.Now;
        await w.PostAsJsonAsync("/api/webhooks/revenuecat", Event($"evt-{userA}-buy", "INITIAL_PURCHASE", userA, now.AddDays(30), now), Json);
        await w.PostAsJsonAsync("/api/webhooks/revenuecat", new
        {
            api_version = "1.0",
            @event = new
            {
                id = $"evt-{userA}-transfer", type = "TRANSFER", environment = "PRODUCTION", event_timestamp_ms = now.AddMinutes(1).ToUnixTimeMilliseconds(),
                transferred_from = new[] { userA.ToString() }, transferred_to = new[] { userB.ToString() },
                expiration_at_ms = now.AddDays(30).ToUnixTimeMilliseconds(),
            },
        }, Json);
        Assert.Equal("Free", await Plan(a));
        Assert.Equal("Premium", await Plan(b));
    }
}

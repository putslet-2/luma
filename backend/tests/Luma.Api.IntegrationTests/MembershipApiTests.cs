using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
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
    public async Task FreeUser_SeesAds()
    {
        var (c, _) = await User();
        Assert.True((await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("showAds").GetBoolean());
    }

    [Fact]
    public async Task Ads_AreOffUnlessEnabled()
    {
        // Production default: no ads until the app has an EEA ad-consent flow.
        using var noAds = api.WithWebHostBuilder(b => b.UseSetting("Membership:AdsEnabled", "false"));
        var (c, _) = await User();
        var other = noAds.CreateClient();
        other.DefaultRequestHeaders.Authorization = c.DefaultRequestHeaders.Authorization;
        Assert.False((await other.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("showAds").GetBoolean());
    }

    [Fact]
    public async Task Premium_HasNoAds()
    {
        var (c, _) = await User();
        await api.MakePremiumAsync(c);
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
        var overview = await c.GetFromJsonAsync<JsonElement>("/api/membership", Json);
        Assert.Equal("Premium", overview.GetProperty("plan").GetString());
        Assert.False(overview.GetProperty("showAds").GetBoolean());
    }

    // ------------------------------------------------------------------ Test activation (simulated Premium)

    [Fact]
    public async Task TestActivation_OrdinaryUser_Gets404_AndStaysFree()
    {
        var (c, userId) = await User();
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/api/membership/test-activate?days=7", null)).StatusCode);
        var overview = await c.GetFromJsonAsync<JsonElement>("/api/membership", Json);
        Assert.Equal("Free", overview.GetProperty("plan").GetString());
        Assert.False(overview.GetProperty("testActivationAvailable").GetBoolean());
        using var db = api.CreateDbContext();
        Assert.False(db.Memberships.Any(m => m.UserId == userId));
    }

    [Fact]
    public async Task TestActivation_RequiresSignIn()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().PostAsync("/api/membership/test-activate?days=7", null)).StatusCode);
    }

    [Fact]
    public async Task TestActivation_AllowlistedTester_CanStartAndEndIt_CappedAt31Days()
    {
        var c = await api.TesterAsync();
        try
        {
            Assert.True((await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("testActivationAvailable").GetBoolean());
            Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/membership/test-activate?days=365", null)).StatusCode);
            var overview = await c.GetFromJsonAsync<JsonElement>("/api/membership", Json);
            Assert.Equal("Premium", overview.GetProperty("plan").GetString());
            Assert.Equal(api.Clock.GetUtcNow().AddDays(31), overview.GetProperty("expiresAt").GetDateTimeOffset());
            Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/membership/test-activate?days=0", null)).StatusCode);
            Assert.Equal("Free", await Plan(c));
        }
        finally
        {
            await c.PostAsync("/api/membership/test-activate?days=0", null);
        }
    }

    [Fact]
    public async Task TestActivation_SwitchedOff_IsRefusedEvenForTheTester()
    {
        using var off = api.WithWebHostBuilder(b => b.UseSetting("Membership:AllowTestActivation", "false"));
        var token = (await api.TesterAsync()).DefaultRequestHeaders.Authorization;
        var c = off.CreateClient();
        c.DefaultRequestHeaders.Authorization = token;
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/api/membership/test-activate?days=7", null)).StatusCode);
        Assert.False((await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("testActivationAvailable").GetBoolean());
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void TestActivation_SwitchedOnOutsideDevelopment_StopsTheApiFromStarting(string environment)
    {
        using var server = api.WithWebHostBuilder(b => b.UseEnvironment(environment));
        var e = Assert.ThrowsAny<Exception>(() => server.CreateClient());
        Assert.Contains("AllowTestActivation", e.ToString());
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

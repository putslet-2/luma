using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Luma.Infrastructure.Ai;
using Luma.Infrastructure.Coach;
using Luma.Nutrition.Membership;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

/// <summary>Free = 2 lifetime AI interactions shared across features; Premium = fair use; one central ledger.</summary>
[Collection(ApiCollection.Name)]
public class AiUsageApiTests(LumaApiFactory api)
{
    private static readonly byte[] Png = TestImages.Png(withMetadata: false);

    private async Task<(HttpClient Client, Guid UserId)> User()
    {
        var c = await api.NewUserAsync(aiConsent: true);
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();
        var export = await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json);
        return (c, export.GetProperty("account").GetProperty("id").GetGuid());
    }

    private static Task<HttpResponseMessage> Text(HttpClient c, string text = "rice chicken salad", string? key = null) =>
        Send(c, "/api/meals/parse-text", JsonContent.Create(new { text }, options: Json), key);

    private static Task<HttpResponseMessage> Coach(HttpClient c, string text = "What could I have for dinner?", string? key = null) =>
        Send(c, "/api/coach/messages", JsonContent.Create(new { messages = new[] { new { fromUser = true, text } } }, options: Json), key);

    private static Task<HttpResponseMessage> Photo(HttpClient c, string? key = null, byte[]? bytes = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes ?? Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "photo", "meal.png");
        return Send(c, "/api/meals/analyze-photo", form, key);
    }

    private static Task<HttpResponseMessage> Send(HttpClient c, string path, HttpContent content, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return c.SendAsync(request);
    }

    private static async Task<JsonElement> Usage(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("aiUsage");

    private static async Task<JsonElement> Body(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Json);

    private static async Task AssertQuotaExceeded(HttpResponseMessage r, int used = 2)
    {
        Assert.Equal(HttpStatusCode.PaymentRequired, r.StatusCode);
        var b = await Body(r);
        Assert.Equal("AI_QUOTA_EXCEEDED", b.GetProperty("code").GetString());
        Assert.Equal(2, b.GetProperty("freeLimit").GetInt32());
        Assert.Equal(used, b.GetProperty("usedInteractions").GetInt32());
        Assert.Equal(0, b.GetProperty("remainingInteractions").GetInt32());
        Assert.True(b.GetProperty("upgradeAvailable").GetBoolean());
    }

    private async Task<List<Luma.Infrastructure.Data.AiInteraction>> Ledger(Guid userId)
    {
        await using var db = api.CreateDbContext();
        return await db.AiInteractions.AsNoTracking().Where(i => i.UserId == userId).OrderBy(i => i.CreatedAt).ThenBy(i => i.Id).ToListAsync();
    }

    private HttpClient Webhook()
    {
        var w = api.CreateClient();
        w.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", WebhookSecret);
        return w;
    }

    private Task<HttpResponseMessage> RevenueCat(string id, string type, Guid user, DateTimeOffset expires, DateTimeOffset at) =>
        Webhook().PostAsJsonAsync("/api/webhooks/revenuecat", new
        {
            api_version = "1.0",
            @event = new
            {
                id, type, environment = "PRODUCTION", app_user_id = user.ToString(), entitlement_ids = new[] { "premium" },
                product_id = "luma_premium_monthly", store = "APP_STORE",
                event_timestamp_ms = at.ToUnixTimeMilliseconds(), expiration_at_ms = expires.ToUnixTimeMilliseconds(),
            },
        }, Json);

    private async Task<T> WithRules<T>(Action<MembershipRules> change, Func<Task<T>> body)
    {
        var rules = api.Services.GetRequiredService<MembershipRules>();
        var (perDay, perNetwork) = (rules.PremiumInteractionsPerDay, rules.FreeInteractionsPerNetworkPerDay);
        change(rules);
        try
        {
            return await body();
        }
        finally
        {
            rules.PremiumInteractionsPerDay = perDay;
            rules.FreeInteractionsPerNetworkPerDay = perNetwork;
        }
    }

    // ------------------------------------------------------------------ free quota

    [Fact]
    public async Task NewAccount_HasTwoFreeInteractions()
    {
        var (c, _) = await User();
        var usage = await Usage(c);
        Assert.Equal("Free", usage.GetProperty("plan").GetString());
        Assert.Equal(2, usage.GetProperty("freeLimit").GetInt32());
        Assert.Equal(0, usage.GetProperty("usedInteractions").GetInt32());
        Assert.Equal(2, usage.GetProperty("remainingInteractions").GetInt32());
        Assert.True(usage.GetProperty("aiAvailable").GetBoolean());
        Assert.True(usage.GetProperty("upgradeAvailable").GetBoolean());
        var entitlements = (await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("entitlements");
        Assert.True(entitlements.GetProperty("ai").GetBoolean());
        Assert.False(entitlements.GetProperty("customMacroDistribution").GetBoolean());
        Assert.False(entitlements.GetProperty("advancedReports").GetBoolean());
        // Test activation is on in these tests, but only for the allowlisted tester account.
        Assert.False((await c.GetFromJsonAsync<JsonElement>("/api/membership", Json)).GetProperty("testActivationAvailable").GetBoolean());
    }

    [Fact]
    public async Task FirstAndSecondFreeInteraction_Succeed_ThirdIsBlockedBeforeCallingTheAi()
    {
        var (c, userId) = await User();
        Assert.Equal(HttpStatusCode.OK, (await Text(c)).StatusCode);
        Assert.Equal(1, (await Usage(c)).GetProperty("remainingInteractions").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await Text(c, "rice and chicken")).StatusCode);
        Assert.Equal(0, (await Usage(c)).GetProperty("remainingInteractions").GetInt32());
        Assert.False((await Usage(c)).GetProperty("aiAvailable").GetBoolean());

        var callsBefore = api.Ai.Calls;
        await AssertQuotaExceeded(await Text(c, "a third meal"));
        Assert.Equal(callsBefore, api.Ai.Calls); // the AI was never called

        var ledger = await Ledger(userId);
        Assert.Equal(2, ledger.Count);
        Assert.All(ledger, i =>
        {
            Assert.Equal(AiInteractionStatus.Completed, i.Status);
            Assert.Equal(AiFeature.MealTextParsing, i.Feature);
            Assert.Equal(MembershipPlan.Free, i.Plan);
            Assert.NotNull(i.CompletedAt);
            Assert.False(string.IsNullOrEmpty(i.RequestId));
        });
    }

    [Fact]
    public async Task Quota_IsSharedAcrossAllAiFeatures()
    {
        var (c, userId) = await User();
        Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Coach(c)).StatusCode);
        await AssertQuotaExceeded(await Text(c));
        await AssertQuotaExceeded(await Photo(c));
        await AssertQuotaExceeded(await Coach(c));
        Assert.Equal([AiFeature.MealPhotoRecognition, AiFeature.CoachMessage], (await Ledger(userId)).Select(i => i.Feature));
    }

    [Fact]
    public async Task DeterministicFeatures_StayAvailable_AfterTheQuotaIsSpent()
    {
        var (c, _) = await User();
        await Text(c);
        await Text(c, "rice and chicken");
        await AssertQuotaExceeded(await Text(c, "again"));

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/foods/search?q=banana")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/meals/suggestions?mealType=Lunch")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/progress/weekly")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/nutrition/targets/current")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/weight-entries", new { date = api.Clock.Today, weight = 79.5, unit = "Metric" }, Json)).StatusCode);
    }

    // ------------------------------------------------------------------ what counts

    [Theory]
    [InlineData(AiOutcome.Unavailable, HttpStatusCode.ServiceUnavailable, "ai_unavailable")]
    [InlineData(AiOutcome.Invalid, HttpStatusCode.BadGateway, "ai_invalid_response")]
    [InlineData(AiOutcome.Declined, HttpStatusCode.UnprocessableEntity, "ai_declined")]
    public async Task FailedOrDeclinedMealAi_ConsumesNothing(AiOutcome outcome, HttpStatusCode status, string code)
    {
        var (c, userId) = await User();
        api.Ai.FailWith = outcome;
        try
        {
            for (var i = 0; i < 3; i++)
            {
                var text = await Text(c, $"meal {i}");
                Assert.Equal(status, text.StatusCode);
                Assert.Equal(code, (await Body(text)).GetProperty("code").GetString());
            }

            Assert.Equal(status, (await Photo(c)).StatusCode);
        }
        finally
        {
            api.Ai.FailWith = null;
        }

        Assert.Equal(0, (await Usage(c)).GetProperty("usedInteractions").GetInt32());
        var ledger = await Ledger(userId);
        Assert.Equal(4, ledger.Count);
        Assert.All(ledger, i =>
        {
            Assert.Equal(outcome == AiOutcome.Declined ? AiInteractionStatus.Declined : AiInteractionStatus.Failed, i.Status);
            Assert.Equal(code, i.FailureCode);
        });

        // Both free interactions are still there.
        Assert.Equal(HttpStatusCode.OK, (await Text(c)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
    }

    [Theory]
    [InlineData(CoachOutcome.Unavailable, AiInteractionStatus.Failed)]
    [InlineData(CoachOutcome.Declined, AiInteractionStatus.Declined)]
    public async Task UnansweredCoachMessages_ConsumeNothing(CoachOutcome outcome, AiInteractionStatus status)
    {
        var (c, userId) = await User();
        api.Coach.Outcome = outcome;
        try
        {
            for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Coach(c, $"question {i}")).StatusCode);
        }
        finally
        {
            api.Coach.Outcome = CoachOutcome.Answered;
        }

        Assert.Equal(2, (await Usage(c)).GetProperty("remainingInteractions").GetInt32());
        Assert.All(await Ledger(userId), i => Assert.Equal(status, i.Status));
    }

    [Fact]
    public async Task InvalidRequests_AreRejectedBeforeReservingQuota()
    {
        var (c, userId) = await User();
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Photo(c, bytes: "not an image"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Text(c, "x")).StatusCode); // too short
        Assert.Equal(HttpStatusCode.BadRequest, (await Text(c, key: "bad key!")).StatusCode);
        Assert.Empty(await Ledger(userId));
    }

    // ------------------------------------------------------------------ idempotency

    [Fact]
    public async Task DuplicateRequest_IsReplayed_WithoutCallingTheAiOrChargingAgain()
    {
        var (c, userId) = await User();
        var key = Guid.NewGuid().ToString();
        var first = await Text(c, "rice chicken salad", key);
        var calls = api.Ai.Calls;
        var retry = await Text(c, "rice chicken salad", key);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        Assert.Equal(calls, api.Ai.Calls);
        Assert.Equal(1, (await Usage(c)).GetProperty("usedInteractions").GetInt32());

        // Each distinct request counts.
        Assert.Equal(HttpStatusCode.OK, (await Text(c, "rice chicken salad", Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(2, (await Usage(c)).GetProperty("usedInteractions").GetInt32());

        // Even with the quota spent, a retry of a completed request still gets its result.
        Assert.Equal(HttpStatusCode.OK, (await Text(c, "rice chicken salad", key)).StatusCode);
        Assert.Equal(2, (await Ledger(userId)).Count);
    }

    [Fact]
    public async Task StoredResults_ArePurgedAfterTheReplayWindow_AndTheKeyStillNeverChargesTwice()
    {
        var (c, userId) = await User();
        var key = Guid.NewGuid().ToString();
        await Text(c, "rice chicken salad", key);
        var realNow = api.Clock.Now;
        try
        {
            api.Clock.Now = realNow.AddHours(25);
            using (var scope = api.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<Luma.Api.Application.AiUsageService>().PurgeReplaysAsync(CancellationToken.None);
            Assert.Null(Assert.Single(await Ledger(userId)).ResponseJson);
            var retry = await Text(c, "rice chicken salad", key);
            Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
            Assert.Equal("AI_REQUEST_ALREADY_COMPLETED", (await Body(retry)).GetProperty("code").GetString());
            Assert.Equal(1, (await Usage(c)).GetProperty("usedInteractions").GetInt32());
        }
        finally
        {
            api.Clock.Now = realNow;
        }
    }

    [Fact]
    public async Task ReusedKey_ForADifferentRequest_IsRejected()
    {
        var (c, _) = await User();
        var key = Guid.NewGuid().ToString();
        await Text(c, "rice chicken salad", key);
        var other = await Text(c, "a different meal", key);
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", (await Body(other)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Coach(c, key: key)).StatusCode); // or another feature
        Assert.Equal(1, (await Usage(c)).GetProperty("usedInteractions").GetInt32());
    }

    [Fact]
    public async Task RetryAfterTechnicalFailure_WithTheSameKey_ChargesOnce()
    {
        var (c, userId) = await User();
        var key = Guid.NewGuid().ToString();
        api.Ai.FailWith = AiOutcome.Unavailable;
        try
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Text(c, key: key)).StatusCode);
        }
        finally
        {
            api.Ai.FailWith = null;
        }

        Assert.Equal(HttpStatusCode.OK, (await Text(c, key: key)).StatusCode);
        var row = Assert.Single(await Ledger(userId));
        Assert.Equal(AiInteractionStatus.Completed, row.Status);
        Assert.Equal(2, row.Attempts);
        Assert.Equal(1, (await Usage(c)).GetProperty("usedInteractions").GetInt32());
    }

    [Fact]
    public async Task KeysAreScopedToTheAccount()
    {
        var (a, _) = await User();
        var (b, _) = await User();
        var key = Guid.NewGuid().ToString();
        await Text(a, "rice chicken salad", key);
        Assert.Equal(HttpStatusCode.OK, (await Text(b, "rice chicken salad", key)).StatusCode); // b's own request, charged to b
        Assert.Equal(1, (await Usage(b)).GetProperty("usedInteractions").GetInt32());
    }

    // ------------------------------------------------------------------ concurrency

    [Fact]
    public async Task ConcurrentRequests_CannotExceedTheFreeAllowance()
    {
        var (c, userId) = await User();
        api.Ai.Delay = TimeSpan.FromMilliseconds(300);
        HttpResponseMessage[] results;
        try
        {
            results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Text(c, $"rice chicken salad {i}", Guid.NewGuid().ToString())));
        }
        finally
        {
            api.Ai.Delay = TimeSpan.Zero;
        }

        Assert.Equal(2, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(6, results.Count(r => r.StatusCode == HttpStatusCode.PaymentRequired));
        Assert.Equal(2, (await Ledger(userId)).Count(i => i.Status == AiInteractionStatus.Completed));
        Assert.Equal(2, (await Usage(c)).GetProperty("usedInteractions").GetInt32());
    }

    [Fact]
    public async Task ConcurrentDuplicates_AreChargedOnce()
    {
        var (c, userId) = await User();
        var key = Guid.NewGuid().ToString();
        api.Ai.Delay = TimeSpan.FromMilliseconds(300);
        HttpResponseMessage[] results;
        try
        {
            results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Text(c, "rice chicken salad", key)));
        }
        finally
        {
            api.Ai.Delay = TimeSpan.Zero;
        }

        Assert.Contains(results, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var r in results.Where(r => r.StatusCode != HttpStatusCode.OK))
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("AI_REQUEST_IN_PROGRESS", (await Body(r)).GetProperty("code").GetString());
        }

        Assert.Single(await Ledger(userId));
        Assert.Equal(1, (await Usage(c)).GetProperty("usedInteractions").GetInt32());
    }

    // ------------------------------------------------------------------ Premium

    [Fact]
    public async Task Premium_UsesEveryAiFeature_WithoutTouchingTheFreePool()
    {
        var (c, userId) = await User();
        Assert.Equal(HttpStatusCode.OK, (await Text(c)).StatusCode); // one free interaction used
        await api.MakePremiumAsync(c);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Text(c, $"meal {i}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Photo(c)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Coach(c, $"question {i}")).StatusCode);
        }

        var overview = await c.GetFromJsonAsync<JsonElement>("/api/membership", Json);
        var usage = overview.GetProperty("aiUsage");
        Assert.Equal("Premium", usage.GetProperty("plan").GetString());
        Assert.Equal(1, usage.GetProperty("usedInteractions").GetInt32());
        Assert.Equal(1, usage.GetProperty("remainingInteractions").GetInt32());
        Assert.Equal(9, usage.GetProperty("fairUseUsed").GetInt32());
        Assert.False(usage.GetProperty("upgradeAvailable").GetBoolean());
        Assert.True(overview.GetProperty("entitlements").GetProperty("customMacroDistribution").GetBoolean());
        Assert.True(overview.GetProperty("entitlements").GetProperty("advancedReports").GetBoolean());
        Assert.Equal(9, (await Ledger(userId)).Count(i => i.Plan == MembershipPlan.Premium));
    }

    [Fact]
    public async Task Premium_FairUseCap_IsConfigurable()
    {
        var (c, _) = await User();
        await api.MakePremiumAsync(c);
        var blocked = await WithRules(r => r.PremiumInteractionsPerDay = 1, async () =>
        {
            Assert.Equal(HttpStatusCode.OK, (await Text(c)).StatusCode);
            return await Text(c, "another meal");
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        var b = await Body(blocked);
        Assert.Equal("AI_FAIR_USE_EXCEEDED", b.GetProperty("code").GetString());
        Assert.Equal(1, b.GetProperty("fairUseLimit").GetInt32());
    }

    [Fact]
    public async Task PremiumExpiration_RestoresUnusedFreeInteractions()
    {
        var (c, userId) = await User();
        Assert.Equal(HttpStatusCode.OK, (await Text(c)).StatusCode); // 1 of 2 free used
        var now = api.Clock.Now;
        await RevenueCat($"evt-{userId}-buy", "INITIAL_PURCHASE", userId, now.AddDays(30), now);
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.OK, (await Coach(c, $"q{i}")).StatusCode);

        await RevenueCat($"evt-{userId}-exp", "EXPIRATION", userId, now.AddDays(30), now.AddMinutes(1));
        var usage = await Usage(c);
        Assert.Equal("Free", usage.GetProperty("plan").GetString());
        Assert.Equal(1, usage.GetProperty("remainingInteractions").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await Text(c, "last free meal")).StatusCode);
        await AssertQuotaExceeded(await Coach(c));
        Assert.Equal(6, (await Ledger(userId)).Count); // history kept
    }

    [Fact]
    public async Task PremiumExpiration_WithFreeInteractionsSpent_KeepsAiLocked()
    {
        var (c, userId) = await User();
        await Text(c);
        await Text(c, "second meal");
        var now = api.Clock.Now;
        await RevenueCat($"evt-{userId}-buy", "INITIAL_PURCHASE", userId, now.AddDays(30), now);
        Assert.Equal(HttpStatusCode.OK, (await Text(c, "premium meal")).StatusCode);
        await RevenueCat($"evt-{userId}-exp", "EXPIRATION", userId, now.AddDays(30), now.AddMinutes(1));
        await AssertQuotaExceeded(await Text(c, "after expiry"));
    }

    [Fact]
    public async Task Cancellation_KeepsPremiumUntilThePaidPeriodEnds()
    {
        var (c, userId) = await User();
        await Text(c);
        await Text(c, "second meal");
        var now = api.Clock.Now;
        await RevenueCat($"evt-{userId}-buy", "INITIAL_PURCHASE", userId, now.AddDays(3), now);
        await RevenueCat($"evt-{userId}-cancel", "CANCELLATION", userId, now.AddDays(3), now.AddMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await Text(c, "still premium")).StatusCode);

        var realNow = api.Clock.Now;
        try
        {
            api.Clock.Now = realNow.AddDays(4); // paid period over, no renewal
            await AssertQuotaExceeded(await Text(c, "after the period"));
        }
        finally
        {
            api.Clock.Now = realNow;
        }
    }

    // ------------------------------------------------------------------ security

    [Fact]
    public async Task UnauthenticatedRequests_AreRejected_AndNeverMetered()
    {
        var anon = api.CreateClient();
        var calls = (api.Ai.Calls, api.Coach.Calls);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Text(anon)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Photo(anon)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Coach(anon)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/membership")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/membership/ai-usage/history")).StatusCode);

        anon.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Text(anon)).StatusCode);
        Assert.Equal(calls, (api.Ai.Calls, api.Coach.Calls));
    }

    [Fact]
    public async Task ClientCannotChangeItsCounters()
    {
        var (c, _) = await User();
        await Text(c);
        await Text(c, "second meal");
        // No endpoint accepts usage numbers: writes to the membership resource don't exist.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await c.PutAsJsonAsync("/api/membership", new { aiUsage = new { usedInteractions = 0 } }, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await c.PostAsJsonAsync("/api/membership", new { plan = "Premium" }, Json)).StatusCode);
        await AssertQuotaExceeded(await Text(c, "third"));
    }

    [Fact]
    public async Task FreeInteractions_AreCappedPerNetwork_AcrossAccounts()
    {
        var (c, _) = await User();
        var blocked = await WithRules(r => r.FreeInteractionsPerNetworkPerDay = 0, () => Text(c));
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("AI_NETWORK_LIMIT", (await Body(blocked)).GetProperty("code").GetString());
        Assert.Equal(2, (await Usage(c)).GetProperty("remainingInteractions").GetInt32());
    }

    [Fact]
    public async Task BehindATrustedProxy_TheNetworkCapUsesTheRealClientAddress()
    {
        // Behind a load balancer every request arrives from the proxy; without forwarded headers all users would share
        // one network and the cap would lock out everyone. Test clients connect from loopback, a trusted proxy by default.
        static string Ip() => $"2001:db8:{Random.Shared.Next(1, 0xffff):x}:{Random.Shared.Next(1, 0xffff):x}::1";
        var (home, office) = (Ip(), Ip());
        async Task<HttpResponseMessage> From(string ip)
        {
            var (c, _) = await User();
            c.DefaultRequestHeaders.Add("X-Forwarded-For", ip);
            return await Text(c);
        }

        var (first, sameNetwork, otherNetwork) = await WithRules(r => r.FreeInteractionsPerNetworkPerDay = 1,
            async () => (await From(home), await From(home), await From(office)));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("AI_NETWORK_LIMIT", (await Body(sameNetwork)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, otherNetwork.StatusCode);
    }

    [Fact]
    public async Task History_ListsTheLedger_AndTheExportIncludesIt()
    {
        var (c, _) = await User();
        await Coach(c);
        api.Ai.FailWith = AiOutcome.Unavailable;
        try
        {
            await Text(c);
        }
        finally
        {
            api.Ai.FailWith = null;
        }

        var history = await c.GetFromJsonAsync<JsonElement>("/api/membership/ai-usage/history", Json);
        Assert.Equal(["Failed", "Completed"], history.EnumerateArray().Select(h => h.GetProperty("status").GetString()));
        Assert.Equal(["MealTextParsing", "CoachMessage"], history.EnumerateArray().Select(h => h.GetProperty("feature").GetString()));

        var export = await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json);
        Assert.Equal(2, export.GetProperty("aiInteractions").GetArrayLength());
        Assert.False(export.GetProperty("aiInteractions")[0].TryGetProperty("responseJson", out _));
    }
}

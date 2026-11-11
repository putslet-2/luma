using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Luma.Nutrition.Membership;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Luma.Api.Application;

public sealed class RevenueCatOptions
{
    /// <summary>Must equal the Authorization header value configured for the webhook in RevenueCat. Server secret.</summary>
    public string WebhookAuthorization { get; set; } = "";

    /// <summary>The RevenueCat entitlement identifier that means Luma Premium.</summary>
    public string EntitlementId { get; set; } = "premium";

    /// <summary>Accept sandbox (test-store) purchases. Keep false in production.</summary>
    public bool AcceptSandbox { get; set; }
}

public sealed class MembershipOptions
{
    /// <summary>Development only: allows POST /api/membership/test-activate to simulate Premium.</summary>
    public bool AllowTestActivation { get; set; }
}

public sealed record MembershipOverview(
    MembershipPlan Plan,
    DateTimeOffset? ExpiresAt,
    string? Store,
    string? Source,
    IReadOnlyList<FeatureAllowance> Allowances,
    bool ShowAds);

public sealed class MembershipService(
    LumaDbContext db, MembershipRules rules, IOptions<RevenueCatOptions> revenueCat, IOptions<MembershipOptions> options,
    IAuditLog audit, TimeProvider clock, ILogger<MembershipService> log)
{
    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<MembershipPlan> PlanAsync(Guid userId, CancellationToken ct) =>
        await db.Memberships.AnyAsync(m => m.UserId == userId && m.ExpiresAt != null && m.ExpiresAt > Now, ct)
            ? MembershipPlan.Premium
            : MembershipPlan.Free;

    public async Task<FeatureAllowance> AllowanceAsync(Guid userId, MeteredFeature feature, CancellationToken ct)
    {
        var week = UsageWeek.Start(Now);
        var used = await db.AiUsage.Where(u => u.UserId == userId && u.Feature == feature && u.WeekStart == week).Select(u => u.Count).SingleOrDefaultAsync(ct);
        return Allowances.For(feature, await PlanAsync(userId, ct), used, rules, Now);
    }

    /// <summary>Throws 402 when a free member has used this week's allowance.</summary>
    public async Task EnsureAllowedAsync(Guid userId, MeteredFeature feature, CancellationToken ct)
    {
        if (!Allowances.CanUse(await AllowanceAsync(userId, feature, ct))) throw new ApiException(402, "premium_required");
    }

    /// <summary>Counts one successful use. Atomic, so parallel requests can't undercount.</summary>
    public Task RecordUseAsync(Guid userId, MeteredFeature feature, CancellationToken ct)
    {
        var week = UsageWeek.Start(Now);
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO account.ai_usage ("UserId", "Feature", "WeekStart", "Count") VALUES ({userId}, {feature.ToString()}, {week}, 1)
            ON CONFLICT ("UserId", "Feature", "WeekStart") DO UPDATE SET "Count" = account.ai_usage."Count" + 1
            """, ct);
    }

    public async Task<MembershipOverview> OverviewAsync(Guid userId, CancellationToken ct)
    {
        var membership = await db.Memberships.AsNoTracking().SingleOrDefaultAsync(m => m.UserId == userId, ct);
        var plan = await PlanAsync(userId, ct);
        var allowances = new List<FeatureAllowance>();
        foreach (var f in Enum.GetValues<MeteredFeature>()) allowances.Add(await AllowanceAsync(userId, f, ct));
        var targetStatus = await db.Targets.Where(t => t.UserId == userId && t.IsCurrent).Select(t => (SafetyStatus?)t.SafetyStatus).SingleOrDefaultAsync(ct);
        return new MembershipOverview(plan, plan == MembershipPlan.Premium ? membership?.ExpiresAt : null, membership?.Store, membership?.Source,
            allowances, AdPolicy.ShowAds(plan, targetStatus));
    }

    public async Task TestActivateAsync(Guid userId, int days, CancellationToken ct)
    {
        if (!options.Value.AllowTestActivation) throw new ApiException(404, "not_found");
        var m = await db.Memberships.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (m is null) db.Memberships.Add(m = new Membership { UserId = userId, Source = "Test" });
        m.Source = "Test";
        m.ExpiresAt = days > 0 ? Now.AddDays(Math.Min(days, 31)) : Now;
        m.Store = "TEST";
        audit.Record(userId, days > 0 ? "membership.test_activated" : "membership.test_deactivated");
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ RevenueCat webhooks

    public bool IsAuthorized(string? header)
    {
        var expected = revenueCat.Value.WebhookAuthorization;
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(header)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header), Encoding.UTF8.GetBytes(expected));
    }

    /// <summary>
    /// Applies one webhook event. Idempotent (event id), ignores events older than the last applied one, and only
    /// considers the Premium entitlement. The app sets RevenueCat's app user ID to the Luma user ID.
    /// </summary>
    public async Task HandleRevenueCatAsync(JsonElement envelope, CancellationToken ct)
    {
        if (!envelope.TryGetProperty("event", out var e)) throw new ApiException(400, "invalid_event");
        var id = Str(e, "id") ?? throw new ApiException(400, "invalid_event");
        var type = Str(e, "type") ?? "UNKNOWN";
        var environment = Str(e, "environment");
        if (await db.MembershipEvents.AnyAsync(x => x.EventId == id, ct)) return; // already processed

        var record = new MembershipEvent { EventId = id, Type = type, Environment = environment, ReceivedAt = Now };
        db.MembershipEvents.Add(record);

        var sandboxIgnored = environment == "SANDBOX" && !revenueCat.Value.AcceptSandbox;
        var eventAt = Ms(e, "event_timestamp_ms") ?? Now;
        var expiresAt = Ms(e, "expiration_at_ms");
        var entitlements = Strings(e, "entitlement_ids");
        var relevant = entitlements.Count == 0 || entitlements.Contains(revenueCat.Value.EntitlementId);

        if (!sandboxIgnored && relevant)
        {
            if (type == "TRANSFER")
            {
                foreach (var from in await ResolveUsersAsync(Strings(e, "transferred_from"), ct)) await ApplyAsync(from, eventAt, Now, null, ct);
                foreach (var to in await ResolveUsersAsync(Strings(e, "transferred_to"), ct)) await ApplyAsync(to, eventAt, expiresAt, e, ct);
            }
            else if (await ResolveUserAsync(e, ct) is { } userId)
            {
                record.UserId = userId;
                DateTimeOffset? newExpiry = type switch
                {
                    "EXPIRATION" => Now,                       // access ends
                    "TEST" or "SUBSCRIBER_ALIAS" or "EXPERIMENT_ENROLLMENT" or "VIRTUAL_CURRENCY_TRANSACTION" => null,
                    _ => expiresAt,                            // purchase, renewal, cancellation (keeps until expiry), billing issue, …
                };
                if (newExpiry is not null || type == "NON_RENEWING_PURCHASE") await ApplyAsync(userId, eventAt, newExpiry, e, ct);
            }
            else
            {
                log.LogWarning("RevenueCat event {EventId} ({Type}) for an unknown user.", id, type);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyAsync(Guid userId, DateTimeOffset eventAt, DateTimeOffset? expiresAt, JsonElement? e, CancellationToken ct)
    {
        var m = await db.Memberships.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (m is null) db.Memberships.Add(m = new Membership { UserId = userId, Source = "RevenueCat" });
        if (m.LastEventAt is { } last && eventAt < last) return; // out-of-order delivery
        m.Source = "RevenueCat";
        m.LastEventAt = eventAt;
        m.ExpiresAt = expiresAt;
        if (e is { } ev)
        {
            m.ProductId = Str(ev, "product_id") ?? m.ProductId;
            m.Store = Str(ev, "store") ?? m.Store;
            m.Environment = Str(ev, "environment") ?? m.Environment;
        }

        audit.Record(userId, "membership.updated", nameof(Membership), m.Id);
    }

    private async Task<Guid?> ResolveUserAsync(JsonElement e, CancellationToken ct)
    {
        var ids = new List<string>();
        if (Str(e, "app_user_id") is { } a) ids.Add(a);
        if (Str(e, "original_app_user_id") is { } o) ids.Add(o);
        ids.AddRange(Strings(e, "aliases"));
        return (await ResolveUsersAsync(ids, ct)).Cast<Guid?>().FirstOrDefault();
    }

    private async Task<List<Guid>> ResolveUsersAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var guids = ids.Select(i => Guid.TryParse(i, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
        return guids.Count == 0 ? [] : await db.Accounts.Where(a => guids.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTimeOffset? Ms(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeMilliseconds(v.GetInt64()) : null;

    private static List<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [];
}

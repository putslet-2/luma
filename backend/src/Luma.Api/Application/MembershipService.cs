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
    /// <summary>
    /// Development/Testing only: allows POST /api/membership/test-activate to simulate Premium. The API refuses to start
    /// with this on in any other environment.
    /// </summary>
    public bool AllowTestActivation { get; set; }

    /// <summary>
    /// Emails of the accounts that may use test activation (set with dotnet user-secrets). Nobody else can, even in
    /// Development. Empty = nobody.
    /// </summary>
    public List<string> TestAccounts { get; set; } = [];

    /// <summary>
    /// Show the Free plan's (non-personalised) banner ads. Off until the app asks EEA/UK users for ad consent (Google
    /// UMP / IAB TCF); turn on only after that ships.
    /// </summary>
    public bool AdsEnabled { get; set; }
}

/// <summary>What the account may use right now. Decided on the server; the app only displays it.</summary>
/// <param name="Ai">A new AI request would be accepted by the quota.</param>
/// <param name="CustomMacroDistribution">Premium only.</param>
/// <param name="AdvancedReports">Premium only.</param>
public sealed record Entitlements(bool Ai, bool CustomMacroDistribution, bool AdvancedReports);

public sealed record MembershipOverview(
    MembershipPlan Plan,
    DateTimeOffset? ExpiresAt,
    string? Store,
    string? Source,
    AiQuota AiUsage,
    Entitlements Entitlements,
    bool ShowAds,
    bool TestActivationAvailable = false);

public sealed class MembershipService(
    LumaDbContext db, IOptions<RevenueCatOptions> revenueCat, IOptions<MembershipOptions> options,
    IAuditLog audit, TimeProvider clock, ILogger<MembershipService> log, IHostEnvironment environment)
{
    private DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>The only environments where test activation may ever be switched on.</summary>
    public static bool IsTestActivationEnvironment(IHostEnvironment env) => env.IsDevelopment() || env.IsEnvironment("Testing");

    /// <summary>Test activation needs all three: a Development/Testing server, the flag, and an allowlisted account.</summary>
    public async Task<bool> CanTestActivateAsync(Guid userId, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.AllowTestActivation || !IsTestActivationEnvironment(environment) || o.TestAccounts.Count == 0) return false;
        var email = await db.Accounts.Where(a => a.Id == userId).Select(a => a.Email).SingleOrDefaultAsync(ct);
        return email is not null && o.TestAccounts.Any(t => string.Equals(t.Trim(), email, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<MembershipPlan> PlanAsync(Guid userId, CancellationToken ct) =>
        await db.Memberships.AnyAsync(m => m.UserId == userId && m.ExpiresAt != null && m.ExpiresAt > Now, ct)
            ? MembershipPlan.Premium
            : MembershipPlan.Free;

    public async Task<MembershipOverview> OverviewAsync(Guid userId, AiQuota aiUsage, CancellationToken ct)
    {
        var membership = await db.Memberships.AsNoTracking().SingleOrDefaultAsync(m => m.UserId == userId, ct);
        var plan = aiUsage.Plan;
        var targetStatus = await db.Targets.Where(t => t.UserId == userId && t.IsCurrent).Select(t => (SafetyStatus?)t.SafetyStatus).SingleOrDefaultAsync(ct);
        var premiumFeatures = AiUsagePolicy.HasPremiumFeatures(plan);
        return new MembershipOverview(plan, plan == MembershipPlan.Premium ? membership?.ExpiresAt : null, membership?.Store, membership?.Source,
            aiUsage, new Entitlements(aiUsage.AiAvailable, premiumFeatures, premiumFeatures), options.Value.AdsEnabled && AdPolicy.ShowAds(plan, targetStatus),
            await CanTestActivateAsync(userId, ct)); // only for allowlisted test accounts on a development server
    }

    public async Task TestActivateAsync(Guid userId, int days, CancellationToken ct)
    {
        // Same answer for "switched off" and "not your account", so the endpoint can't be probed.
        if (!await CanTestActivateAsync(userId, ct)) throw new ApiException(404, "not_found");
        days = Math.Clamp(days, 0, 31);
        var m = await db.Memberships.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (m is null) db.Memberships.Add(m = new Membership { UserId = userId, Source = "Test" });
        m.Source = "Test";
        m.ExpiresAt = days > 0 ? Now.AddDays(days) : Now;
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

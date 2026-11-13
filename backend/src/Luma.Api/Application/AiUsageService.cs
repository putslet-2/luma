using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Luma.Infrastructure.Data;
using Luma.Nutrition.Membership;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Luma.Api.Application;

/// <summary>What an AI call produced. <paramref name="Consumes"/> is true only for a valid, usable result.</summary>
public sealed record AiRun<T>(T Value, bool Consumes, AiInteractionStatus NotConsumedStatus = AiInteractionStatus.Failed, string? NotConsumedCode = null);

public sealed record AiInteractionResponse(Guid InteractionId, AiFeature Feature, AiInteractionStatus Status, MembershipPlan Plan,
    DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);

/// <summary>
/// The one place AI usage is metered. Every AI entry point runs its AI call through <see cref="RunAsync{T}"/>:
/// <list type="number">
/// <item>Reserve: inside a transaction holding a row lock on the account, check plan and quota and insert a
/// <c>Reserved</c> ledger row. Concurrent requests for one account queue on the lock, so they can't overspend.</item>
/// <item>Call the AI (outside the transaction).</item>
/// <item>Commit (<c>Completed</c>, consumes one interaction) or release (<c>Failed</c>/<c>Declined</c>, consumes nothing).</item>
/// </list>
/// Requests are identified by the <c>Idempotency-Key</c> header: a retry of a completed request replays the stored result
/// without calling the AI or charging again. Identity comes only from the authenticated token.
/// </summary>
public sealed partial class AiUsageService(
    LumaDbContext db, MembershipService membership, MembershipRules rules, IHttpContextAccessor http, IOptions<AuthOptions> auth,
    IAuditLog audit, TimeProvider clock, ILogger<AiUsageService> log)
{
    public const string IdempotencyHeader = "Idempotency-Key";

    private DateTimeOffset Now => clock.GetUtcNow();
    private DateTimeOffset StaleBefore => Now.AddMinutes(-rules.ReservationTimeoutMinutes);

    [GeneratedRegex("^[A-Za-z0-9_-]{8,64}$")]
    private static partial Regex KeyFormat();

    // ------------------------------------------------------------------ quota

    public async Task<AiQuota> QuotaAsync(Guid userId, CancellationToken ct)
    {
        var plan = await membership.PlanAsync(userId, ct);
        var freeUsed = await db.AiInteractions.CountAsync(i => i.UserId == userId && i.Plan == MembershipPlan.Free && i.Status == AiInteractionStatus.Completed, ct);
        var dayStart = AiUsagePolicy.DayStart(Now);
        var premiumToday = plan == MembershipPlan.Premium
            ? await db.AiInteractions.CountAsync(i => i.UserId == userId && i.Plan == MembershipPlan.Premium && i.Status == AiInteractionStatus.Completed && i.CreatedAt >= dayStart, ct)
            : 0;
        return AiUsagePolicy.Quota(plan, freeUsed, premiumToday, rules, Now);
    }

    public async Task<IReadOnlyList<AiInteractionResponse>> HistoryAsync(Guid userId, int limit, CancellationToken ct) =>
        await db.AiInteractions.AsNoTracking().Where(i => i.UserId == userId).OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(Math.Clamp(limit, 1, 200))
            .Select(i => new AiInteractionResponse(i.Id, i.Feature, i.Status, i.Plan, i.CreatedAt, i.CompletedAt)).ToListAsync(ct);

    // ------------------------------------------------------------------ metering

    /// <summary>
    /// Runs one AI request under the usage policy. <paramref name="payload"/> identifies the request's content (text, image
    /// hash, …) so a reused idempotency key with different content is rejected. Exceptions from <paramref name="run"/>
    /// release the reservation and propagate.
    /// </summary>
    public async Task<T> RunAsync<T>(Guid userId, AiFeature feature, string payload, Func<CancellationToken, Task<AiRun<T>>> run, CancellationToken ct)
    {
        var requestId = RequestId();
        var fingerprint = Hash($"{feature}\n{payload}");
        var (interaction, replay) = await ReserveAsync(userId, feature, requestId, fingerprint, ct);
        if (replay is not null)
        {
            log.LogInformation("AI request {RequestId} replayed for free.", requestId);
            return Json.Deserialize<T>(replay);
        }

        AiRun<T> result;
        try
        {
            result = await run(ct);
        }
        catch (Exception ex)
        {
            var (status, code) = ex switch
            {
                ApiException { Code: "ai_declined" } => (AiInteractionStatus.Declined, "ai_declined"),
                ApiException api => (AiInteractionStatus.Failed, api.Code),
                OperationCanceledException => (AiInteractionStatus.Failed, "cancelled"),
                _ => (AiInteractionStatus.Failed, "server_error"),
            };
            await ReleaseAsync(interaction.Id, status, code);
            throw;
        }

        if (!result.Consumes)
        {
            await ReleaseAsync(interaction.Id, result.NotConsumedStatus, result.NotConsumedCode);
            return result.Value;
        }

        interaction.Status = AiInteractionStatus.Completed;
        interaction.CompletedAt = Now;
        interaction.FailureCode = null;
        interaction.ResponseJson = Json.Serialize(result.Value);
        audit.Record(userId, "ai.interaction_completed", nameof(AiInteraction), interaction.Id);
        await db.SaveChangesAsync(CancellationToken.None); // the AI already answered; don't lose the charge to a late cancel
        return result.Value;
    }

    private async Task<(AiInteraction Interaction, string? Replay)> ReserveAsync(Guid userId, AiFeature feature, string requestId, string fingerprint, CancellationToken ct)
    {
        var plan = await membership.PlanAsync(userId, ct);
        var network = NetworkHash();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Serialises AI reservations per account: a second concurrent request waits here until the first has reserved.
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM account.accounts WHERE "Id" = {userId} FOR UPDATE""", ct);

            var existing = await db.AiInteractions.SingleOrDefaultAsync(i => i.UserId == userId && i.RequestId == requestId, ct);
            if (existing is not null)
            {
                if (existing.Feature != feature || existing.Fingerprint != fingerprint)
                    throw new ApiException(409, "IDEMPOTENCY_KEY_REUSED", "This Idempotency-Key was already used for a different request.");
                if (existing.Status == AiInteractionStatus.Completed)
                {
                    await tx.CommitAsync(ct);
                    return (existing, existing.ResponseJson ?? throw new ApiException(409, "AI_REQUEST_ALREADY_COMPLETED"));
                }

                if (existing.Status == AiInteractionStatus.Reserved && existing.ReservedAt > StaleBefore)
                    throw new ApiException(409, "AI_REQUEST_IN_PROGRESS");
            }

            await EnforceAsync(userId, plan, network, existing?.Id, ct);

            if (existing is null)
            {
                existing = new AiInteraction { UserId = userId, Feature = feature, RequestId = requestId, Fingerprint = fingerprint, CreatedAt = Now };
                db.AiInteractions.Add(existing);
            }
            else
            {
                existing.Attempts++; // retry of a failed/declined/abandoned attempt: same interaction, quota checked again
            }

            existing.Status = AiInteractionStatus.Reserved;
            existing.Plan = plan;
            existing.NetworkHash = network;
            existing.ReservedAt = Now;
            existing.CompletedAt = null;
            existing.FailureCode = null;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.Entry(existing).State = EntityState.Detached;
                // The same key was inserted by a parallel request (keys are unique per user).
                throw new ApiException(409, "AI_REQUEST_IN_PROGRESS");
            }

            await tx.CommitAsync(ct);
            return (existing, (string?)null);
        });
    }

    private async Task EnforceAsync(Guid userId, MembershipPlan plan, string? network, Guid? exclude, CancellationToken ct)
    {
        var stale = StaleBefore;
        var counted = db.AiInteractions.Where(i => i.Id != exclude &&
            (i.Status == AiInteractionStatus.Completed || (i.Status == AiInteractionStatus.Reserved && i.ReservedAt > stale)));
        var mine = counted.Where(i => i.UserId == userId);
        var dayStart = AiUsagePolicy.DayStart(Now);
        var since = Now.AddHours(-24);

        var counts = new AiUsageCounts(
            FreeUsed: await mine.CountAsync(i => i.Plan == MembershipPlan.Free, ct),
            PremiumUsedToday: plan == MembershipPlan.Premium ? await mine.CountAsync(i => i.Plan == MembershipPlan.Premium && i.CreatedAt >= dayStart, ct) : 0,
            InFlight: await mine.CountAsync(i => i.Status == AiInteractionStatus.Reserved, ct),
            NetworkFreeLast24Hours: plan == MembershipPlan.Free && network is not null
                ? await counted.CountAsync(i => i.NetworkHash == network && i.Plan == MembershipPlan.Free && i.CreatedAt >= since, ct)
                : 0);

        switch (AiUsagePolicy.Check(plan, counts, rules))
        {
            case AiDenial.None:
                return;
            case AiDenial.QuotaExceeded:
                throw new ApiException(402, "AI_QUOTA_EXCEEDED", "You have used your free AI interactions.", new Dictionary<string, object?>
                {
                    ["freeLimit"] = rules.FreeLifetimeInteractions,
                    ["usedInteractions"] = Math.Min(counts.FreeUsed, rules.FreeLifetimeInteractions),
                    ["remainingInteractions"] = 0,
                    ["upgradeAvailable"] = true,
                });
            case AiDenial.FairUseExceeded:
                throw new ApiException(429, "AI_FAIR_USE_EXCEEDED", "Today's fair-use limit for AI is reached.", new Dictionary<string, object?>
                {
                    ["fairUseLimit"] = rules.PremiumInteractionsPerDay,
                    ["resetsAt"] = dayStart.AddDays(1),
                });
            case AiDenial.TooManyInFlight:
                throw new ApiException(429, "AI_TOO_MANY_IN_FLIGHT", "Wait for your other AI request to finish.");
            default:
                log.LogWarning("Free AI network cap reached for user {UserId}.", userId);
                throw new ApiException(429, "AI_NETWORK_LIMIT", "Too many free AI requests from this network today.");
        }
    }

    /// <summary>Marks an attempt as not consumed. Uses a direct update so it never saves the failed request's half-done changes.</summary>
    private Task ReleaseAsync(Guid interactionId, AiInteractionStatus status, string? code) =>
        db.AiInteractions.Where(i => i.Id == interactionId && i.Status == AiInteractionStatus.Reserved)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, status).SetProperty(i => i.FailureCode, code).SetProperty(i => i.CompletedAt, Now),
                CancellationToken.None);

    /// <summary>Clears stored results once they can no longer be replayed. Called by the retention worker.</summary>
    public Task<int> PurgeReplaysAsync(CancellationToken ct)
    {
        var before = Now.AddHours(-rules.ReplayWindowHours);
        return db.AiInteractions.Where(i => i.ResponseJson != null && i.CompletedAt < before)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ResponseJson, (string?)null), ct);
    }

    // ------------------------------------------------------------------ request identity

    private string RequestId()
    {
        var header = http.HttpContext?.Request.Headers[IdempotencyHeader].FirstOrDefault();
        if (string.IsNullOrEmpty(header)) return Guid.NewGuid().ToString("N"); // no key: every request is distinct
        if (!KeyFormat().IsMatch(header)) throw new ApiException(400, "invalid_idempotency_key", "Idempotency-Key must be 8-64 characters: letters, digits, '-' or '_'.");
        return header;
    }

    /// <summary>HMAC of the client IP with a key derived from the server's signing key. The raw IP is never stored.</summary>
    private string? NetworkHash()
    {
        var ip = http.HttpContext?.Connection.RemoteIpAddress;
        if (ip is null) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        // IPv6 clients usually own a whole /64; group by it so rotating addresses doesn't escape the cap.
        var bytes = ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? ip.GetAddressBytes()[..8] : ip.GetAddressBytes();
        var key = SHA256.HashData(Encoding.UTF8.GetBytes("luma-ai-network:" + auth.Value.SigningKey));
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, bytes));
    }

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));
}

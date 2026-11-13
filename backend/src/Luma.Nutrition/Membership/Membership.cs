namespace Luma.Nutrition.Membership;

public enum MembershipPlan
{
    Free,
    Premium,
}

/// <summary>
/// Every AI feature. All of them draw on the same quota: Free accounts get a small lifetime pool shared across features,
/// Premium accounts a fair-use cap. Deterministic features (calculations, food search, manual logging, the TACO meal
/// suggestions, the weekly review, the dashboard) are not AI features and are never metered.
/// </summary>
public enum AiFeature
{
    CoachMessage,
    MealTextParsing,
    MealPhotoRecognition,

    /// <summary>Reserved for AI-generated meal suggestions (today's suggestions are deterministic and free).</summary>
    MealSuggestion,

    /// <summary>Reserved for AI-written weekly explanations (today's weekly review is deterministic and free).</summary>
    WeeklyExplanation,

    /// <summary>Reserved for AI meal planning.</summary>
    MealPlanning,
}

/// <summary>Lifecycle of one AI interaction in the usage ledger.</summary>
public enum AiInteractionStatus
{
    /// <summary>Quota reserved, AI call in progress. Counts toward the quota until it completes, fails or times out.</summary>
    Reserved,

    /// <summary>The AI returned a valid result and Luma returned it. The only status that consumes an interaction.</summary>
    Completed,

    /// <summary>Technical failure (AI unavailable, invalid AI output, server error, cancelled). Consumes nothing.</summary>
    Failed,

    /// <summary>The AI declined the request (e.g. out of scope). Consumes nothing.</summary>
    Declined,
}

/// <summary>AI usage policy. Bound from the <c>MembershipRules</c> configuration section.</summary>
public sealed class MembershipRules
{
    /// <summary>AI interactions a Free account gets for its whole lifetime, shared across every AI feature.</summary>
    public int FreeLifetimeInteractions { get; set; } = 2;

    /// <summary>Premium fair use: AI interactions per UTC day.</summary>
    public int PremiumInteractionsPerDay { get; set; } = 100;

    /// <summary>AI requests one account may have running at the same time.</summary>
    public int MaxInFlightPerUser { get; set; } = 2;

    /// <summary>
    /// Free-plan interactions per network (keyed hash of the client IP) per rolling 24 hours, across all accounts. Limits
    /// farming free interactions with many new accounts.
    /// </summary>
    public int FreeInteractionsPerNetworkPerDay { get; set; } = 20;

    /// <summary>A reservation older than this is treated as abandoned (e.g. the server restarted mid-call) and no longer counts.</summary>
    public int ReservationTimeoutMinutes { get; set; } = 5;

    /// <summary>How long a completed result is kept (encrypted) so a retry with the same idempotency key gets it again for free.</summary>
    public int ReplayWindowHours { get; set; } = 24;
}

/// <summary>What the ledger says about an account right now. Active reservations count as used.</summary>
public sealed record AiUsageCounts(int FreeUsed, int PremiumUsedToday, int InFlight, int NetworkFreeLast24Hours);

public enum AiDenial
{
    None,

    /// <summary>Free account has used its lifetime pool.</summary>
    QuotaExceeded,

    /// <summary>Premium account reached today's fair-use cap.</summary>
    FairUseExceeded,

    /// <summary>Too many AI requests running at once for this account.</summary>
    TooManyInFlight,

    /// <summary>Too many free interactions from this network today.</summary>
    NetworkLimit,
}

/// <param name="UsedInteractions">Free interactions consumed (lifetime). Interactions made while Premium never count here.</param>
/// <param name="RemainingInteractions">Free interactions left. Kept while Premium, so they are still there if Premium ends.</param>
/// <param name="AiAvailable">Whether a new AI request would be allowed by the quota right now.</param>
/// <param name="FairUseLimit">Premium's daily fair-use cap (shown to Free accounts too, as what Premium includes).</param>
/// <param name="FairUseUsed">Premium only: AI interactions used today.</param>
public sealed record AiQuota(
    MembershipPlan Plan,
    int FreeLimit,
    int UsedInteractions,
    int RemainingInteractions,
    bool AiAvailable,
    bool UpgradeAvailable,
    int? FairUseLimit,
    int? FairUseUsed,
    DateTimeOffset? FairUseResetsAt);

public static class AiUsagePolicy
{
    /// <summary>Premium fair use resets at 00:00 UTC.</summary>
    public static DateTimeOffset DayStart(DateTimeOffset now)
    {
        var u = now.UtcDateTime;
        return new DateTimeOffset(u.Year, u.Month, u.Day, 0, 0, 0, TimeSpan.Zero);
    }

    public static AiQuota Quota(MembershipPlan plan, int freeUsed, int premiumUsedToday, MembershipRules rules, DateTimeOffset now)
    {
        var remaining = Math.Max(0, rules.FreeLifetimeInteractions - freeUsed);
        return plan == MembershipPlan.Premium
            ? new AiQuota(plan, rules.FreeLifetimeInteractions, freeUsed, remaining, premiumUsedToday < rules.PremiumInteractionsPerDay, false,
                rules.PremiumInteractionsPerDay, premiumUsedToday, DayStart(now).AddDays(1))
            : new AiQuota(plan, rules.FreeLifetimeInteractions, freeUsed, remaining, remaining > 0, true, rules.PremiumInteractionsPerDay, null, null);
    }

    /// <summary>Decides whether one more AI request may start. Checked on the server, under a lock, before calling the AI.</summary>
    public static AiDenial Check(MembershipPlan plan, AiUsageCounts counts, MembershipRules rules)
    {
        if (plan == MembershipPlan.Premium)
        {
            if (counts.PremiumUsedToday >= rules.PremiumInteractionsPerDay) return AiDenial.FairUseExceeded;
            return counts.InFlight >= rules.MaxInFlightPerUser ? AiDenial.TooManyInFlight : AiDenial.None;
        }

        if (counts.FreeUsed >= rules.FreeLifetimeInteractions) return AiDenial.QuotaExceeded;
        if (counts.InFlight >= rules.MaxInFlightPerUser) return AiDenial.TooManyInFlight;
        return counts.NetworkFreeLast24Hours >= rules.FreeInteractionsPerNetworkPerDay ? AiDenial.NetworkLimit : AiDenial.None;
    }

    /// <summary>Premium-only features other than AI.</summary>
    public static bool HasPremiumFeatures(MembershipPlan plan) => plan == MembershipPlan.Premium;
}

/// <summary>
/// Whether to show ads. Never for Premium members, and never for people whose profile says automated calorie
/// targets aren't appropriate (e.g. eating-disorder history): food and diet advertising could be harmful there.
/// This decision stays on Luma's server; no health information is passed to the ad network.
/// </summary>
public static class AdPolicy
{
    public static bool ShowAds(MembershipPlan plan, SafetyStatus? targetStatus) =>
        plan == MembershipPlan.Free && targetStatus is not SafetyStatus.ReferralRecommended;
}

using System.Globalization;

namespace Luma.Nutrition.Membership;

public enum MembershipPlan
{
    Free,
    Premium,
}

/// <summary>AI features with weekly free allowances. Meal description by text is free and unlimited.</summary>
public enum MeteredFeature
{
    PhotoAnalysis,
    CoachMessage,
}

public sealed class MembershipRules
{
    public int FreePhotoAnalysesPerWeek { get; set; } = 3;
    public int FreeCoachMessagesPerWeek { get; set; } = 5;

    public int FreeAllowance(MeteredFeature f) => f switch
    {
        MeteredFeature.PhotoAnalysis => FreePhotoAnalysesPerWeek,
        _ => FreeCoachMessagesPerWeek,
    };
}

public sealed record FeatureAllowance(MeteredFeature Feature, int Used, int? Limit, int? Remaining, DateOnly ResetsOn);

public static class UsageWeek
{
    /// <summary>Allowances reset every Monday 00:00 UTC (ISO week).</summary>
    public static DateOnly Start(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(now.UtcDateTime);
        var offset = ((int)day.DayOfWeek + 6) % 7; // Monday = 0
        return day.AddDays(-offset);
    }

    public static string Key(DateTimeOffset now) => Start(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public static class Allowances
{
    /// <summary>Premium members are unlimited; free members get the weekly allowance.</summary>
    public static FeatureAllowance For(MeteredFeature feature, MembershipPlan plan, int used, MembershipRules rules, DateTimeOffset now)
    {
        var resets = UsageWeek.Start(now).AddDays(7);
        if (plan == MembershipPlan.Premium) return new(feature, used, null, null, resets);
        var limit = rules.FreeAllowance(feature);
        return new(feature, used, limit, Math.Max(0, limit - used), resets);
    }

    public static bool CanUse(FeatureAllowance a) => a.Remaining is null || a.Remaining > 0;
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

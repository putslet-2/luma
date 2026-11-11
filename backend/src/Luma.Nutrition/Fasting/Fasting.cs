namespace Luma.Nutrition.Fasting;

/// <summary>Time-restricted eating schedules Luma offers. Longer protocols (20:4, OMAD, multi-day) are not offered.</summary>
public enum FastingProtocol
{
    /// <summary>12 h fast / 12 h eating window — the gentlest start.</summary>
    TwelveTwelve,

    /// <summary>14 h fast / 10 h eating window.</summary>
    FourteenTen,

    /// <summary>16 h fast / 8 h eating window.</summary>
    SixteenEight,
}

public enum FastingEligibilityStatus
{
    Eligible,
    NotRecommended,
    InsufficientData,
}

public sealed record FastingEligibility(FastingEligibilityStatus Status, IReadOnlyList<ExplanationItem> Explanation);

public sealed class FastingRules
{
    public string Version { get; set; } = "2026.11.0-draft";

    /// <summary>Longest fast Luma will schedule. Defaults to 16 h (16:8).</summary>
    public int MaximumFastingHours { get; set; } = 16;

    /// <summary>A running fast is ended automatically after this many hours, whatever the plan.</summary>
    public int HardStopHours { get; set; } = 24;

    public int MinimumAgeYears { get; set; } = 18;
    public int MaximumAgeYears { get; set; } = 80;
    public double MinimumBmi { get; set; } = 18.5;

    /// <summary>Any of these flags makes fasting not recommended (same list as automated calorie targets).</summary>
    public List<SafetyFlag> BlockingFlags { get; set; } =
    [
        SafetyFlag.Pregnant,
        SafetyFlag.Breastfeeding,
        SafetyFlag.EatingDisorderHistory,
        SafetyFlag.DiabetesOnGlucoseLoweringMedication,
        SafetyFlag.ChronicKidneyDisease,
        SafetyFlag.RecentBariatricSurgery,
        SafetyFlag.OtherConditionRequiringIndividualCare,
    ];

    public static int FastingHours(FastingProtocol p) => p switch
    {
        FastingProtocol.TwelveTwelve => 12,
        FastingProtocol.FourteenTen => 14,
        _ => 16,
    };
}

/// <summary>
/// Decides whether Luma may support fasting for a user. Uses the same safety questionnaire as the calorie
/// engine. Unknown answers are not treated as safe.
/// </summary>
public static class FastingSafety
{
    public static FastingEligibility Evaluate(NutritionProfile p, FastingRules rules, DateOnly today)
    {
        var why = new List<ExplanationItem>();
        if (!p.SafetyQuestionnaireCompleted)
        {
            why.Add(new("safety_questionnaire_required"));
            return new(FastingEligibilityStatus.InsufficientData, why);
        }

        if (p.DateOfBirth is not { } dob)
        {
            why.Add(new("fasting_needs_age"));
            return new(FastingEligibilityStatus.InsufficientData, why);
        }

        var age = NutritionCalculationService.AgeOn(dob, today);
        if (age < rules.MinimumAgeYears) why.Add(new("fasting_not_under_age", ("minimumAge", rules.MinimumAgeYears)));
        if (age > rules.MaximumAgeYears) why.Add(new("fasting_not_older_age", ("maximumAge", rules.MaximumAgeYears)));
        foreach (var flag in p.SafetyFlags.Where(rules.BlockingFlags.Contains).Distinct())
        {
            why.Add(new("fasting_not_flag_" + Snake(flag.ToString())));
        }

        if (p.WeightKg is { } w && p.HeightCm is { } h && NutritionCalculationService.Bmi(w, h) < rules.MinimumBmi)
        {
            why.Add(new("fasting_not_low_bmi"));
        }

        if (why.Count > 0)
        {
            why.Add(new("fasting_professional_guidance"));
            return new(FastingEligibilityStatus.NotRecommended, why);
        }

        why.Add(new("fasting_eligible_info", ("maxHours", rules.MaximumFastingHours)));
        return new(FastingEligibilityStatus.Eligible, why);
    }

    /// <summary>Protocols the user may choose: none when not eligible, otherwise those within the maximum.</summary>
    public static IReadOnlyList<FastingProtocol> AllowedProtocols(FastingEligibility e, FastingRules rules) =>
        e.Status != FastingEligibilityStatus.Eligible
            ? []
            : Enum.GetValues<FastingProtocol>().Where(p => FastingRules.FastingHours(p) <= rules.MaximumFastingHours).ToList();

    private static string Snake(string pascal) =>
        string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

/// <summary>Where a fast is right now. Time is always UTC; the app shows it in local time.</summary>
public sealed record FastingStatus(
    bool Active,
    DateTimeOffset? StartedAt,
    DateTimeOffset? TargetEndAt,
    double ElapsedHours,
    double RemainingHours,
    double ProgressPercent,
    bool TargetReached);

public static class FastingClock
{
    public static FastingStatus Status(DateTimeOffset? startedAt, int targetHours, DateTimeOffset now)
    {
        if (startedAt is not { } start || now < start)
        {
            return new(false, null, null, 0, 0, 0, false);
        }

        var elapsed = (now - start).TotalHours;
        var remaining = Math.Max(0, targetHours - elapsed);
        return new(true, start, start.AddHours(targetHours), Math.Round(elapsed, 2), Math.Round(remaining, 2),
            Math.Round(Math.Min(100, elapsed / targetHours * 100), 1), elapsed >= targetHours);
    }
}

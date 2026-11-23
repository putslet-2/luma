namespace Luma.Nutrition;

public sealed record WeightRecord(DateOnly Date, double WeightKg);

/// <summary>One diary day. <paramref name="MarkedComplete"/> is the user's own "I logged everything today".</summary>
public sealed record DiaryDayRecord(DateOnly Date, int MealsLogged, int Calories, bool MarkedComplete);

public sealed record ActivityRecord(DateOnly Date, int Minutes);

/// <summary>Self-reported 1-5 scales, 5 = best (energy high, hunger comfortable, mood good).</summary>
public sealed record WellbeingRecord(DateOnly Date, int Energy, int Hunger, int Mood);

public sealed record WeeklyReviewRequest
{
    public required DateOnly ReviewDate { get; init; }

    /// <summary>The request that produced the user's current target (profile + accepted adjustment).</summary>
    public required NutritionCalculationRequest CurrentCalculation { get; init; }

    /// <summary>Only data on or after this date is used to judge the current target.</summary>
    public required DateOnly TargetEffectiveSince { get; init; }

    public IReadOnlyList<WeightRecord> Weights { get; init; } = [];
    public IReadOnlyList<DiaryDayRecord> DiaryDays { get; init; } = [];
    public IReadOnlyList<ActivityRecord> Activities { get; init; } = [];
    public IReadOnlyList<WellbeingRecord> Wellbeing { get; init; } = [];
}

public enum WeeklyReviewStatus
{
    InsufficientData,
    NoChangeRecommended,
    AdjustmentProposed,
    GoalReviewSuggested,
    NotAvailable,
}

public sealed record WeekSummary(
    DateOnly WeekStart, DateOnly WeekEnd, int WeighIns, double? AverageWeightKg, int DiaryDaysLogged,
    int? AverageLoggedCalories, int ActivityMinutes, double? AverageWellbeing, bool IsConsistent);

public sealed record TargetAdjustmentProposal(
    int DeltaKcal, int NewAcceptedAdjustmentKcal, NutritionTargetValues ProposedTarget, string ReasonCode);

public sealed record WeeklyReviewResult
{
    public required WeeklyReviewStatus Status { get; init; }
    public required DateOnly PeriodStart { get; init; }
    public required DateOnly PeriodEnd { get; init; }
    public required IReadOnlyList<WeekSummary> Weeks { get; init; }
    public double? TrendKgPerWeek { get; init; }
    public int ConsistentWeeks { get; init; }
    public double DiaryCompleteness { get; init; }
    public IReadOnlyList<string> DataIssues { get; init; } = [];
    public TargetAdjustmentProposal? Proposal { get; init; }
    public bool RequiresUserConfirmation => Proposal is not null;
    public required IReadOnlyList<ExplanationItem> Explanation { get; init; }
    public required string ReviewVersion { get; init; }
    public required string RuleSetVersion { get; init; }
}

public sealed class WeeklyReviewRules
{
    public int WindowWeeks { get; set; } = 4;

    /// <summary>Consistent weeks needed before any change is considered (spec: 2-4).</summary>
    public int MinimumConsistentWeeks { get; set; } = 3;
    public int MinimumWeighInsPerWeek { get; set; } = 2;
    public int MinimumDiaryDaysPerWeek { get; set; } = 4;

    /// <summary>Distinct weigh-in days needed before a trend is computed at all. A single weigh-in never changes a target.</summary>
    public int MinimumWeighInDaysForTrend { get; set; } = 4;

    /// <summary>A weigh-in further than this fraction from the window median is treated as unreliable.</summary>
    public double OutlierFractionFromMedian { get; set; } = 0.05;

    public int AdjustmentStepKcal { get; set; } = 100;

    /// <summary>Approximate energy content of 1 kg body-weight change, used only to compare trends with expectations.</summary>
    public double KcalPerKgBodyWeight { get; set; } = 7700;

    /// <summary>Weight loss faster than this fraction of body weight per week is considered too fast.</summary>
    public double MaximumLossFractionPerWeek { get; set; } = 0.01;

    /// <summary>Weight gain faster than this fraction per week is considered too fast for a gain goal.</summary>
    public double MaximumGainFractionPerWeek { get; set; } = 0.005;

    /// <summary>Observed change below this share of the expected change counts as a plateau.</summary>
    public double PlateauShareOfExpected { get; set; } = 0.25;

    public double MaintenanceToleranceKgPerWeek { get; set; } = 0.2;

    /// <summary>Average wellbeing at or below this (1-5) blocks any reduction in calories.</summary>
    public double LowWellbeingThreshold { get; set; } = 2.5;
}

public interface IWeeklyProgressReviewService
{
    WeeklyReviewResult Review(WeeklyReviewRequest request);
}

public sealed class WeeklyProgressReviewService(
    INutritionCalculationService calculator, NutritionRuleSet nutritionRules, WeeklyReviewRules rules) : IWeeklyProgressReviewService
{
    public const string ReviewVersion = "1.0.0";

    public WeeklyReviewResult Review(WeeklyReviewRequest request)
    {
        var explanation = new List<ExplanationItem>();
        var issues = new List<string>();
        var periodEnd = request.ReviewDate;
        var windowStart = periodEnd.AddDays(-(7 * rules.WindowWeeks) + 1);
        var periodStart = request.TargetEffectiveSince > windowStart ? request.TargetEffectiveSince : windowStart;

        var current = calculator.Calculate(request.CurrentCalculation);

        // --- Clean weight data ---------------------------------------------------------
        var inPeriod = request.Weights.Where(w => w.Date >= periodStart && w.Date <= periodEnd).ToList();
        var daily = inPeriod.GroupBy(w => w.Date).Select(g => new WeightRecord(g.Key, g.Average(x => x.WeightKg))).OrderBy(w => w.Date).ToList();
        if (daily.Count < inPeriod.Count) issues.Add("multiple_weigh_ins_same_day_averaged");

        if (daily.Count >= 3)
        {
            var median = Median(daily.Select(w => w.WeightKg));
            var outliers = daily.Where(w => Math.Abs(w.WeightKg - median) > median * rules.OutlierFractionFromMedian).ToList();
            if (outliers.Count > 0)
            {
                issues.Add("unreliable_weigh_ins_excluded");
                explanation.Add(new("review_outliers_excluded", ("count", outliers.Count)));
                daily = daily.Except(outliers).ToList();
            }
        }

        // --- Weekly buckets (most recent last) ---------------------------------------
        var weeks = new List<WeekSummary>();
        for (var i = rules.WindowWeeks - 1; i >= 0; i--)
        {
            var end = periodEnd.AddDays(-7 * i);
            var start = end.AddDays(-6);
            if (end < periodStart) continue;
            if (start < periodStart) start = periodStart;

            var w = daily.Where(x => x.Date >= start && x.Date <= end).ToList();
            var diary = request.DiaryDays.Where(x => x.Date >= start && x.Date <= end && (x.MarkedComplete || x.MealsLogged >= 2)).ToList();
            var act = request.Activities.Where(x => x.Date >= start && x.Date <= end).Sum(x => x.Minutes);
            var wb = request.Wellbeing.Where(x => x.Date >= start && x.Date <= end).ToList();
            var fullWeek = end.DayNumber - start.DayNumber == 6;
            var consistent = fullWeek && w.Count >= rules.MinimumWeighInsPerWeek && diary.Count >= rules.MinimumDiaryDaysPerWeek;
            weeks.Add(new WeekSummary(start, end, w.Count, w.Count > 0 ? Math.Round(w.Average(x => x.WeightKg), 2) : null,
                diary.Count, diary.Count > 0 ? (int)Math.Round(diary.Average(x => x.Calories)) : null, act,
                wb.Count > 0 ? Math.Round(wb.Average(x => (x.Energy + x.Hunger + x.Mood) / 3.0), 2) : null, consistent));
        }

        var consistentWeeks = weeks.AsEnumerable().Reverse().TakeWhile(w => w.IsConsistent).Count();
        var totalDays = Math.Max(1, periodEnd.DayNumber - periodStart.DayNumber + 1);
        var diaryCompleteness = Math.Round(weeks.Sum(w => w.DiaryDaysLogged) / (double)totalDays, 2);
        var weeksWithAverage = weeks.Count(w => w.AverageWeightKg is not null);
        double? trend = weeksWithAverage >= 2 && daily.Count >= Math.Max(2, rules.MinimumWeighInDaysForTrend) ? Math.Round(SlopePerDay(daily) * 7, 3) : null;

        if (weeks.Any(w => w.WeighIns < rules.MinimumWeighInsPerWeek)) issues.Add("few_weigh_ins");
        if (weeks.Any(w => w.DiaryDaysLogged < rules.MinimumDiaryDaysPerWeek)) issues.Add("incomplete_food_diary");
        if (request.Wellbeing.Count == 0) issues.Add("no_wellbeing_check_ins");

        explanation.Add(new("review_summary", ("weeks", weeks.Count), ("consistentWeeks", consistentWeeks),
            ("diaryPercent", (int)Math.Round(diaryCompleteness * 100))));
        if (trend is { } t)
        {
            explanation.Add(new("review_trend", ("trend", t.ToString("+0.00;-0.00;0.00", System.Globalization.CultureInfo.InvariantCulture))));
        }
        explanation.Add(new("review_trend_not_single_weigh_in"));

        WeeklyReviewResult Done(WeeklyReviewStatus status, TargetAdjustmentProposal? proposal = null) => new()
        {
            Status = status,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Weeks = weeks,
            TrendKgPerWeek = trend,
            ConsistentWeeks = consistentWeeks,
            DiaryCompleteness = diaryCompleteness,
            DataIssues = issues.Distinct().ToList(),
            Proposal = proposal,
            Explanation = explanation,
            ReviewVersion = ReviewVersion,
            RuleSetVersion = nutritionRules.Version,
        };

        // A review can only adjust a target that the engine currently approves.
        if (current.SafetyStatus != SafetyStatus.Approved || current.Target is null || current.Estimates is null)
        {
            explanation.Add(new("review_no_automated_target"));
            return Done(WeeklyReviewStatus.NotAvailable);
        }

        if (consistentWeeks < rules.MinimumConsistentWeeks || trend is null)
        {
            explanation.Add(new("review_need_more_data", ("required", rules.MinimumConsistentWeeks), ("have", consistentWeeks)));
            return Done(WeeklyReviewStatus.InsufficientData);
        }

        var profile = request.CurrentCalculation.Profile;
        var goal = profile.PrimaryGoal!.Value;
        var recentWeight = weeks.Last(w => w.AverageWeightKg is not null).AverageWeightKg!.Value;
        var wellbeingValues = weeks.Where(w => w.AverageWellbeing is not null).Select(w => w.AverageWellbeing!.Value).ToList();
        var lowWellbeing = wellbeingValues.Count > 0 && wellbeingValues.Average() <= rules.LowWellbeingThreshold;

        if (goal == PrimaryGoal.LoseWeight && profile.TargetWeightKg is { } tw && recentWeight <= tw)
        {
            explanation.Add(new("review_target_weight_reached"));
            return Done(WeeklyReviewStatus.GoalReviewSuggested);
        }

        if (goal == PrimaryGoal.GainWeight && profile.TargetWeightKg is { } tg && recentWeight >= tg)
        {
            explanation.Add(new("review_target_weight_reached"));
            return Done(WeeklyReviewStatus.GoalReviewSuggested);
        }

        var expectedPerWeek = (current.Target.DailyCalories - current.Estimates.TdeeKcal) * 7 / rules.KcalPerKgBodyWeight;
        int delta = 0;
        string reason = "";

        switch (goal)
        {
            case PrimaryGoal.LoseWeight:
                var loss = -trend.Value;
                if (loss > recentWeight * rules.MaximumLossFractionPerWeek)
                {
                    (delta, reason) = (rules.AdjustmentStepKcal, "review_losing_faster_than_intended");
                }
                else if (expectedPerWeek < 0 && loss < -expectedPerWeek * rules.PlateauShareOfExpected)
                {
                    if (lowWellbeing)
                    {
                        explanation.Add(new("review_low_wellbeing_no_reduction"));
                        return Done(WeeklyReviewStatus.NoChangeRecommended);
                    }

                    (delta, reason) = (-rules.AdjustmentStepKcal, "review_slower_than_expected");
                }
                break;

            case PrimaryGoal.BodyRecomposition:
                // Muscle gained while fat is lost keeps the scale steady, so a plateau is expected and never cut
                // further. Only losing too fast (a sign the deficit is too big for training) changes the target.
                if (-trend.Value > recentWeight * rules.MaximumLossFractionPerWeek)
                    (delta, reason) = (rules.AdjustmentStepKcal, "review_losing_faster_than_intended");
                else
                {
                    explanation.Add(new("review_recomposition_weight_steady"));
                    return Done(WeeklyReviewStatus.NoChangeRecommended);
                }
                break;

            case PrimaryGoal.GainWeight:
                if (trend.Value > recentWeight * rules.MaximumGainFractionPerWeek)
                    (delta, reason) = (-rules.AdjustmentStepKcal, "review_gaining_faster_than_intended");
                else if (expectedPerWeek > 0 && trend.Value < expectedPerWeek * rules.PlateauShareOfExpected)
                    (delta, reason) = (rules.AdjustmentStepKcal, "review_slower_than_expected");
                break;

            default:
                if (trend.Value > rules.MaintenanceToleranceKgPerWeek)
                {
                    if (lowWellbeing)
                    {
                        explanation.Add(new("review_low_wellbeing_no_reduction"));
                        return Done(WeeklyReviewStatus.NoChangeRecommended);
                    }

                    (delta, reason) = (-rules.AdjustmentStepKcal, "review_maintenance_drifting_up");
                }
                else if (trend.Value < -rules.MaintenanceToleranceKgPerWeek)
                {
                    (delta, reason) = (rules.AdjustmentStepKcal, "review_maintenance_drifting_down");
                }
                break;
        }

        if (delta == 0)
        {
            explanation.Add(new("review_on_track"));
            return Done(WeeklyReviewStatus.NoChangeRecommended);
        }

        // Every proposal is re-validated by the calculation engine (floors, caps, safety rules).
        var newAdjustment = request.CurrentCalculation.AcceptedReviewAdjustmentKcal + delta;
        var validated = calculator.Calculate(request.CurrentCalculation with { AcceptedReviewAdjustmentKcal = newAdjustment });
        if (validated.SafetyStatus != SafetyStatus.Approved || validated.Target is null ||
            validated.Target.DailyCalories == current.Target.DailyCalories ||
            Math.Abs(newAdjustment) > nutritionRules.MaximumCumulativeReviewAdjustmentKcal)
        {
            explanation.Add(new(reason));
            explanation.Add(new("review_adjustment_blocked_by_safety"));
            return Done(WeeklyReviewStatus.NoChangeRecommended);
        }

        var actualDelta = validated.Target.DailyCalories - current.Target.DailyCalories;
        explanation.Add(new(reason));
        explanation.Add(new("review_proposal", ("from", current.Target.DailyCalories), ("to", validated.Target.DailyCalories),
            ("delta", actualDelta.ToString("+0;-0", System.Globalization.CultureInfo.InvariantCulture))));
        explanation.Add(new("review_requires_confirmation"));
        return Done(WeeklyReviewStatus.AdjustmentProposed,
            new TargetAdjustmentProposal(actualDelta, newAdjustment, validated.Target, reason));
    }

    private static double Median(IEnumerable<double> values)
    {
        var s = values.OrderBy(v => v).ToArray();
        return s.Length % 2 == 1 ? s[s.Length / 2] : (s[(s.Length / 2) - 1] + s[s.Length / 2]) / 2;
    }

    /// <summary>Least-squares slope of weight against day number.</summary>
    private static double SlopePerDay(IReadOnlyList<WeightRecord> points)
    {
        var xs = points.Select(p => (double)p.Date.DayNumber).ToArray();
        var ys = points.Select(p => p.WeightKg).ToArray();
        var mx = xs.Average();
        var my = ys.Average();
        var num = xs.Zip(ys).Sum(p => (p.First - mx) * (p.Second - my));
        var den = xs.Sum(x => (x - mx) * (x - mx));
        return den == 0 ? 0 : num / den;
    }
}

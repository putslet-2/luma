namespace Luma.Nutrition.Reports;

/// <summary>One diary day's totals. Days with no logged items are simply absent.</summary>
public sealed record FoodDay(DateOnly Date, int ItemsLogged, double Calories, double ProteinGrams, double CarbohydrateGrams, double FatGrams, double FibreGrams);

/// <summary>Self-entered habits; null = not recorded.</summary>
public sealed record HabitRecord(DateOnly Date, int? WaterMl, int? SleepMinutes, int? Steps);

/// <summary>Body measurements in cm; null = not measured that day.</summary>
public sealed record MeasurementRecord(DateOnly Date, double? WaistCm, double? HipsCm, double? NeckCm, double? ChestCm, double? ThighCm, double? ArmCm)
{
    public static readonly string[] Fields = ["waist", "hips", "neck", "chest", "thigh", "arm"];

    public double? Get(string field) => field switch
    {
        "waist" => WaistCm,
        "hips" => HipsCm,
        "neck" => NeckCm,
        "chest" => ChestCm,
        "thigh" => ThighCm,
        "arm" => ArmCm,
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
}

/// <summary>The person's current target. All null when Luma doesn't set automated targets for them.</summary>
public sealed record ReportTarget(int? DailyCalories, int? MinimumCalories, int? MaximumCalories, int? ProteinGrams, int? FibreGrams)
{
    public static readonly ReportTarget None = new(null, null, null, null, null);
}

/// <summary>
/// Everything a report reads. Lists may hold data outside the period (e.g. earlier weigh-ins or measurements); the
/// calculator picks what it needs.
/// </summary>
public sealed record ReportData
{
    public IReadOnlyList<WeightRecord> Weights { get; init; } = [];
    public IReadOnlyList<FoodDay> Food { get; init; } = [];
    public IReadOnlyList<ActivityRecord> Activities { get; init; } = [];
    public IReadOnlyList<HabitRecord> Habits { get; init; } = [];
    public IReadOnlyList<MeasurementRecord> Measurements { get; init; } = [];
    public IReadOnlyList<DateOnly> LessonsFinished { get; init; } = [];
    public ReportTarget Target { get; init; } = ReportTarget.None;
}

public sealed record WeightPoint(DateOnly Date, double Kg);

public sealed record FoodSummary(
    int DaysLogged, int? AverageCalories, int? AverageProteinGrams, int? AverageCarbohydrateGrams, int? AverageFatGrams,
    int? AverageFibreGrams, int? DaysWithinRange, int? TargetCalories, int? TargetProteinGrams, int? TargetFibreGrams,
    MacroSplit? EnergySplit);

/// <summary>Share of energy from each macronutrient, in whole percent (adds up to about 100).</summary>
public sealed record MacroSplit(int ProteinPercent, int CarbohydratePercent, int FatPercent);

/// <param name="ChangeKg">Last minus first weigh-in day in the period. Null with fewer than two weigh-in days: one weigh-in
/// never shows a change.</param>
/// <param name="PreviousAverageKg">Average of the period just before, of the same length, for comparison.</param>
public sealed record WeightSummary(
    int WeighInDays, double? FirstKg, double? LastKg, double? ChangeKg, double? AverageKg, double? PreviousAverageKg,
    IReadOnlyList<WeightPoint> Points);

public sealed record ActivitySummary(int TotalMinutes, int ActiveDays);

public sealed record HabitSummary(int DaysRecorded, int? AverageWaterMl, int WaterDays, int? AverageSleepMinutes, int SleepDays, int? AverageSteps, int StepsDays);

/// <param name="Start">The measurement the change is counted from: the latest before the period, else the first in it.</param>
/// <param name="End">The latest measurement in the period.</param>
public sealed record MeasurementSummary(MeasurementRecord? Start, MeasurementRecord? End, IReadOnlyDictionary<string, double> ChangeCm);

/// <summary>A short, neutral sentence, optionally linked to an Academy lesson.</summary>
public sealed record ReportHighlight(ExplanationItem Text, string? LessonId = null);

/// <summary>One day in a weekly report (for the small daily chart).</summary>
public sealed record ReportDayRow(
    DateOnly Date, int? Calories, int? ProteinGrams, int? CarbohydrateGrams, int? FatGrams, int? FibreGrams, double? WeightKg,
    int ActivityMinutes, int? WaterMl, int? SleepMinutes, int? Steps);

public sealed record PeriodReport(
    DateOnly From, DateOnly To, int DaysElapsed, bool IsPartial, FoodSummary Food, WeightSummary Weight, ActivitySummary Activity,
    HabitSummary Habits, MeasurementSummary Measurements, int LessonsFinished, IReadOnlyList<ReportHighlight> Highlights);

public sealed record WeekRow(DateOnly From, DateOnly To, int DaysLogged, int? AverageCalories, double? AverageKg, int WeighInDays, int ActivityMinutes);

public sealed record MonthRow(
    int Year, int Month, int DaysLogged, int? AverageCalories, int? AverageProteinGrams, int? AverageCarbohydrateGrams, int? AverageFatGrams,
    int? AverageFibreGrams, double? AverageKg, int WeighInDays, int ActivityMinutes, int? AverageSteps, int? AverageSleepMinutes, double? WaistCm);

public sealed record TrendReport(
    DateOnly From, DateOnly To, IReadOnlyList<WeightPoint> DailyWeights, IReadOnlyList<WeightPoint> WeeklyAverages, double? TrendKgPerWeek,
    IReadOnlyDictionary<string, IReadOnlyList<WeightPoint>> Measurements);

/// <summary>
/// Progress reports, calculated on request from raw entries (never stored, so they can't go stale). Missing data is
/// reported as missing, never as zero, and no period is ever called a failure.
/// </summary>
public static class ProgressReportCalculator
{
    /// <summary>A trend needs this many weigh-in days spread over at least two weeks, as in the weekly review.</summary>
    public const int MinimumWeighInDaysForTrend = 4;

    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)); // Monday

    public static (DateOnly From, DateOnly To) MonthRange(int year, int month)
    {
        var from = new DateOnly(year, month, 1);
        return (from, from.AddMonths(1).AddDays(-1));
    }

    public static PeriodReport Period(ReportData data, DateOnly from, DateOnly to, DateOnly today)
    {
        var end = to < today ? to : today;
        var daysElapsed = Math.Max(0, end.DayNumber - from.DayNumber + 1);
        bool In(DateOnly d) => d >= from && d <= end;

        // Food
        var food = data.Food.Where(f => In(f.Date) && f.ItemsLogged > 0).GroupBy(f => f.Date).Select(Merge).ToList();
        var t = data.Target;
        int? Avg(Func<FoodDay, double> f) => food.Count == 0 ? null : Whole(food.Average(f));
        int? inRange = t.MinimumCalories is { } min && t.MaximumCalories is { } max ? food.Count(f => f.Calories >= min && f.Calories <= max) : null;
        var foodSummary = new FoodSummary(food.Count, Avg(f => f.Calories), Avg(f => f.ProteinGrams), Avg(f => f.CarbohydrateGrams), Avg(f => f.FatGrams),
            Avg(f => f.FibreGrams), inRange, t.DailyCalories, t.ProteinGrams, t.FibreGrams, Split(food));

        // Weight: one value per day (several weigh-ins on a day are averaged, so weighing often adds no extra weight)
        var daily = DailyWeights(data.Weights.Where(w => In(w.Date)));
        var length = to.DayNumber - from.DayNumber + 1;
        var previous = DailyWeights(data.Weights.Where(w => w.Date >= from.AddDays(-length) && w.Date < from));
        var weight = new WeightSummary(
            daily.Count, daily.FirstOrDefault()?.Kg, daily.LastOrDefault()?.Kg,
            daily.Count >= 2 ? Math.Round(daily[^1].Kg - daily[0].Kg, 1) : null,
            daily.Count > 0 ? Math.Round(daily.Average(w => w.Kg), 1) : null,
            previous.Count > 0 ? Math.Round(previous.Average(w => w.Kg), 1) : null,
            daily);

        // Activity
        var activity = data.Activities.Where(a => In(a.Date)).ToList();
        var activitySummary = new ActivitySummary(activity.Sum(a => a.Minutes), activity.Select(a => a.Date).Distinct().Count());

        // Habits
        var habits = data.Habits.Where(h => In(h.Date)).ToList();
        var water = habits.Where(h => h.WaterMl is not null).Select(h => h.WaterMl!.Value).ToList();
        var sleep = habits.Where(h => h.SleepMinutes is not null).Select(h => h.SleepMinutes!.Value).ToList();
        var steps = habits.Where(h => h.Steps is not null).Select(h => h.Steps!.Value).ToList();
        static int? Mean(List<int> v) => v.Count == 0 ? null : Whole(v.Average());
        var habitSummary = new HabitSummary(
            habits.Count(h => h.WaterMl is not null || h.SleepMinutes is not null || h.Steps is not null),
            Mean(water), water.Count, Mean(sleep), sleep.Count, Mean(steps), steps.Count);

        var measurements = MeasurementChange(data.Measurements, from, end);
        var lessons = data.LessonsFinished.Count(In);

        var report = new PeriodReport(from, to, daysElapsed, to >= today, foodSummary, weight, activitySummary, habitSummary, measurements, lessons, []);
        return report with { Highlights = Highlights(report) };
    }

    /// <summary>Day rows for a weekly report. Values a day doesn't have stay null.</summary>
    public static IReadOnlyList<ReportDayRow> Days(ReportData data, DateOnly from, DateOnly to)
    {
        var rows = new List<ReportDayRow>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var day = d;
            var food = data.Food.Where(f => f.Date == day && f.ItemsLogged > 0).ToList();
            var f = food.Count > 0 ? Merge(food) : null;
            var w = data.Weights.Where(x => x.Date == day).ToList();
            var h = data.Habits.FirstOrDefault(x => x.Date == day);
            rows.Add(new ReportDayRow(day,
                R(f?.Calories), R(f?.ProteinGrams), R(f?.CarbohydrateGrams), R(f?.FatGrams), R(f?.FibreGrams),
                w.Count > 0 ? Math.Round(w.Average(x => x.WeightKg), 1) : null,
                data.Activities.Where(a => a.Date == day).Sum(a => a.Minutes), h?.WaterMl, h?.SleepMinutes, h?.Steps));
        }

        return rows;
    }

    /// <summary>Monday-to-Sunday rows inside a period (clipped to it), for the monthly report.</summary>
    public static IReadOnlyList<WeekRow> Weeks(ReportData data, DateOnly from, DateOnly to, DateOnly today)
    {
        var rows = new List<WeekRow>();
        var end = to < today ? to : today;
        for (var start = WeekStart(from); start <= end; start = start.AddDays(7))
        {
            var a = start < from ? from : start;
            var b = start.AddDays(6) > end ? end : start.AddDays(6);
            var p = Period(data, a, b, today);
            rows.Add(new WeekRow(a, b, p.Food.DaysLogged, p.Food.AverageCalories, p.Weight.AverageKg, p.Weight.WeighInDays, p.Activity.TotalMinutes));
        }

        return rows;
    }

    /// <summary>Month-by-month averages for the last <paramref name="months"/> months, oldest first (Premium comparison).</summary>
    public static IReadOnlyList<MonthRow> CompareMonths(ReportData data, DateOnly today, int months)
    {
        var rows = new List<MonthRow>();
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-(months - 1));
        for (var m = first; m <= today; m = m.AddMonths(1))
        {
            var (from, to) = MonthRange(m.Year, m.Month);
            var p = Period(data, from, to, today);
            rows.Add(new MonthRow(m.Year, m.Month, p.Food.DaysLogged, p.Food.AverageCalories, p.Food.AverageProteinGrams,
                p.Food.AverageCarbohydrateGrams, p.Food.AverageFatGrams, p.Food.AverageFibreGrams, p.Weight.AverageKg, p.Weight.WeighInDays,
                p.Activity.TotalMinutes, p.Habits.AverageSteps, p.Habits.AverageSleepMinutes, p.Measurements.End?.WaistCm));
        }

        return rows;
    }

    /// <summary>Chart data: daily weights, weekly averages, the trend and measurement series.</summary>
    public static TrendReport Trend(ReportData data, DateOnly from, DateOnly to)
    {
        var daily = DailyWeights(data.Weights.Where(w => w.Date >= from && w.Date <= to));
        var weekly = daily.GroupBy(w => WeekStart(w.Date))
            .Select(g => new WeightPoint(g.Key, Math.Round(g.Average(x => x.Kg), 1))).OrderBy(w => w.Date).ToList();
        double? trend = daily.Count >= MinimumWeighInDaysForTrend && weekly.Count >= 2 ? Math.Round(SlopePerDay(daily) * 7, 2) : null;
        var inRange = data.Measurements.Where(m => m.Date >= from && m.Date <= to).OrderBy(m => m.Date).ToList();
        var series = new Dictionary<string, IReadOnlyList<WeightPoint>>();
        foreach (var field in MeasurementRecord.Fields)
        {
            var points = inRange.Where(m => m.Get(field) is not null).Select(m => new WeightPoint(m.Date, m.Get(field)!.Value)).ToList();
            if (points.Count > 0) series[field] = points;
        }

        return new TrendReport(from, to, daily, weekly, trend, series);
    }

    private static List<WeightPoint> DailyWeights(IEnumerable<WeightRecord> weights) =>
        weights.GroupBy(w => w.Date).Select(g => new WeightPoint(g.Key, Math.Round(g.Average(x => x.WeightKg), 1))).OrderBy(w => w.Date).ToList();

    private static FoodDay Merge(IEnumerable<FoodDay> days)
    {
        var list = days.ToList();
        return new FoodDay(list[0].Date, list.Sum(d => d.ItemsLogged), list.Sum(d => d.Calories), list.Sum(d => d.ProteinGrams),
            list.Sum(d => d.CarbohydrateGrams), list.Sum(d => d.FatGrams), list.Sum(d => d.FibreGrams));
    }

    private static int? R(double? v) => v is { } x ? Whole(x) : null;

    /// <summary>Halves round up (2012.5 → 2013), as people expect; .NET rounds halves to even by default.</summary>
    private static int Whole(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    private static MacroSplit? Split(IReadOnlyCollection<FoodDay> food)
    {
        var p = food.Sum(f => f.ProteinGrams) * 4;
        var c = food.Sum(f => f.CarbohydrateGrams) * 4;
        var fat = food.Sum(f => f.FatGrams) * 9;
        var total = p + c + fat;
        if (total <= 0) return null;
        var pp = Whole(p / total * 100);
        var fp = Whole(fat / total * 100);
        return new MacroSplit(pp, 100 - pp - fp, fp);
    }

    private static MeasurementSummary MeasurementChange(IReadOnlyList<MeasurementRecord> all, DateOnly from, DateOnly to)
    {
        var sorted = all.OrderBy(m => m.Date).ToList();
        var inPeriod = sorted.Where(m => m.Date >= from && m.Date <= to).ToList();
        var end = inPeriod.LastOrDefault();
        var start = sorted.LastOrDefault(m => m.Date < from) ?? inPeriod.FirstOrDefault();
        var change = new Dictionary<string, double>();
        foreach (var field in MeasurementRecord.Fields)
        {
            // Each part is compared with its own earlier value: the latest before the period, else the first in it.
            var latest = inPeriod.LastOrDefault(m => m.Get(field) is not null);
            if (latest is null) continue;
            var earlier = sorted.LastOrDefault(m => m.Date < from && m.Get(field) is not null)
                          ?? inPeriod.FirstOrDefault(m => m.Date < latest.Date && m.Get(field) is not null);
            if (earlier is not null) change[field] = Math.Round(latest.Get(field)!.Value - earlier.Get(field)!.Value, 1);
        }

        return new MeasurementSummary(start == end ? null : start, end, change);
    }

    private static IReadOnlyList<ReportHighlight> Highlights(PeriodReport r)
    {
        var h = new List<ReportHighlight>();
        var f = r.Food;
        if (r.DaysElapsed == 0) return h;

        if (f.DaysLogged == 0)
        {
            h.Add(new(new("report_no_food_logged"), "tracking-gaps"));
        }
        else
        {
            h.Add(new(new("report_days_logged", ("logged", f.DaysLogged), ("days", r.DaysElapsed))));
            if (f.DaysWithinRange is { } inRange && inRange > 0) h.Add(new(new("report_days_in_range", ("count", inRange))));
            if (f.AverageProteinGrams is { } protein && f.TargetProteinGrams is { } pt && pt > 0)
            {
                if (protein >= pt * 0.9) h.Add(new(new("report_protein_near_target")));
                else if (f.DaysLogged >= 3 && protein < pt * 0.7) h.Add(new(new("report_protein_tip"), "nutrients-protein"));
            }

            if (f.AverageFibreGrams is { } fibre && f.TargetFibreGrams is { } ft && ft > 0 && f.DaysLogged >= 3 && fibre < ft * 0.7)
                h.Add(new(new("report_fibre_tip"), "nutrients-fibre"));
        }

        switch (r.Weight.WeighInDays)
        {
            case 0:
                h.Add(new(new("report_no_weigh_ins"), "tracking-weighing"));
                break;
            case 1:
                h.Add(new(new("report_one_weigh_in"), "progress-fluctuation"));
                break;
            default:
                h.Add(new(new("report_weight_is_a_trend"), "progress-fluctuation"));
                break;
        }

        if (r.Activity.TotalMinutes > 0)
            h.Add(new(new("report_activity", ("minutes", r.Activity.TotalMinutes), ("days", r.Activity.ActiveDays))));
        else
            h.Add(new(new("report_activity_none"), "habits-movement"));

        if (r.Habits.AverageSleepMinutes is { } s && r.Habits.SleepDays >= 3 && s < 7 * 60)
            h.Add(new(new("report_sleep_tip"), "habits-sleep"));

        if (r.Measurements.ChangeCm.TryGetValue("waist", out var waist) && waist < 0)
            h.Add(new(new("report_waist_down"), "progress-beyond-scale"));

        if (r.LessonsFinished > 0) h.Add(new(new("report_lessons", ("count", r.LessonsFinished))));
        return h;
    }

    /// <summary>Least-squares slope of weight against day number.</summary>
    private static double SlopePerDay(IReadOnlyList<WeightPoint> points)
    {
        var xs = points.Select(p => (double)p.Date.DayNumber).ToArray();
        var ys = points.Select(p => p.Kg).ToArray();
        var mx = xs.Average();
        var my = ys.Average();
        var num = xs.Zip(ys).Sum(p => (p.First - mx) * (p.Second - my));
        var den = xs.Sum(x => (x - mx) * (x - mx));
        return den == 0 ? 0 : num / den;
    }
}

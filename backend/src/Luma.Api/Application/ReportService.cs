using System.Globalization;
using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Luma.Nutrition.Membership;
using Luma.Nutrition.Reports;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

// ---------------------------------------------------------------- Habits and body measurements

/// <summary>Null = not recorded. Sending all three as null removes the day.</summary>
public sealed record HabitRequest(int? WaterMl, int? SleepMinutes, int? Steps);

public sealed record HabitDay(DateOnly Date, int? WaterMl, int? SleepMinutes, int? Steps);

/// <summary>Values in cm, or in inches when <see cref="Unit"/> is Imperial. Null = not measured.</summary>
public sealed record MeasurementRequest(
    MeasurementSystem Unit, double? Waist, double? Hips, double? Neck, double? Chest, double? Thigh, double? Arm);

public sealed record MeasurementDay(DateOnly Date, double? WaistCm, double? HipsCm, double? NeckCm, double? ChestCm, double? ThighCm, double? ArmCm);

public sealed class HabitsAndMeasurementsService(LumaDbContext db, TimeProvider clock, IAuditLog audit)
{
    public const int MaxWaterMl = 10_000, MaxSleepMinutes = 24 * 60, MaxSteps = 100_000;

    /// <summary>Plausible ranges in cm per body part, to catch typos (e.g. 800 instead of 80).</summary>
    public static readonly IReadOnlyDictionary<string, (double Min, double Max)> MeasurementRanges = new Dictionary<string, (double, double)>
    {
        ["waist"] = (30, 300), ["hips"] = (30, 300), ["neck"] = (15, 100), ["chest"] = (30, 300), ["thigh"] = (15, 150), ["arm"] = (10, 100),
    };

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>A day ahead is allowed: the server's UTC date can be behind the person's local date.</summary>
    private void CheckDate(DateOnly date)
    {
        if (date > Today.AddDays(1)) throw new ApiException(400, "date_in_future");
    }

    public async Task<IReadOnlyList<HabitDay>> HabitsAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.HabitEntries.AsNoTracking().Where(h => h.UserId == userId && h.Date >= from && h.Date <= to).OrderBy(h => h.Date)
            .Select(h => new HabitDay(h.Date, h.WaterMl, h.SleepMinutes, h.Steps)).ToListAsync(ct);

    public async Task<HabitDay> HabitAsync(Guid userId, DateOnly date, CancellationToken ct) =>
        await db.HabitEntries.AsNoTracking().Where(h => h.UserId == userId && h.Date == date)
            .Select(h => new HabitDay(h.Date, h.WaterMl, h.SleepMinutes, h.Steps)).SingleOrDefaultAsync(ct)
        ?? new HabitDay(date, null, null, null);

    public async Task<HabitDay> SetHabitsAsync(Guid userId, DateOnly date, HabitRequest r, CancellationToken ct)
    {
        CheckDate(date);
        var errors = new List<string>();
        if (r.WaterMl is < 0 or > MaxWaterMl) errors.Add("waterMl");
        if (r.SleepMinutes is < 0 or > MaxSleepMinutes) errors.Add("sleepMinutes");
        if (r.Steps is < 0 or > MaxSteps) errors.Add("steps");
        if (errors.Count > 0) throw new ApiException(400, "habit_out_of_range", extensions: new Dictionary<string, object?> { ["fields"] = errors });

        var row = await db.HabitEntries.SingleOrDefaultAsync(h => h.UserId == userId && h.Date == date, ct);
        if (r.WaterMl is null && r.SleepMinutes is null && r.Steps is null)
        {
            if (row is not null) db.HabitEntries.Remove(row);
        }
        else
        {
            if (row is null)
            {
                row = new HabitEntry { UserId = userId, Date = date };
                db.HabitEntries.Add(row);
            }

            (row.WaterMl, row.SleepMinutes, row.Steps) = (r.WaterMl, r.SleepMinutes, r.Steps);
        }

        await SaveUpsertAsync(ct);
        return new HabitDay(date, r.WaterMl, r.SleepMinutes, r.Steps);
    }

    public async Task<IReadOnlyList<MeasurementDay>> MeasurementsAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.BodyMeasurements.AsNoTracking().Where(m => m.UserId == userId && m.Date >= from && m.Date <= to).OrderBy(m => m.Date)
            .Select(m => new MeasurementDay(m.Date, m.WaistCm, m.HipsCm, m.NeckCm, m.ChestCm, m.ThighCm, m.ArmCm)).ToListAsync(ct);

    public async Task<MeasurementDay> SetMeasurementsAsync(Guid userId, DateOnly date, MeasurementRequest r, CancellationToken ct)
    {
        CheckDate(date);
        double? Cm(double? v) => v is { } x ? Math.Round(r.Unit == MeasurementSystem.Imperial ? x * 2.54 : x, 1) : null;
        var values = new Dictionary<string, double?>
        {
            ["waist"] = Cm(r.Waist), ["hips"] = Cm(r.Hips), ["neck"] = Cm(r.Neck), ["chest"] = Cm(r.Chest), ["thigh"] = Cm(r.Thigh), ["arm"] = Cm(r.Arm),
        };
        if (values.Values.All(v => v is null)) throw new ApiException(400, "measurement_empty");
        var bad = values.Where(kv => kv.Value is { } v && (v < MeasurementRanges[kv.Key].Min || v > MeasurementRanges[kv.Key].Max)).Select(kv => kv.Key).ToList();
        if (bad.Count > 0) throw new ApiException(400, "measurement_out_of_range", extensions: new Dictionary<string, object?> { ["fields"] = bad });

        var row = await db.BodyMeasurements.SingleOrDefaultAsync(m => m.UserId == userId && m.Date == date, ct);
        if (row is null)
        {
            row = new BodyMeasurement { UserId = userId, Date = date };
            db.BodyMeasurements.Add(row);
            audit.Record(userId, "measurement.added", nameof(BodyMeasurement), row.Id);
        }

        (row.WaistCm, row.HipsCm, row.NeckCm, row.ChestCm, row.ThighCm, row.ArmCm) =
            (values["waist"], values["hips"], values["neck"], values["chest"], values["thigh"], values["arm"]);
        await SaveUpsertAsync(ct);
        return new MeasurementDay(date, row.WaistCm, row.HipsCm, row.NeckCm, row.ChestCm, row.ThighCm, row.ArmCm);
    }

    public async Task DeleteMeasurementsAsync(Guid userId, DateOnly date, CancellationToken ct)
    {
        var n = await db.BodyMeasurements.Where(m => m.UserId == userId && m.Date == date).ExecuteDeleteAsync(ct);
        if (n == 0) throw new ApiException(404, "not_found");
    }

    /// <summary>Two saves for the same new day at once: the unique index rejects the second, which is reported as a conflict to retry.</summary>
    private async Task SaveUpsertAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new ApiException(409, "concurrent_update");
        }
    }
}

// ---------------------------------------------------------------- Reports

public sealed record HighlightView(string Code, string Text, string? LessonId);

public sealed record PeriodReportView(
    DateOnly From, DateOnly To, int DaysElapsed, bool IsPartial, FoodSummary Food, WeightSummary Weight, ActivitySummary Activity,
    HabitSummary Habits, MeasurementSummary Measurements, int LessonsFinished, IReadOnlyList<HighlightView> Highlights);

/// <param name="MacroDetailLocked">True on Free: carbohydrate, fat and the energy split are Premium ("advanced reports"). Calories, protein and fibre are Free.</param>
public sealed record WeeklyReportResponse(PeriodReportView Report, IReadOnlyList<ReportDayRow> Days, bool MacroDetailLocked, DateOnly? PreviousWeekStart, DateOnly? NextWeekStart);

public sealed record MonthComparison(int? AverageCaloriesChange, double? AverageKgChange, int DaysLoggedChange, int ActivityMinutesChange);

public sealed record MonthlyReportResponse(
    string Month, PeriodReportView Report, IReadOnlyList<WeekRow> Weeks, PeriodReportView? Previous, MonthComparison? Comparison,
    bool MacroDetailLocked, bool PdfAvailable);

public sealed record MonthComparisonResponse(int Months, IReadOnlyList<MonthRow> Rows);

/// <summary>
/// Weekly and monthly reports, chart data and month comparisons, calculated from raw entries on request.
/// Free: any past or current week, the current and previous month, charts up to 90 days. Premium ("advanced reports"):
/// older months, 3/6/12-month comparisons, macro detail, longer charts and the PDF.
/// </summary>
public sealed class ReportService(LumaDbContext db, MembershipService membership, TimeProvider clock)
{
    public static readonly int[] FreeTrendDays = [30, 90];
    public static readonly int[] PremiumTrendDays = [180, 365];
    public static readonly int[] ComparisonMonths = [3, 6, 12];

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public async Task<bool> IsPremiumAsync(Guid userId, CancellationToken ct) =>
        AiUsagePolicy.HasPremiumFeatures(await membership.PlanAsync(userId, ct));

    private static ApiException PremiumRequired() => new(403, "premium_required", "Advanced reports are part of Luma Premium.");

    public async Task<WeeklyReportResponse> WeeklyAsync(Guid userId, DateOnly? weekStart, string language, CancellationToken ct)
    {
        var from = ProgressReportCalculator.WeekStart(weekStart ?? Today);
        if (from > Today) throw new ApiException(400, "period_in_future");
        var to = from.AddDays(6);
        var premium = await IsPremiumAsync(userId, ct);
        var data = await LoadAsync(userId, from.AddDays(-7), to, ct);
        var report = ProgressReportCalculator.Period(data, from, to, Today);
        var days = ProgressReportCalculator.Days(data, from, to);
        if (!premium) days = days.Select(d => d with { CarbohydrateGrams = null, FatGrams = null }).ToList();
        var first = await FirstDataDateAsync(userId, ct);
        return new WeeklyReportResponse(View(report, language, premium), days, !premium,
            first is { } f && from.AddDays(-7) >= ProgressReportCalculator.WeekStart(f) ? from.AddDays(-7) : null,
            to < Today ? from.AddDays(7) : null);
    }

    public async Task<MonthlyReportResponse> MonthlyAsync(Guid userId, string? month, string language, CancellationToken ct)
    {
        var (year, m) = month is null or "" ? (Today.Year, Today.Month) : ParseMonth(month);
        var (from, to) = ProgressReportCalculator.MonthRange(year, m);
        if (from > Today) throw new ApiException(400, "period_in_future");
        var premium = await IsPremiumAsync(userId, ct);
        var current = new DateOnly(Today.Year, Today.Month, 1);
        if (!premium && from < current.AddMonths(-1)) throw PremiumRequired();

        var (prevFrom, prevTo) = ProgressReportCalculator.MonthRange(from.AddMonths(-1).Year, from.AddMonths(-1).Month);
        var data = await LoadAsync(userId, prevFrom.AddDays(-(prevTo.DayNumber - prevFrom.DayNumber + 1)), to, ct);
        var report = ProgressReportCalculator.Period(data, from, to, Today);
        var previous = ProgressReportCalculator.Period(data, prevFrom, prevTo, Today);
        var hasPrevious = previous.Food.DaysLogged > 0 || previous.Weight.WeighInDays > 0 || previous.Activity.TotalMinutes > 0;
        var comparison = hasPrevious
            ? new MonthComparison(
                report.Food.AverageCalories - previous.Food.AverageCalories,
                report.Weight.AverageKg - previous.Weight.AverageKg is { } d ? Math.Round(d, 1) : null,
                report.Food.DaysLogged - previous.Food.DaysLogged,
                report.Activity.TotalMinutes - previous.Activity.TotalMinutes)
            : null;
        return new MonthlyReportResponse($"{year:0000}-{m:00}", View(report, language, premium), ProgressReportCalculator.Weeks(data, from, to, Today),
            hasPrevious ? View(previous, language, premium) : null, comparison, !premium, premium);
    }

    public async Task<TrendReport> TrendAsync(Guid userId, int days, CancellationToken ct)
    {
        if (!FreeTrendDays.Contains(days) && !PremiumTrendDays.Contains(days)) throw new ApiException(400, "days_not_supported");
        if (PremiumTrendDays.Contains(days) && !await IsPremiumAsync(userId, ct)) throw PremiumRequired();
        var from = Today.AddDays(-(days - 1));
        var data = await LoadAsync(userId, from, Today, ct, food: false);
        return ProgressReportCalculator.Trend(data, from, Today);
    }

    public async Task<MonthComparisonResponse> CompareAsync(Guid userId, int months, CancellationToken ct)
    {
        if (!ComparisonMonths.Contains(months)) throw new ApiException(400, "months_not_supported");
        if (!await IsPremiumAsync(userId, ct)) throw PremiumRequired();
        var first = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-(months - 1));
        var data = await LoadAsync(userId, first.AddDays(-1), Today, ct, measurementsFromStart: true);
        return new MonthComparisonResponse(months, ProgressReportCalculator.CompareMonths(data, Today, months));
    }

    /// <summary>Premium: the monthly report as a PDF, in the reader's language and units.</summary>
    public async Task<byte[]> MonthlyPdfAsync(Guid userId, string? month, string language, CancellationToken ct)
    {
        if (!await IsPremiumAsync(userId, ct)) throw PremiumRequired();
        var report = await MonthlyAsync(userId, month, language, ct);
        var units = await db.Accounts.Where(a => a.Id == userId).Select(a => a.MeasurementSystem).SingleAsync(ct);
        return ReportPdf.Monthly(report, language, units, Today);
    }

    /// <summary>Loads only what a report reads: entries in the date range (plus earlier measurements for "change since").</summary>
    private async Task<ReportData> LoadAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct, bool food = true, bool measurementsFromStart = false)
    {
        var weights = await db.WeightEntries.AsNoTracking().Where(w => w.UserId == userId && w.Date >= from && w.Date <= to)
            .Select(w => new WeightRecord(w.Date, w.WeightKg)).ToListAsync(ct);
        var foodDays = food
            ? (await db.Meals.AsNoTracking().Where(m => m.UserId == userId && m.Date >= from && m.Date <= to)
                    .SelectMany(m => m.Items.Select(i => new { m.Date, i.Calories, i.ProteinGrams, i.CarbohydrateGrams, i.FatGrams, i.FibreGrams }))
                    .ToListAsync(ct))
                .GroupBy(i => i.Date)
                .Select(g => new FoodDay(g.Key, g.Count(), g.Sum(i => i.Calories), g.Sum(i => i.ProteinGrams), g.Sum(i => i.CarbohydrateGrams),
                    g.Sum(i => i.FatGrams), g.Sum(i => i.FibreGrams)))
                .ToList()
            : [];
        var activity = await db.ActivityEntries.AsNoTracking().Where(a => a.UserId == userId && a.Date >= from && a.Date <= to)
            .Select(a => new ActivityRecord(a.Date, a.Minutes)).ToListAsync(ct);
        var habits = await db.HabitEntries.AsNoTracking().Where(h => h.UserId == userId && h.Date >= from && h.Date <= to)
            .Select(h => new HabitRecord(h.Date, h.WaterMl, h.SleepMinutes, h.Steps)).ToListAsync(ct);

        // Measurements: the range, plus the latest earlier one so a change can be shown even if the person measures rarely.
        var measurementQuery = db.BodyMeasurements.AsNoTracking().Where(m => m.UserId == userId);
        var measurements = await measurementQuery.Where(m => m.Date >= from && m.Date <= to)
            .Select(m => new MeasurementRecord(m.Date, m.WaistCm, m.HipsCm, m.NeckCm, m.ChestCm, m.ThighCm, m.ArmCm)).ToListAsync(ct);
        if (!measurementsFromStart)
        {
            var earlier = await measurementQuery.Where(m => m.Date < from).OrderByDescending(m => m.Date)
                .Select(m => new MeasurementRecord(m.Date, m.WaistCm, m.HipsCm, m.NeckCm, m.ChestCm, m.ThighCm, m.ArmCm)).Take(6).ToListAsync(ct);
            measurements.AddRange(earlier);
        }

        var fromTime = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var toTime = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var lessons = (await db.LessonProgress.AsNoTracking().Where(l => l.UserId == userId && l.CompletedAt >= fromTime && l.CompletedAt < toTime)
            .Select(l => l.CompletedAt).ToListAsync(ct)).Select(c => DateOnly.FromDateTime(c.UtcDateTime)).ToList();

        var t = await db.Targets.AsNoTracking().Where(x => x.UserId == userId && x.IsCurrent)
            .Select(x => new { x.SafetyStatus, x.DailyCalories, x.MinimumCaloriesInRange, x.MaximumCaloriesInRange, x.ProteinGrams, x.FibreGrams })
            .SingleOrDefaultAsync(ct);
        // No automated target (e.g. a referral): reports never compare with calorie numbers.
        var target = t is { SafetyStatus: SafetyStatus.Approved, DailyCalories: not null }
            ? new ReportTarget(t.DailyCalories, t.MinimumCaloriesInRange, t.MaximumCaloriesInRange, t.ProteinGrams, t.FibreGrams)
            : ReportTarget.None;

        return new ReportData { Weights = weights, Food = foodDays, Activities = activity, Habits = habits, Measurements = measurements, LessonsFinished = lessons, Target = target };
    }

    private async Task<DateOnly?> FirstDataDateAsync(Guid userId, CancellationToken ct)
    {
        var dates = new List<DateOnly?>
        {
            await db.Meals.Where(m => m.UserId == userId).MinAsync(m => (DateOnly?)m.Date, ct),
            await db.WeightEntries.Where(w => w.UserId == userId).MinAsync(w => (DateOnly?)w.Date, ct),
            await db.ActivityEntries.Where(a => a.UserId == userId).MinAsync(a => (DateOnly?)a.Date, ct),
            await db.HabitEntries.Where(h => h.UserId == userId).MinAsync(h => (DateOnly?)h.Date, ct),
        };
        return dates.Where(d => d is not null).Min();
    }

    private static (int Year, int Month) ParseMonth(string month)
    {
        if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            throw new ApiException(400, "month_invalid");
        return (d.Year, d.Month);
    }

    public static PeriodReportView View(PeriodReport r, string language, bool premium) => new(
        r.From, r.To, r.DaysElapsed, r.IsPartial,
        premium ? r.Food : r.Food with { AverageCarbohydrateGrams = null, AverageFatGrams = null, EnergySplit = null },
        r.Weight, r.Activity, r.Habits, r.Measurements, r.LessonsFinished,
        r.Highlights.Select(h => new HighlightView(h.Text.Code, ExplanationText.Render(h.Text, language), h.LessonId)).ToList());
}

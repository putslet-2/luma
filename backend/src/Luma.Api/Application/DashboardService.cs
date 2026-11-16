using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record NutrientProgress(string Nutrient, double Consumed, int? Target, double? Remaining, int? Percent);

public sealed record WeeklyProgressResponse(
    IReadOnlyList<WeekSummary> Weeks, double? TrendKgPerWeek, int ConsistentWeeks, double DiaryCompleteness,
    WeeklyReviewStatus Status, IReadOnlyList<string> Explanation);

/// <summary>Weight at a glance, from the person's own entries. Null fields mean "not recorded".</summary>
/// <param name="StartKg">First recorded weight (weight entries, else the weight given in the profile).</param>
/// <param name="TrendKgPerWeek">From weekly averages over several weeks; null until there is enough data (never one weigh-in).</param>
/// <param name="HealthyRange">The healthy weight range for the person's age and height (guidance only); null without a
/// date of birth and height, or when adult ranges don't apply.</param>
public sealed record WeightOverview(
    double? StartKg, DateOnly? StartDate, double? LatestKg, DateOnly? LatestDate, double? TargetKg, double? TrendKgPerWeek, bool WeighedToday,
    HealthyWeightRange? HealthyRange = null);

/// <summary>What the Home screen needs about the person and today's habits.</summary>
/// <param name="LastMealDate">The latest day before today with food logged; null when there is none. Home uses it for a
/// gentle "welcome back", never to count missed days.</param>
public sealed record HomeContext(
    string? FirstName, ExperienceLevel ExperienceLevel, MeasurementSystem MeasurementSystem, PrimaryGoal? Goal,
    WeightOverview Weight, int MealsLoggedToday, int ActivityMinutesToday, bool ActivityLoggedToday, HabitDay? HabitsToday = null,
    DateOnly? LastMealDate = null);

public sealed record DashboardResponse(
    DateOnly Date,
    TargetResponse? Target,
    NutritionTotals Consumed,
    /// <summary>Main target minus consumed. Negative means above the main target; the UI shows it neutrally.</summary>
    double? RemainingCalories,
    bool WithinFlexibleRange,
    IReadOnlyList<NutrientProgress> Progress,
    DailyMealsResponse Meals,
    WeeklyProgressResponse? WeeklyProgress,
    HomeContext? Home = null);

public sealed class DashboardService(NutritionTargetService targets, MealService meals, WeeklyReviewService reviews, LumaDbContext db, NutritionRuleSet rules)
{
    public async Task<DashboardResponse> GetAsync(Guid userId, DateOnly date, string language, CancellationToken ct)
    {
        var target = await targets.GetCurrentAsync(userId, language, ct);
        var day = await meals.DailyAsync(userId, date, ct);
        var c = day.Totals;

        NutrientProgress P(string name, double consumed, int? goal) => new(name, consumed, goal,
            goal is { } g ? Math.Round(g - consumed, 1) : null,
            goal is > 0 ? (int)Math.Round(consumed / goal.Value * 100) : null);

        var progress = new List<NutrientProgress>
        {
            P("calories", c.Calories, target?.DailyCalories),
            P("protein", c.ProteinGrams, target?.ProteinGrams),
            P("carbohydrate", c.CarbohydrateGrams, target?.CarbohydrateGrams),
            P("fat", c.FatGrams, target?.FatGrams),
            P("fibre", c.FibreGrams, target?.FibreGrams),
        };

        WeeklyProgressResponse? weekly = null;
        if (target is not null)
        {
            var r = await reviews.ComputeAsync(userId, ct);
            weekly = new WeeklyProgressResponse(r.Weeks, r.TrendKgPerWeek, r.ConsistentWeeks, r.DiaryCompleteness, r.Status,
                ExplanationText.RenderAll(r.Explanation.Where(e => e.Code is "review_summary" or "review_trend" or "review_trend_not_single_weigh_in"), language));
        }

        var within = target is { MinimumCaloriesInRange: { } min, MaximumCaloriesInRange: { } max } && c.Calories >= min && c.Calories <= max;
        return new DashboardResponse(date, target, c, target?.DailyCalories is { } kcal ? Math.Round(kcal - c.Calories, 1) : null,
            within, progress, day, weekly, await HomeAsync(userId, date, day, weekly?.TrendKgPerWeek, ct));
    }

    private async Task<HomeContext?> HomeAsync(Guid userId, DateOnly date, DailyMealsResponse day, double? trend, CancellationToken ct)
    {
        var profile = await db.Profiles.AsNoTracking().Where(p => p.UserId == userId)
            .Select(p => new { p.FirstName, p.ExperienceLevel, p.PrimaryGoal, p.CurrentWeightKg, p.TargetWeightKg, p.CreatedAt, p.HeightCm, p.DateOfBirth }).SingleOrDefaultAsync(ct);
        if (profile is null) return null;
        var system = await db.Accounts.Where(a => a.Id == userId).Select(a => a.MeasurementSystem).SingleAsync(ct);

        // Only the first and the latest entries are read, not the whole history.
        var weights = db.WeightEntries.AsNoTracking().Where(w => w.UserId == userId && w.Date <= date);
        var first = await weights.OrderBy(w => w.Date).ThenBy(w => w.CreatedAt).Select(w => new { w.Date, w.WeightKg }).FirstOrDefaultAsync(ct);
        var latest = await weights.OrderByDescending(w => w.Date).ThenByDescending(w => w.CreatedAt).Select(w => new { w.Date, w.WeightKg }).FirstOrDefaultAsync(ct);
        var weight = new WeightOverview(
            first?.WeightKg ?? profile.CurrentWeightKg, first?.Date ?? (profile.CurrentWeightKg is null ? null : DateOnly.FromDateTime(profile.CreatedAt.UtcDateTime)),
            latest?.WeightKg, latest?.Date, profile.TargetWeightKg, trend, latest?.Date == date,
            profile is { HeightCm: { } h, DateOfBirth: { } dob } ? HealthyWeightRanges.For(h, dob, date, rules) : null);

        // Grouped so "nothing recorded" (no row) is told apart from a recorded total; SUM over no rows returns 0.
        var activity = await db.ActivityEntries.Where(a => a.UserId == userId && a.Date == date).GroupBy(_ => 1)
            .Select(g => new { Minutes = g.Sum(a => a.Minutes) }).SingleOrDefaultAsync(ct);
        var habits = await db.HabitEntries.AsNoTracking().Where(h => h.UserId == userId && h.Date == date)
            .Select(h => new HabitDay(h.Date, h.WaterMl, h.SleepMinutes, h.Steps)).SingleOrDefaultAsync(ct);
        var lastMeal = await db.Meals.AsNoTracking().Where(m => m.UserId == userId && m.Date < date && m.Items.Any())
            .OrderByDescending(m => m.Date).Select(m => (DateOnly?)m.Date).FirstOrDefaultAsync(ct);
        return new HomeContext(profile.FirstName, profile.ExperienceLevel, system, profile.PrimaryGoal, weight,
            day.Meals.Count(m => m.Items.Count > 0), activity?.Minutes ?? 0, activity is not null, habits, lastMeal);
    }
}

using Luma.Nutrition;

namespace Luma.Api.Application;

public sealed record NutrientProgress(string Nutrient, double Consumed, int? Target, double? Remaining, int? Percent);

public sealed record WeeklyProgressResponse(
    IReadOnlyList<WeekSummary> Weeks, double? TrendKgPerWeek, int ConsistentWeeks, double DiaryCompleteness,
    WeeklyReviewStatus Status, IReadOnlyList<string> Explanation);

public sealed record DashboardResponse(
    DateOnly Date,
    TargetResponse? Target,
    NutritionTotals Consumed,
    /// <summary>Main target minus consumed. Negative means above the main target; the UI shows it neutrally.</summary>
    double? RemainingCalories,
    bool WithinFlexibleRange,
    IReadOnlyList<NutrientProgress> Progress,
    DailyMealsResponse Meals,
    WeeklyProgressResponse? WeeklyProgress);

public sealed class DashboardService(NutritionTargetService targets, MealService meals, WeeklyReviewService reviews)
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
            within, progress, day, weekly);
    }
}

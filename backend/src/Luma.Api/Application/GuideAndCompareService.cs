using Luma.Nutrition;
using Luma.Nutrition.FoodLogging;

namespace Luma.Api.Application;

public sealed record HandGuideView(string Id, string Name, string FoodGroup, string Roughly, string Examples);

public sealed record PortionMeasureView(Measure Measure, string Name, double Amount, bool IsDefault);

public sealed record PortionItemView(string Id, string Food, BaseUnit Unit, IReadOnlyList<PortionMeasureView> Measures);

public sealed record PortionGroupView(string Id, string Title, IReadOnlyList<PortionItemView> Items);

/// <param name="Reviewed">False until a registered dietitian has reviewed the guide; the app says so.</param>
public sealed record PortionGuideView(
    IReadOnlyList<HandGuideView> Hands, IReadOnlyList<PortionGroupView> Groups, string Note, string LessonId, bool Reviewed);

public sealed record CompareSide(FoodResponse Food, CompareValues Values);

public sealed record FoodCompareResponse(double Amount, bool SameUnit, CompareSide A, CompareSide B, IReadOnlyList<CompareSentence> Sentences);

/// <summary>The portion guide (static content, free for everyone) and the side-by-side food comparison (free).</summary>
public sealed class GuideAndCompareService(FoodService foods)
{
    public static PortionGuideView PortionGuideFor(string language) => new(
        PortionGuide.Hands.Select(h => new HandGuideView(h.Id, h.Name.In(language), h.FoodGroup.In(language), h.Roughly.In(language), h.Examples.In(language))).ToList(),
        PortionGuide.FoodGroups.Select(g => new PortionGroupView(g.Id, g.Title.In(language), g.Items.Select(i => new PortionItemView(
            i.Id, i.Food.In(language), i.Unit,
            i.Measures.Select(m => new PortionMeasureView(m.Measure, HouseholdMeasures.Name(m.Measure, language), m.Amount, m.IsDefault)).ToList())).ToList())).ToList(),
        PortionGuide.Note.In(language), PortionGuide.LessonId, PortionGuide.Reviewed);

    public async Task<FoodCompareResponse> CompareAsync(Guid userId, Guid a, Guid b, double amount, string language, CancellationToken ct)
    {
        if (a == b) throw new ApiException(400, "compare_same_food");
        if (double.IsNaN(amount) || amount < FoodComparison.MinAmount || amount > FoodComparison.MaxAmount)
            throw new ApiException(400, "compare_amount_invalid", $"The amount must be between {FoodComparison.MinAmount} and {FoodComparison.MaxAmount}.");

        var foodA = FoodService.ToResponse(await foods.GetFoodAsync(userId, a, ct), language);
        var foodB = FoodService.ToResponse(await foods.GetFoodAsync(userId, b, ct), language);
        var result = FoodComparison.Compare(Input(foodA), Input(foodB), amount, language);
        return new FoodCompareResponse(result.Amount, result.SameUnit, new CompareSide(foodA, result.A), new CompareSide(foodB, result.B), result.Sentences);
    }

    private static CompareInput Input(FoodResponse f) => new(
        f.Name, f.BaseUnit, f.SourceCode == Luma.Infrastructure.Data.FoodSources.UserCode,
        f.Per100g.EnergyKcal, f.Per100g.Protein, f.Per100g.Carbohydrate, f.Per100g.Fat, f.Per100g.Fibre);
}

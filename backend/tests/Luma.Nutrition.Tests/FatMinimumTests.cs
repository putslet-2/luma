using Luma.Nutrition;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

/// <summary>Rule set 2026.11.3: fat is never below 0.5 g per kg of reference weight (about 0.25 g/lb).</summary>
public class FatMinimumTests
{
    [Fact]
    public void UsualTargets_AreAlreadyAboveTheMinimum_SoNothingChanges()
    {
        // 80 kg: minimum 40 g. At 2260 kcal with 176 g protein, fat is lowered from 30 % to 59 g so carbohydrate
        // reaches the 45 % reference — still well above the per-kg minimum.
        var r = Calc(Adult());
        Assert.Equal(59, r.Target!.FatGrams);
        Assert.DoesNotContain("fat_minimum_applied", r.Macros!.Flags);
        Assert.DoesNotContain(r.Explanation, e => e.Code == "fat_minimum_per_kg");
    }

    [Fact]
    public void WhenTheShareOfEnergyIsTooLittle_FatIsRaisedToTheMinimum_AndEnergyStillAddsUp()
    {
        var rules = new NutritionRuleSet { FatMinimumGramsPerKg = 1.0 }; // 80 g for 80 kg, above 78 g
        var r = Calc(Adult(), rules: rules);
        var t = r.Target!;
        Assert.Equal(80, t.FatGrams);
        Assert.Contains("fat_minimum_applied", r.Macros!.Flags);
        Assert.Contains(r.Explanation, e => e.Code == "fat_minimum_per_kg" && e.Parameters["fat"] == "80");
        Assert.InRange(MacroCalculator.MacroEnergyKcal(t.ProteinGrams, t.CarbohydrateGrams, t.FatGrams), t.DailyCalories - 9, t.DailyCalories + 9);
    }

    [Fact]
    public void TheMinimum_UsesTheReferenceWeight_NotCurrentWeight_WithObesity()
    {
        var rules = new NutritionRuleSet { FatMinimumGramsPerKg = 1.0 };
        var r = Calc(Adult(heightCm: 175, weightKg: 140), rules: rules);
        Assert.True(r.Target!.FatGrams < 140);
    }

    [Fact]
    public void ValidatedAlternatives_NeverLowerFatBelowTheMinimum()
    {
        // Carbohydrate reference set high so the engine tries to lower fat; it must stop at 0.5 g/kg (40 g).
        var rules = new NutritionRuleSet { CarbohydrateReferenceMinimumFraction = 0.62, CarbohydrateReferenceMaximumFraction = 0.70, FatMinimumGramsPerKg = 0.8 };
        var r = Calc(Adult(), rules: rules);
        Assert.True(r.Target is null || r.Target.FatGrams >= 64); // 0.8 g/kg x 80 kg
    }

    [Fact]
    public void TheExplanation_IsInBothLanguages()
    {
        var e = new ExplanationItem("fat_minimum_per_kg", ("fat", 40), ("perKg", "0.5"));
        Assert.Contains("40 g", ExplanationText.Render(e, "en"));
        Assert.Contains("40 g", ExplanationText.Render(e, "pt-BR"));
    }
}

using Luma.Nutrition;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

/// <summary>Rule set 2026.11.4: protein starts at 2.2 g/kg of reference weight for every goal and style, and with obesity it is still per kg of the adjusted weight, never the current weight.</summary>
public class DefaultProteinTests
{
    [Theory]
    [InlineData(PrimaryGoal.LoseWeight)]
    [InlineData(PrimaryGoal.MaintainWeight)]
    [InlineData(PrimaryGoal.GainWeight)]
    [InlineData(PrimaryGoal.ImproveEatingHabits)]
    [InlineData(PrimaryGoal.BodyRecomposition)]
    public void EveryGoal_Gets22GramsPerKg(PrimaryGoal goal)
    {
        var r = Calc(Adult(goal: goal)); // 80 kg, BMI 24.7
        Assert.Equal(176, r.Target!.ProteinGrams);
        Assert.Equal(2.2, r.Macros!.ProteinBasis.AppliedGramsPerKg);
    }

    [Theory]
    [InlineData(MacroPreference.Balanced, 176)]
    [InlineData(MacroPreference.HigherProtein, 176)]
    [InlineData(MacroPreference.LowerCarbohydrate, 176)]
    [InlineData(MacroPreference.HigherCarbohydrate, 176)]
    public void EveryStyle_StartsHigh(MacroPreference pref, int grams) =>
        Assert.Equal(grams, Calc(Adult(macro: pref)).Target!.ProteinGrams);

    [Fact]
    public void WithObesity_ItIsPerKgOfAdjustedWeight_NotCurrentWeight()
    {
        var r = Calc(Adult(heightCm: 175, weightKg: 140)); // BMI 45.7
        Assert.True(r.Macros!.ProteinBasis.ReferenceWeightKg < 140);
        Assert.Equal(2.2, r.Macros.ProteinBasis.AppliedGramsPerKg);
        Assert.True(r.Target!.ProteinGrams < 2.2 * 140);
    }

    [Fact]
    public void EnergyStillAddsUp_AndCarbohydrateIsChecked()
    {
        foreach (var goal in Enum.GetValues<PrimaryGoal>())
        {
            var r = Calc(Adult(goal: goal));
            var t = r.Target!;
            Assert.InRange(MacroCalculator.MacroEnergyKcal(t.ProteinGrams, t.CarbohydrateGrams, t.FatGrams), t.DailyCalories - 9, t.DailyCalories + 9);
            Assert.NotNull(r.Macros!.CarbohydrateReferencePercent);
        }
    }
}

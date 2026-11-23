using Luma.Nutrition;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

public class MacroCalculatorTests
{
    // Engine mechanics are tested with the spec v1.1 protein starting points (see TestData.SpecV11Distributions).
    private static NutritionCalculationResult Calc(NutritionProfile profile, int adjustment = 0, NutritionRuleSet? rules = null) =>
        TestData.Calc(profile, adjustment, rules ?? SpecV11Rules());

    public static IEnumerable<object[]> Profiles()
    {
        foreach (MacroPreference pref in Enum.GetValues<MacroPreference>())
        foreach (var (h, w, sex) in new[] { (150.0, 45.0, PhysiologicalCalculationProfile.Female), (165.0, 70.0, PhysiologicalCalculationProfile.Female),
                                             (180.0, 80.0, PhysiologicalCalculationProfile.Male), (175.0, 140.0, PhysiologicalCalculationProfile.Male),
                                             (200.0, 110.0, PhysiologicalCalculationProfile.Male) })
        foreach (var goal in new[] { PrimaryGoal.LoseWeight, PrimaryGoal.MaintainWeight, PrimaryGoal.GainWeight })
        foreach (var activity in new[] { ActivityLevel.Sedentary, ActivityLevel.ExtraActive })
        {
            yield return [pref, h, w, sex, goal, activity];
        }
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void MacroEnergy_MatchesTarget_WithinRounding(MacroPreference pref, double h, double w, PhysiologicalCalculationProfile sex, PrimaryGoal goal, ActivityLevel activity)
    {
        var r = Calc(Adult(heightCm: h, weightKg: w, profile: sex, goal: goal, activity: activity, macro: pref));
        if (r.SafetyStatus != SafetyStatus.Approved) return; // e.g. low BMI + weight loss

        var t = r.Target!;
        var energy = MacroCalculator.MacroEnergyKcal(t.ProteinGrams, t.CarbohydrateGrams, t.FatGrams);
        Assert.InRange(energy, t.DailyCalories - 2, t.DailyCalories + 2);
        Assert.True(t.ProteinGrams > 0 && t.FatGrams > 0 && t.CarbohydrateGrams > 0);
        Assert.Equal(25, t.FibreGrams); // fixed daily amount, separate from the macros
        Assert.InRange(r.Macros!.ProteinBasis.AppliedGramsPerKg, 1.19, 1.61);
        Assert.True(t.FatGrams * 9 >= t.DailyCalories * 0.20 - 9, "fat above minimum share");
        Assert.True(t.FatGrams * 9 <= t.DailyCalories * 0.35 + 9, "fat below maximum share");
    }

    [Fact]
    public void Balanced_UsesConfiguredProteinPerKgAndFatShare()
    {
        var t = Calc(Adult()).Target!; // 2350 kcal, 80 kg
        Assert.Equal(96, t.ProteinGrams);   // 1.2 g/kg
        Assert.Equal(78, t.FatGrams);       // 30% of 2350 / 9 = 78.3
        Assert.Equal(25, t.FibreGrams);     // fixed 25 g/day
        Assert.Equal(316, t.CarbohydrateGrams); // (2350 - 384 - 702) / 4
    }

    [Fact]
    public void Preferences_ProduceDifferentDistributions()
    {
        var balanced = Calc(Adult(macro: MacroPreference.Balanced)).Target!;
        var lowCarb = Calc(Adult(macro: MacroPreference.LowerCarbohydrate)).Target!;
        var highProtein = Calc(Adult(macro: MacroPreference.HigherProtein)).Target!;
        Assert.True(lowCarb.CarbohydrateGrams < balanced.CarbohydrateGrams);
        Assert.True(highProtein.ProteinGrams > balanced.ProteinGrams);
        Assert.Equal(balanced.DailyCalories, lowCarb.DailyCalories);
    }

    [Fact]
    public void HighBmi_UsesAdjustedReferenceWeightForProtein()
    {
        var r = Calc(Adult(heightCm: 175, weightKg: 140));
        var t = r.Target!;
        // weight at BMI 25 = 76.56; adjusted = 76.56 + 0.25*(140-76.56) = 92.42 -> 1.2 g/kg = 111
        Assert.Equal(111, t.ProteinGrams);
        Assert.Contains(r.Explanation, e => e.Code == "protein_reference_weight_adjusted");
        Assert.Equal(ReferenceWeightMethod.AdjustedBodyWeight, r.Macros!.ProteinBasis.Method);
        Assert.Equal(92.4, r.Macros.ProteinBasis.ReferenceWeightKg);
    }

    [Fact]
    public void MacroDistribution_IsConfigurable()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 };
        rules.MacroDistributions[MacroPreference.Balanced] = new MacroDistributionRule { ProteinGramsPerKg = 1.4, FatFractionOfEnergy = 0.35 };
        var t = Calc(Adult(), rules: rules).Target!;
        Assert.Equal(112, t.ProteinGrams);
        Assert.Equal(91, t.FatGrams); // 2350 x 0.35 / 9 = 91.4
    }
}

public class UnitConversionTests
{
    [Fact]
    public void PoundsAndKilograms_RoundTrip()
    {
        Assert.Equal(70, UnitConversion.PoundsToKg(154.32358352941), 6);
        Assert.Equal(100, UnitConversion.KgToPounds(UnitConversion.PoundsToKg(100)), 9);
    }

    [Fact]
    public void FeetAndInches_ToCm() => Assert.Equal(177.8, UnitConversion.FeetAndInchesToCm(5, 10), 9);

    [Fact]
    public void Imperial_IsNormalizedToMetric()
    {
        var (v, errors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput
        {
            System = MeasurementSystem.Imperial, HeightFeet = 5, HeightInches = 6, WeightLb = 180, TargetWeightLb = 165,
        });
        Assert.Empty(errors);
        Assert.Equal(167.64, v.HeightCm!.Value, 6);
        Assert.Equal(81.6466266, v.WeightKg!.Value, 6);
        Assert.Equal(74.84274105, v.TargetWeightKg!.Value, 6);
    }

    [Fact]
    public void ImperialAndMetricResults_Match()
    {
        var (imperial, _) = MeasurementNormalizer.Normalize(new BodyMeasurementInput { System = MeasurementSystem.Imperial, HeightFeet = 5, HeightInches = 10, WeightLb = 176.37 });
        var metric = Calc(Adult(heightCm: 177.8, weightKg: 80)).Target!;
        var fromImperial = Calc(Adult(heightCm: imperial.HeightCm!.Value, weightKg: imperial.WeightKg!.Value)).Target!;
        Assert.Equal(metric.DailyCalories, fromImperial.DailyCalories);
    }

    [Fact]
    public void MixedUnitSystems_AreRejected()
    {
        var (_, errors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput { System = MeasurementSystem.Metric, HeightCm = 170, WeightLb = 150 });
        Assert.Contains(errors, e => e.Code == "mixed_unit_systems");
    }

    [Theory]
    [InlineData(12)]
    [InlineData(-1)]
    public void InchesOutsideZeroToEleven_AreRejected(double inches)
    {
        var (_, errors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput { System = MeasurementSystem.Imperial, HeightFeet = 5, HeightInches = inches });
        Assert.Contains(errors, e => e.Code == "inches_must_be_0_to_11");
    }

    [Fact]
    public void NaN_IsRejected()
    {
        var (_, errors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput { System = MeasurementSystem.Metric, WeightKg = double.NaN });
        Assert.Contains(errors, e => e.Code == "not_a_number");
    }
}

public class ExplanationTextTests
{
    // Engine mechanics are tested with the spec v1.1 protein starting points (see TestData.SpecV11Distributions).
    private static NutritionCalculationResult Calc(NutritionProfile profile, int adjustment = 0, NutritionRuleSet? rules = null) =>
        TestData.Calc(profile, adjustment, rules ?? SpecV11Rules());

    [Fact]
    public void EveryEmittedCode_HasEnglishAndPortugueseText()
    {
        var profiles = new[]
        {
            Adult(), Adult(profile: null), Adult(age: 16), Adult(flags: SafetyFlag.Pregnant),
            Adult(heightCm: 175, weightKg: 140), Adult(age: 70, heightCm: 155, weightKg: 48, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary),
            Adult(heightCm: 170, weightKg: 65, targetWeightKg: 52), Adult(age: 85), Adult(heightCm: 500),
            Adult() with { SafetyQuestionnaireCompleted = false },
        };

        foreach (var r in profiles.Select(p => Calc(p, 100)))
        foreach (var e in r.Explanation)
        {
            Assert.True(ExplanationText.HasTemplate(e.Code), e.Code);
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "en"));
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "pt-BR"));
        }
    }

    [Fact]
    public void Portuguese_IsRenderedWithParameters()
    {
        var text = ExplanationText.Render(new ExplanationItem("bmr_estimate", ("bmr", 1780)), "pt-BR");
        Assert.Contains("1780 kcal/dia", text);
    }
}

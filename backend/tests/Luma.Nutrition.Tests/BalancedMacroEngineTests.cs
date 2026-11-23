using Luma.Nutrition;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

/// <summary>Balanced Macro Personalization Engine, spec v1.1 (calculation 1.1.0, rule set 2026.11.1-draft).</summary>
public class BalancedMacroEngineTests
{
    // Engine mechanics are tested with the spec v1.1 protein starting points (see TestData.SpecV11Distributions).
    private static NutritionCalculationResult Calc(NutritionProfile profile, int adjustment = 0, NutritionRuleSet? rules = null) =>
        TestData.Calc(profile, adjustment, rules ?? SpecV11Rules());

    private static MacroCalculationResult Macros(NutritionProfile p, NutritionRuleSet? rules = null)
    {
        var r = Calc(p, rules: rules);
        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus);
        return r.Macros!;
    }

    /// <summary>160 cm, 75 kg, sedentary woman losing weight: 1470 kcal, where 1.6 g/kg protein pushes carbohydrate below 45 %.</summary>
    private static NutritionProfile SmallEnergyHighProtein() =>
        Adult(heightCm: 160, weightKg: 75, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary,
            macro: MacroPreference.HigherProtein);

    // ------------------------------------------------------------------ defaults and versions

    [Fact]
    public void Balanced_IsTheDefaultStrategy()
    {
        Assert.Equal(MacroPreference.Balanced, new NutritionProfile().MacroPreference);
        Assert.Equal(MacroPreference.Balanced, Macros(Adult()).Strategy);
    }

    [Fact]
    public void RuleSetAndCalculationVersions_AreBumped()
    {
        var r = Calc(Adult());
        Assert.Equal("1.4.0", r.CalculationVersion);
        Assert.Equal("2026.11.4-draft", r.RuleSetVersion);
        Assert.False(r.RuleSetClinicallyReviewed);
    }

    // ------------------------------------------------------------------ energy consistency

    public static IEnumerable<object[]> Grid()
    {
        foreach (var pref in Enum.GetValues<MacroPreference>())
        foreach (var (h, w, sex) in new[] { (150.0, 45.0, PhysiologicalCalculationProfile.Female), (160.0, 75.0, PhysiologicalCalculationProfile.Female),
                                             (180.0, 80.0, PhysiologicalCalculationProfile.Male), (175.0, 140.0, PhysiologicalCalculationProfile.Male),
                                             (165.0, 120.0, PhysiologicalCalculationProfile.Female), (200.0, 110.0, PhysiologicalCalculationProfile.Male) })
        foreach (var goal in new[] { PrimaryGoal.LoseWeight, PrimaryGoal.MaintainWeight, PrimaryGoal.GainWeight })
        foreach (var activity in new[] { ActivityLevel.Sedentary, ActivityLevel.ExtraActive })
        foreach (var exercise in new[] { ExerciseType.None, ExerciseType.Strength })
        foreach (var age in new[] { 30, 70 })
        {
            yield return [pref, h, w, sex, goal, activity, exercise, age];
        }
    }

    [Theory]
    [MemberData(nameof(Grid))]
    public void EveryApprovedResult_IsEnergyConsistentAndInsideValidatedRanges(MacroPreference pref, double h, double w,
        PhysiologicalCalculationProfile sex, PrimaryGoal goal, ActivityLevel activity, ExerciseType exercise, int age)
    {
        var profile = Adult(age: age, heightCm: h, weightKg: w, profile: sex, goal: goal, activity: activity, macro: pref) with
        {
            ExerciseType = exercise, ExerciseSessionsPerWeek = exercise == ExerciseType.None ? 0 : 4,
        };
        var r = Calc(profile);
        if (r.SafetyStatus != SafetyStatus.Approved) return; // e.g. low BMI + weight loss

        var m = r.Macros!;
        var t = r.Target!;
        Assert.Equal((t.ProteinGrams, t.CarbohydrateGrams, t.FatGrams, t.FibreGrams), (m.ProteinGrams, m.CarbohydrateGrams, m.FatGrams, m.FibreGrams));
        Assert.Equal(t.DailyCalories, m.EnergyKcal);
        Assert.Equal(MacroCalculator.MacroEnergyKcal(m.ProteinGrams, m.CarbohydrateGrams, m.FatGrams), m.MacroEnergyKcal);
        Assert.InRange(m.MacroEnergyKcal, t.DailyCalories - 2, t.DailyCalories + 2);
        Assert.InRange(m.ProteinPercentOfEnergy + m.FatPercentOfEnergy + m.CarbohydratePercentOfEnergy, 99.7, 100.3);

        Assert.InRange(m.ProteinBasis.AppliedGramsPerKg, 1.19, 1.61);
        Assert.InRange(m.FatPercentOfEnergy, 19.8, 35.2);
        if (m.ReferenceStatus != MacroReferenceStatus.OutsideReference)
        {
            Assert.True(m.IsPrescriptive);
            Assert.InRange(m.CarbohydratePercentOfEnergy, 45, 60);
        }
        else
        {
            Assert.False(m.IsPrescriptive);
            Assert.True(m.ProfessionalReviewRecommended);
        }

        if (NutritionCalculationService.Bmi(w, h) > 30)
            Assert.NotEqual(ReferenceWeightMethod.CurrentWeight, m.ProteinBasis.Method);
    }

    [Fact]
    public void Preferences_DoNotChangeEnergyOrSafety()
    {
        var results = Enum.GetValues<MacroPreference>().Select(p => Calc(Adult(macro: p))).ToList();
        Assert.All(results, r => Assert.Equal(SafetyStatus.Approved, r.SafetyStatus));
        Assert.Single(results.Select(r => (r.Target!.DailyCalories, r.Target.MinimumCaloriesInRange, r.Target.MaximumCaloriesInRange, r.Estimates)).Distinct());
        Assert.Single(results.Select(r => r.Target!.FibreGrams).Distinct());
    }

    [Fact]
    public void Exercise_ChangesProteinOnly_NotEnergy()
    {
        var plain = Calc(Adult());
        var strength = Calc(Adult() with { ExerciseType = ExerciseType.Strength, ExerciseSessionsPerWeek = 4 });
        Assert.Equal(plain.Target!.DailyCalories, strength.Target!.DailyCalories);
        Assert.Equal(plain.Estimates, strength.Estimates);
        Assert.True(strength.Target.ProteinGrams > plain.Target.ProteinGrams);
    }

    // ------------------------------------------------------------------ protein

    [Fact]
    public void Protein_IsGramsPerKgOfReferenceWeight_AndBasisIsStored()
    {
        var m = Macros(Adult()); // 80 kg, BMI 24.7
        Assert.Equal(96, m.ProteinGrams); // 1.2 x 80
        Assert.Equal(80, m.ProteinBasis.ReferenceWeightKg);
        Assert.Equal(ReferenceWeightMethod.CurrentWeight, m.ProteinBasis.Method);
        Assert.Equal(1.2, m.ProteinBasis.BaseGramsPerKg);
        Assert.Equal(1.2, m.ProteinBasis.AppliedGramsPerKg);
        Assert.Contains("protein_reference_weight_current", m.ProteinBasis.Rationale);
    }

    [Fact]
    public void Obesity_NeverUsesCurrentWeight()
    {
        var m = Macros(Adult(heightCm: 175, weightKg: 140)); // BMI 45.7
        Assert.Equal(ReferenceWeightMethod.AdjustedBodyWeight, m.ProteinBasis.Method);
        Assert.Equal(92.4, m.ProteinBasis.ReferenceWeightKg); // 76.56 + 0.25 x (140 - 76.56)
        Assert.Equal(111, m.ProteinGrams);
        Assert.NotEqual(140 * 1.2, m.ProteinGrams);
    }

    [Fact]
    public void ObesityThreshold_IsExclusive()
    {
        // 180 cm: BMI 30 = 97.2 kg. At exactly the threshold current weight is still used.
        Assert.Equal(ReferenceWeightMethod.CurrentWeight, Macros(Adult(weightKg: 97.2)).ProteinBasis.Method);
        Assert.Equal(ReferenceWeightMethod.AdjustedBodyWeight, Macros(Adult(weightKg: 97.5)).ProteinBasis.Method);
    }

    [Fact]
    public void ProvidedReferenceWeight_IsUsedAndStored()
    {
        var m = Macros(Adult(heightCm: 175, weightKg: 140) with { ReferenceWeightKg = 85 });
        Assert.Equal(ReferenceWeightMethod.Provided, m.ProteinBasis.Method);
        Assert.Equal(85, m.ProteinBasis.ReferenceWeightKg);
        Assert.Equal(102, m.ProteinGrams);
    }

    [Theory]
    [InlineData(MacroPreference.Balanced, 96)]
    [InlineData(MacroPreference.HigherProtein, 128)]
    [InlineData(MacroPreference.LowerCarbohydrate, 112)]
    [InlineData(MacroPreference.HigherCarbohydrate, 96)]
    public void PreferenceProtein_StaysInsideValidatedRange(MacroPreference pref, int expected)
    {
        var m = Macros(Adult(macro: pref));
        Assert.Equal(expected, m.ProteinGrams);
        Assert.InRange(m.ProteinBasis.AppliedGramsPerKg, 1.2, 1.6);
    }

    [Fact]
    public void OlderAdult_GetsHigherProteinWithinRange()
    {
        var m = Macros(Adult(age: 70));
        Assert.Equal(1.4, m.ProteinBasis.AppliedGramsPerKg);
        Assert.Equal(112, m.ProteinGrams);
        Assert.Contains("protein_older_adult", m.ProteinBasis.Rationale);
    }

    [Theory]
    [InlineData(ExerciseType.Endurance, 4, 104)]  // 1.3 g/kg
    [InlineData(ExerciseType.Mixed, 3, 112)]      // 1.4
    [InlineData(ExerciseType.Strength, 2, 120)]   // 1.5
    [InlineData(ExerciseType.Strength, 1, 96)]    // below the minimum frequency: no change
    [InlineData(ExerciseType.None, 0, 96)]
    public void Exercise_PersonalisesProtein(ExerciseType type, int sessions, int expected)
    {
        var m = Macros(Adult() with { ExerciseType = type, ExerciseSessionsPerWeek = sessions });
        Assert.Equal(expected, m.ProteinGrams);
        Assert.Null(m.ProteinReview);
    }

    [Fact]
    public void ExerciseWithoutFrequency_IsExplained_NotGuessed()
    {
        var r = Calc(Adult() with { ExerciseType = ExerciseType.Strength });
        Assert.Equal(96, r.Macros!.ProteinGrams);
        Assert.Contains(r.Explanation, e => e.Code == "protein_exercise_frequency_missing");
    }

    [Fact]
    public void ActiveUserAboveMaximum_GetsReviewPath_NotHigherProtein()
    {
        var r = Calc(Adult(macro: MacroPreference.HigherProtein) with { ExerciseType = ExerciseType.Strength, ExerciseSessionsPerWeek = 5 });
        var m = r.Macros!;
        Assert.Equal(1.9, m.ProteinBasis.PersonalisedGramsPerKg);
        Assert.Equal(1.6, m.ProteinBasis.AppliedGramsPerKg); // validated maximum applied
        Assert.Equal(128, m.ProteinGrams);
        Assert.NotNull(m.ProteinReview);
        Assert.Equal(1.9, m.ProteinReview!.SuggestedGramsPerKg);
        Assert.Equal(152, m.ProteinReview.SuggestedProteinGrams);
        Assert.Contains("protein_review_available", m.Flags);
        Assert.Contains(r.Explanation, e => e.Code == "protein_review_active_user");
    }

    [Fact]
    public void ReviewSuggestion_IsCappedAtReviewMaximum()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 };
        rules.ExerciseProteinIncrementGramsPerKg[ExerciseType.Strength] = 0.8;
        var m = Macros(Adult(age: 70, macro: MacroPreference.HigherProtein) with { ExerciseType = ExerciseType.Strength, ExerciseSessionsPerWeek = 5 }, rules);
        Assert.Equal(2.0, m.ProteinReview!.SuggestedGramsPerKg);
        Assert.Equal(1.6, m.ProteinBasis.AppliedGramsPerKg);
    }

    [Fact]
    public void InactiveUserAboveMaximum_IsLimited_WithoutReviewPath()
    {
        var r = Calc(Adult(age: 70, macro: MacroPreference.HigherProtein)); // 1.6 + 0.2
        Assert.Null(r.Macros!.ProteinReview);
        Assert.Equal(1.6, r.Macros.ProteinBasis.AppliedGramsPerKg);
        Assert.Contains(r.Explanation, e => e.Code == "protein_limited_to_validated_maximum");
    }

    // ------------------------------------------------------------------ fat and carbohydrate

    [Fact]
    public void Fat_DefaultsToThirtyPercent()
    {
        var m = Macros(Adult());
        Assert.Equal(78, m.FatGrams); // 2350 x 0.30 / 9 = 78.3
        Assert.Equal(30, m.ConfiguredFatPercentOfEnergy);
        Assert.InRange(m.FatPercentOfEnergy, 29.5, 30.5);
    }

    [Theory]
    [InlineData(0.35, 91, false)]
    [InlineData(0.25, 65, false)]
    // 20 % fat leaves carbohydrate at 63.8 %, above the reference, so fat is raised (explained) to 62 g / 23.7 %.
    [InlineData(0.20, 62, true)]
    public void Fat_IsConfigurableInsideItsRange(double fraction, int expected, bool alternative)
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 };
        rules.MacroDistributions[MacroPreference.Balanced] = new MacroDistributionRule { ProteinGramsPerKg = 1.2, FatFractionOfEnergy = fraction };
        var m = Macros(Adult(), rules);
        Assert.Equal(fraction * 100, m.ConfiguredFatPercentOfEnergy, 6);
        Assert.Equal(expected, m.FatGrams);
        Assert.Equal(alternative, m.AlternativesApplied.Count > 0);
    }

    [Fact]
    public void Carbohydrate_IsTheRemainingEnergy()
    {
        var m = Macros(Adult());
        Assert.Equal(316, m.CarbohydrateGrams); // (2350 - 96x4 - 78x9) / 4
        Assert.Equal(53.8, m.CarbohydratePercentOfEnergy);
        Assert.Equal(MacroReferenceStatus.WithinReference, m.ReferenceStatus);
        Assert.True(m.IsPrescriptive);
        Assert.Empty(m.Flags);
        Assert.Equal(new PercentRange(45, 60, new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 }.CarbohydrateReferenceSource), m.CarbohydrateReferencePercent);
    }

    [Fact]
    public void Fibre_IsTwentyFiveGramsADay_IndependentOfEnergy()
    {
        Assert.Equal(25, Macros(Adult()).FibreGrams);
        Assert.Equal(25, Macros(Adult(goal: PrimaryGoal.GainWeight, activity: ActivityLevel.ExtraActive)).FibreGrams);
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, FibreGramsPerDay = 30 };
        var m = Macros(Adult(), rules);
        Assert.Equal(30, m.FibreGrams);
        Assert.Equal(316, m.CarbohydrateGrams); // fibre doesn't move the three macros
    }

    // ------------------------------------------------------------------ distribution boundaries

    [Fact]
    public void CarbohydrateBelowReference_IsFlagged_AndValidatedAlternativeIsExplained()
    {
        var r = Calc(SmallEnergyHighProtein());
        var m = r.Macros!;
        Assert.Equal(1470, m.EnergyKcal);
        // Fat goes down first but stops at 0.5 g/kg (38 g for 75 kg, rule set 2026.11.3), then protein moves a little
        // inside its validated range (1.6 -> 1.55 g/kg) so carbohydrate reaches the reference.
        Assert.Equal(116, m.ProteinGrams);
        Assert.Equal(38, m.FatGrams);
        Assert.Equal(166, m.CarbohydrateGrams);
        Assert.Equal(MacroReferenceStatus.AdjustedWithinRules, m.ReferenceStatus);
        Assert.True(m.IsPrescriptive);
        Assert.Contains("carbohydrate_below_reference", m.Flags);
        Assert.Equal(["fat_share_changed", "protein_factor_changed"], m.AlternativesApplied);
        Assert.InRange(m.CarbohydratePercentOfEnergy, 45, 60);
        Assert.Contains(r.Explanation, e => e.Code == "carbohydrate_below_reference");
        Assert.Contains(r.Explanation, e => e.Code == "macro_alternative_fat");
    }

    [Fact]
    public void CarbohydrateAboveReference_RaisesFatInsideItsRange()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMaximumFraction = 0.50 };
        var m = Macros(Adult(), rules);
        Assert.Equal(89, m.FatGrams);
        Assert.Equal(291, m.CarbohydrateGrams);
        Assert.Equal(MacroReferenceStatus.AdjustedWithinRules, m.ReferenceStatus);
        Assert.Contains("carbohydrate_above_reference", m.Flags);
    }

    [Fact]
    public void WhenFatIsNotEnough_ProteinMovesOnlyInsideItsRange()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMinimumFraction = 0.60, CarbohydrateReferenceMaximumFraction = 0.65 };
        var m = Macros(Adult(macro: MacroPreference.HigherProtein), rules);
        Assert.Equal(["fat_share_changed", "protein_factor_changed"], m.AlternativesApplied);
        Assert.Equal(53, m.FatGrams);      // fat at its 20 % floor
        Assert.Equal(115, m.ProteinGrams); // 1.6 -> 1.44 g/kg
        Assert.Equal(353, m.CarbohydrateGrams);
        Assert.InRange(m.ProteinBasis.AppliedGramsPerKg, 1.2, 1.6);
        Assert.InRange(m.FatPercentOfEnergy, 19.8, 35);
        Assert.Equal(MacroReferenceStatus.AdjustedWithinRules, m.ReferenceStatus);
    }

    [Fact]
    public void NoValidatedAlternative_IsNonPrescriptive_AndValuesAreNotForced()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMinimumFraction = 0.65, CarbohydrateReferenceMaximumFraction = 0.70 };
        var r = Calc(Adult(macro: MacroPreference.HigherProtein), rules: rules);
        var m = r.Macros!;
        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus); // calories are unaffected
        Assert.Equal(MacroReferenceStatus.OutsideReference, m.ReferenceStatus);
        Assert.False(m.IsPrescriptive);
        Assert.True(m.ProfessionalReviewRecommended);
        Assert.Contains("professional_review_recommended", m.Flags);
        Assert.True(m.CarbohydratePercentOfEnergy < 65, "carbohydrate is not forced into the range");
        Assert.True(m.FatGrams >= 53 && m.ProteinGrams >= 96, "fat and protein never leave their validated ranges");
        Assert.Contains(r.Explanation, e => e.Code == "macros_non_prescriptive");
    }

    [Fact]
    public void AlternativesDisabled_FlagsAndGoesNonPrescriptive()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, AllowValidatedAlternativeDistribution = false };
        var m = Macros(SmallEnergyHighProtein(), rules);
        Assert.Equal(MacroReferenceStatus.OutsideReference, m.ReferenceStatus);
        Assert.Empty(m.AlternativesApplied);
        Assert.Equal(49, m.FatGrams); // configured 30 % kept as is
        Assert.Equal(137, m.CarbohydrateGrams);
        Assert.False(m.IsPrescriptive);
    }

    [Fact]
    public void ExactlyAtReferenceBounds_IsWithinReference()
    {
        // 2350 kcal, 96 g protein, carbohydrate reference set exactly at the computed 53.8 %.
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMinimumFraction = 316 * 4 / 2350.0, CarbohydrateReferenceMaximumFraction = 316 * 4 / 2350.0 };
        var m = Macros(Adult(), rules);
        Assert.Equal(316, m.CarbohydrateGrams);
        Assert.Equal(MacroReferenceStatus.WithinReference, m.ReferenceStatus);
    }

    // ------------------------------------------------------------------ rounding

    [Fact]
    public void Grams_RoundHalfAwayFromZero()
    {
        Assert.Equal(3, MacroCalculator.RoundGrams(2.5));
        Assert.Equal(107, MacroCalculator.RoundGrams(106.5));
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 };
        rules.MacroDistributions[MacroPreference.Balanced] = new MacroDistributionRule { ProteinGramsPerKg = 1.5, FatFractionOfEnergy = 0.30 };
        Assert.Equal(107, Macros(Adult() with { ReferenceWeightKg = 71 }, rules).ProteinGrams); // 71 x 1.5 = 106.5
    }

    [Fact]
    public void ReferenceWeightAndPercentages_AreRoundedForStorage()
    {
        var m = Macros(Adult(heightCm: 175, weightKg: 140));
        Assert.Equal(Math.Round(m.ProteinBasis.ReferenceWeightKg, 1), m.ProteinBasis.ReferenceWeightKg);
        Assert.Equal(Math.Round(m.CarbohydratePercentOfEnergy, 1), m.CarbohydratePercentOfEnergy);
        Assert.Equal(Math.Round(m.ProteinBasis.AppliedGramsPerKg, 2), m.ProteinBasis.AppliedGramsPerKg);
    }

    // ------------------------------------------------------------------ missing data, invalid input, safety

    [Theory]
    [InlineData("height")]
    [InlineData("currentWeight")]
    [InlineData("physiologicalCalculationProfile")]
    [InlineData("dateOfBirth")]
    public void MissingProfileData_ProducesNoMacros(string field)
    {
        var p = field switch
        {
            "height" => Adult() with { HeightCm = null },
            "currentWeight" => Adult() with { WeightKg = null },
            "dateOfBirth" => Adult() with { DateOfBirth = null },
            _ => Adult(profile: null),
        };
        var r = Calc(p);
        Assert.Equal(SafetyStatus.InsufficientData, r.SafetyStatus);
        Assert.Contains(field, r.MissingFields);
        Assert.Null(r.Macros);
        Assert.Null(r.Target);
    }

    [Fact]
    public void OptionalInputsMissing_StillCalculates()
    {
        var m = Macros(Adult() with { ExerciseType = null, ExerciseSessionsPerWeek = null, ReferenceWeightKg = null });
        Assert.Equal(96, m.ProteinGrams);
    }

    [Theory]
    [InlineData(20.0, "out_of_range")]          // below plausible weight
    [InlineData(400.0, "out_of_range")]
    [InlineData(double.NaN, "out_of_range")]
    [InlineData(55.0, "implausible_for_height")] // BMI 17 at 180 cm
    [InlineData(120.0, "implausible_for_height")] // BMI 37
    public void InvalidReferenceWeight_IsRejected(double referenceKg, string code)
    {
        var r = Calc(Adult() with { ReferenceWeightKg = referenceKg });
        Assert.Equal(SafetyStatus.InvalidInput, r.SafetyStatus);
        Assert.Contains(r.ValidationErrors, e => e.Field == "referenceWeight" && e.Code == code);
        Assert.Null(r.Macros);
    }

    [Fact]
    public void ReferenceWeightEqualToCurrentWeight_IsRejectedWithObesity()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, ReferenceWeightMaximumBmi = 50 }; // so only the obesity rule applies
        var r = Calc(Adult(heightCm: 175, weightKg: 140) with { ReferenceWeightKg = 140 }, rules: rules);
        Assert.Equal(SafetyStatus.InvalidInput, r.SafetyStatus);
        Assert.Contains(r.ValidationErrors, e => e.Code == "must_be_below_current_weight_with_obesity");
    }

    [Theory]
    [InlineData(SafetyFlag.Pregnant)]
    [InlineData(SafetyFlag.Breastfeeding)]
    [InlineData(SafetyFlag.ChronicKidneyDisease)]
    [InlineData(SafetyFlag.EatingDisorderHistory)]
    [InlineData(SafetyFlag.RecentBariatricSurgery)]
    public void SafetyFlags_BlockMacroTargets(SafetyFlag flag)
    {
        var r = Calc(Adult(macro: MacroPreference.HigherProtein, flags: flag) with { ExerciseType = ExerciseType.Strength, ExerciseSessionsPerWeek = 5 });
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
        Assert.Null(r.Macros);
        Assert.Null(r.Target);
    }

    [Fact]
    public void UnderMinimumAge_GetsNoMacros()
    {
        var r = Calc(Adult(age: 16));
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
        Assert.Null(r.Macros);
    }

    [Fact]
    public void SafetyQuestionnaireNotAnswered_GetsNoMacros()
    {
        var r = Calc(Adult() with { SafetyQuestionnaireCompleted = false });
        Assert.Equal(SafetyStatus.InsufficientData, r.SafetyStatus);
        Assert.Null(r.Macros);
    }

    // ------------------------------------------------------------------ unsupported combinations

    [Theory]
    [InlineData(1.0, 0.30)] // protein below 1.2 g/kg
    [InlineData(1.8, 0.30)] // protein above 1.6 g/kg
    [InlineData(1.2, 0.40)] // fat above 35 %
    [InlineData(1.2, 0.15)] // fat below 20 %
    public void PreferenceOutsideValidatedRanges_IsRejected(double proteinPerKg, double fat)
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 };
        rules.MacroDistributions[MacroPreference.LowerCarbohydrate] = new MacroDistributionRule { ProteinGramsPerKg = proteinPerKg, FatFractionOfEnergy = fat };
        var r = Calc(Adult(macro: MacroPreference.LowerCarbohydrate), rules: rules);
        Assert.Equal(SafetyStatus.InvalidInput, r.SafetyStatus);
        Assert.Contains(r.ValidationErrors, e => e.Field == "macroPreference" && e.Code == "distribution_outside_validated_range");
        Assert.Equal(SafetyStatus.Approved, Calc(Adult(), rules: rules).SafetyStatus); // other preferences unaffected
    }

    [Fact]
    public void IncoherentRuleRanges_AreRejected()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, FatFractionOfEnergyMinimum = 0.40, FatFractionOfEnergyMaximum = 0.30 };
        Assert.Contains(Calc(Adult(), rules: rules).ValidationErrors, e => e.Code == "distribution_outside_validated_range");
    }

    [Fact]
    public void PreferenceWithoutDistribution_IsRejected()
    {
        var rules = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15 };
        rules.MacroDistributions.Remove(MacroPreference.HigherCarbohydrate);
        Assert.Contains(Calc(Adult(macro: MacroPreference.HigherCarbohydrate), rules: rules).ValidationErrors, e => e.Code == "no_distribution_configured");
    }

    [Theory]
    [InlineData(null, 3, "exerciseType", "required_with_exercise_sessions")]
    [InlineData(ExerciseType.None, 3, "exerciseType", "required_with_exercise_sessions")]
    [InlineData(ExerciseType.Strength, 15, "exerciseSessionsPerWeek", "out_of_range")]
    [InlineData(ExerciseType.Strength, -1, "exerciseSessionsPerWeek", "out_of_range")]
    public void InvalidExerciseCombinations_AreRejected(ExerciseType? type, int sessions, string field, string code)
    {
        var r = Calc(Adult() with { ExerciseType = type, ExerciseSessionsPerWeek = sessions });
        Assert.Equal(SafetyStatus.InvalidInput, r.SafetyStatus);
        Assert.Contains(r.ValidationErrors, e => e.Field == field && e.Code == code);
    }

    // ------------------------------------------------------------------ unit conversion

    [Fact]
    public void ImperialReferenceWeight_IsConverted()
    {
        var (v, errors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput
        {
            System = MeasurementSystem.Imperial, HeightFeet = 5, HeightInches = 9, WeightLb = 300, ReferenceWeightLb = 187.393,
        });
        Assert.Empty(errors);
        Assert.Equal(85.0, v.ReferenceWeightKg!.Value, 2);

        var metric = Macros(Adult(heightCm: 175, weightKg: 136.08) with { ReferenceWeightKg = 85 });
        var fromImperial = Macros(Adult(heightCm: v.HeightCm!.Value, weightKg: v.WeightKg!.Value) with { ReferenceWeightKg = v.ReferenceWeightKg });
        Assert.Equal(metric.ProteinGrams, fromImperial.ProteinGrams);
    }

    [Fact]
    public void ReferenceWeightInTheOtherUnitSystem_IsRejected()
    {
        var (_, metricErrors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput { System = MeasurementSystem.Metric, WeightKg = 80, ReferenceWeightLb = 170 });
        var (_, imperialErrors) = MeasurementNormalizer.Normalize(new BodyMeasurementInput { System = MeasurementSystem.Imperial, WeightLb = 170, ReferenceWeightKg = 80 });
        Assert.Contains(metricErrors, e => e.Code == "mixed_unit_systems");
        Assert.Contains(imperialErrors, e => e.Code == "mixed_unit_systems");
    }

    // ------------------------------------------------------------------ explanations

    [Fact]
    public void EveryNewExplanationCode_HasEnglishAndPortugueseText()
    {
        var withNarrowRange = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMinimumFraction = 0.65, CarbohydrateReferenceMaximumFraction = 0.70 };
        var withLowMax = new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMaximumFraction = 0.50 };
        var results = new[]
        {
            Calc(Adult()), Calc(Adult(age: 70)), Calc(Adult(age: 70, macro: MacroPreference.HigherProtein)),
            Calc(Adult(heightCm: 175, weightKg: 140)), Calc(Adult(heightCm: 175, weightKg: 140) with { ReferenceWeightKg = 85 }),
            Calc(Adult() with { ExerciseType = ExerciseType.Strength }),
            Calc(Adult(macro: MacroPreference.HigherProtein) with { ExerciseType = ExerciseType.Strength, ExerciseSessionsPerWeek = 5 }),
            Calc(SmallEnergyHighProtein()), Calc(Adult(), rules: withLowMax),
            Calc(Adult(macro: MacroPreference.HigherProtein), rules: withNarrowRange),
            Calc(Adult(macro: MacroPreference.HigherProtein), rules: new NutritionRuleSet { MacroDistributions = SpecV11Distributions(), ProteinGramsPerKgMaximum = 1.6, ProteinGramsPerKgMaximumWithReview = 2.0, RecompositionProteinGramsPerKg = 1.6, WeightLossDeficitFraction = 0.15, CarbohydrateReferenceMinimumFraction = 0.60, CarbohydrateReferenceMaximumFraction = 0.65 }),
        };

        var codes = results.SelectMany(r => r.Explanation).ToList();
        foreach (var expected in new[] { "protein_reference_weight_current", "protein_reference_weight_adjusted", "protein_reference_weight_provided",
                     "protein_older_adult", "protein_exercise", "protein_exercise_frequency_missing", "protein_limited_to_validated_maximum",
                     "protein_review_active_user", "carbohydrate_below_reference", "carbohydrate_above_reference", "macro_alternative_fat",
                     "macro_alternative_protein", "macros_non_prescriptive", "fibre_target", "balanced_macro_split" })
        {
            Assert.Contains(codes, e => e.Code == expected);
        }

        foreach (var e in codes)
        {
            Assert.True(ExplanationText.HasTemplate(e.Code), e.Code);
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "en"));
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "pt-BR"));
        }
    }

    [Fact]
    public void StoredResultsFromVersion100_StillRender()
    {
        // Old results stored these codes; their templates are kept.
        Assert.True(ExplanationText.HasTemplate("macro_split"));
        Assert.True(ExplanationText.HasTemplate("protein_uses_adjusted_weight"));
        Assert.True(ExplanationText.HasTemplate("fat_reduced_for_minimum_carbohydrate"));
    }

    [Fact]
    public void EnumParameters_AreShownInTheReadersLanguage()
    {
        var r = Calc(Adult(macro: MacroPreference.HigherProtein) with { ExerciseType = ExerciseType.Strength, ExerciseSessionsPerWeek = 3 });
        var exercise = r.Explanation.Single(e => e.Code == "protein_exercise");
        var split = r.Explanation.Single(e => e.Code == "balanced_macro_split");
        Assert.Contains("exercícios (musculação)", ExplanationText.Render(exercise, "pt-BR"));
        Assert.Contains("do strength exercise", ExplanationText.Render(exercise, "en"));
        Assert.Contains("Divisão sugerida (Mais proteína)", ExplanationText.Render(split, "pt-BR"));
        Assert.Contains("Suggested split (Higher protein)", ExplanationText.Render(split, "en"));
        Assert.DoesNotContain("Strength", ExplanationText.Render(exercise, "pt-BR"));
        // Results stored by calculation 1.0.0 used the same parameter name.
        Assert.Contains("(Equilibrado)", ExplanationText.Render(new ExplanationItem("macro_split", ("preference", "Balanced")), "pt-BR"));
    }
}

using Luma.Nutrition;

namespace Luma.Nutrition.Tests;

public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

public static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 11, 11);

    public static DateOnly BornYearsAgo(int years) => Today.AddYears(-years);

    public static NutritionProfile Adult(
        int age = 30,
        double heightCm = 180,
        double weightKg = 80,
        PhysiologicalCalculationProfile? profile = PhysiologicalCalculationProfile.Male,
        ActivityLevel activity = ActivityLevel.ModeratelyActive,
        PrimaryGoal goal = PrimaryGoal.LoseWeight,
        double? targetWeightKg = null,
        MacroPreference macro = MacroPreference.Balanced,
        params SafetyFlag[] flags) => new()
    {
        DateOfBirth = BornYearsAgo(age),
        HeightCm = heightCm,
        WeightKg = weightKg,
        PhysiologicalProfile = profile,
        ActivityLevel = activity,
        PrimaryGoal = goal,
        TargetWeightKg = targetWeightKg,
        MacroPreference = macro,
        SafetyQuestionnaireCompleted = true,
        SafetyFlags = flags,
    };

    /// <summary>The protein starting points of spec v1.1 (rule set 2026.11.1): Balanced 1.2 g/kg. Engine-mechanics tests
    /// use them so personalisation (age, exercise) has room to show below the 1.6 g/kg maximum.</summary>
    public static Dictionary<MacroPreference, MacroDistributionRule> SpecV11Distributions() => new()
    {
        [MacroPreference.Balanced] = new() { ProteinGramsPerKg = 1.2, FatFractionOfEnergy = 0.30 },
        [MacroPreference.HigherProtein] = new() { ProteinGramsPerKg = 1.6, FatFractionOfEnergy = 0.30 },
        [MacroPreference.LowerCarbohydrate] = new() { ProteinGramsPerKg = 1.4, FatFractionOfEnergy = 0.35 },
        [MacroPreference.HigherCarbohydrate] = new() { ProteinGramsPerKg = 1.2, FatFractionOfEnergy = 0.25 },
    };

    /// <summary>Spec v1.1 rule values (before 2026.11.4 raised protein to 2.2 g/kg and the weight-loss deficit to 20 %),
    /// so engine-mechanics tests keep stable numbers. Tests that need other overrides list the same values inline.</summary>
    public static NutritionRuleSet SpecV11Rules() => new()
    {
        MacroDistributions = SpecV11Distributions(),
        ProteinGramsPerKgMaximum = 1.6,
        ProteinGramsPerKgMaximumWithReview = 2.0,
        RecompositionProteinGramsPerKg = 1.6,
        WeightLossDeficitFraction = 0.15,
    };

    public static NutritionCalculationService Service(NutritionRuleSet? rules = null) =>
        new(rules ?? new NutritionRuleSet(), new FixedClock(Now));

    public static NutritionCalculationResult Calc(NutritionProfile profile, int adjustment = 0, NutritionRuleSet? rules = null) =>
        Service(rules).Calculate(new NutritionCalculationRequest { Profile = profile, AcceptedReviewAdjustmentKcal = adjustment });
}

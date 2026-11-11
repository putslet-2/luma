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

    public static NutritionCalculationService Service(NutritionRuleSet? rules = null) =>
        new(rules ?? new NutritionRuleSet(), new FixedClock(Now));

    public static NutritionCalculationResult Calc(NutritionProfile profile, int adjustment = 0, NutritionRuleSet? rules = null) =>
        Service(rules).Calculate(new NutritionCalculationRequest { Profile = profile, AcceptedReviewAdjustmentKcal = adjustment });
}

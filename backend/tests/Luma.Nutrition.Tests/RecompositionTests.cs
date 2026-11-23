using Luma.Nutrition;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

/// <summary>The "lose fat and build muscle" goal: a smaller deficit, protein at the top of the validated range, and
/// every weight-loss safety rule.</summary>
public class RecompositionTests
{
    private static NutritionProfile Recomp(int age = 30, double heightCm = 180, double weightKg = 80,
        PhysiologicalCalculationProfile profile = PhysiologicalCalculationProfile.Male, ActivityLevel activity = ActivityLevel.ModeratelyActive,
        double? targetWeightKg = null, params SafetyFlag[] flags) =>
        Adult(age, heightCm, weightKg, profile, activity, PrimaryGoal.BodyRecomposition, targetWeightKg, flags: flags);

    [Fact]
    public void Deficit_IsSmallerThanForWeightLoss()
    {
        var recomp = Calc(Recomp());
        var loss = Calc(Adult());
        Assert.Equal(SafetyStatus.Approved, recomp.SafetyStatus);
        // TDEE 2759; 10 % = 275.9 kcal (under the 300 cap) -> 2483 -> rounded to 10
        Assert.Equal(2480, recomp.Target!.DailyCalories);
        Assert.True(recomp.Target.DailyCalories > loss.Target!.DailyCalories);
        Assert.True(recomp.Target.DailyCalories < recomp.Estimates!.TdeeKcal);
        Assert.Contains(recomp.Explanation, e => e.Code == "goal_recomposition" && e.Parameters["deficit"] == "276");
        Assert.Contains(recomp.Explanation, e => e.Code == "recomposition_strength_training");
    }

    [Fact]
    public void Deficit_IsCappedAt300()
    {
        var r = Calc(Recomp(weightKg: 130, heightCm: 195, activity: ActivityLevel.ExtraActive));
        Assert.InRange(r.Estimates!.TdeeKcal - r.Target!.DailyCalories, 295, 305);
    }

    [Fact]
    public void Protein_IsAtTheTopOfTheValidatedRange()
    {
        var r = Calc(Recomp());
        Assert.Equal(176, r.Target!.ProteinGrams); // 2.2 g/kg x 80 kg
        Assert.Equal(2.2, r.Macros!.ProteinBasis.AppliedGramsPerKg);
    }

    [Fact]
    public void Protein_IsRaisedByTheGoal_WhenTheStyleStartsLower()
    {
        // With a lower starting point (spec v1.1 Balanced, 1.2 g/kg) the goal itself lifts protein to 1.6 and says why.
        var r = Calc(Recomp(), rules: SpecV11Rules());
        Assert.Equal(128, r.Target!.ProteinGrams);
        Assert.Contains("protein_recomposition", r.Macros!.ProteinBasis.Rationale);
        Assert.Contains(r.Explanation, e => e.Code == "protein_recomposition");
        Assert.Equal(96, Calc(Adult(goal: PrimaryGoal.MaintainWeight), rules: SpecV11Rules()).Target!.ProteinGrams); // other goals don't
    }

    [Fact]
    public void Protein_NeverGoesAboveTheValidatedMaximumAutomatically()
    {
        var r = Calc(Recomp(age: 70));
        Assert.Equal(2.2, r.Macros!.ProteinBasis.AppliedGramsPerKg);
    }

    [Fact]
    public void EnergyFromMacros_MatchesTheTarget()
    {
        var r = Calc(Recomp());
        var macroKcal = MacroCalculator.MacroEnergyKcal(r.Target!.ProteinGrams, r.Target.CarbohydrateGrams, r.Target.FatGrams);
        Assert.InRange(macroKcal, r.Target.DailyCalories - 9, r.Target.DailyCalories + 9);
    }

    [Fact]
    public void Range_NeverReachesAboveMaintenance()
    {
        var r = Calc(Recomp());
        Assert.True(r.Target!.MaximumCaloriesInRange <= r.Estimates!.TdeeKcal + 5);
    }

    [Fact]
    public void LowBmi_IsReferred_LikeWeightLoss()
    {
        var r = Calc(Recomp(weightKg: 58, heightCm: 180)); // BMI 17.9
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
        Assert.Null(r.Target);
    }

    [Fact]
    public void OverTheWeightLossAgeLimit_IsReferred() =>
        Assert.Equal(SafetyStatus.ReferralRecommended, Calc(Recomp(age: new NutritionRuleSet().MaximumAgeForAutomatedWeightLossYears + 1)).SafetyStatus);

    [Theory]
    [InlineData(SafetyFlag.Pregnant)]
    [InlineData(SafetyFlag.EatingDisorderHistory)]
    public void SafetyFlags_StillBlock(SafetyFlag flag) =>
        Assert.Null(Calc(Recomp(profile: PhysiologicalCalculationProfile.Female, flags: flag)).Target);

    [Fact]
    public void NoRoomForADeficit_KeepsMaintenance()
    {
        // Small, sedentary, older: estimated use is at or below the floor, so no deficit is offered — the target is
        // estimated maintenance (as for weight loss), never a cut.
        var r = Calc(Recomp(age: 60, heightCm: 150, weightKg: 50, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary));
        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus);
        Assert.Contains(r.Explanation, e => e.Code == "no_safe_deficit_available");
        Assert.InRange(r.Target!.DailyCalories, r.Estimates!.TdeeKcal - 5, r.Estimates.TdeeKcal + 5);
    }

    [Fact]
    public void ATargetWeight_AtOrAboveCurrent_IsAccepted() =>
        Assert.Equal(SafetyStatus.Approved, Calc(Recomp(targetWeightKg: 80)).SafetyStatus);

    [Theory]
    [InlineData(2.4, 0.075, 250)] // protein above the validated maximum
    [InlineData(2.2, 0.25, 250)]  // deficit fraction above weight loss
    [InlineData(2.2, 0.075, 600)] // cap above weight loss
    public void RulesOutsideTheValidatedRanges_AreRejected(double protein, double fraction, int cap)
    {
        var rules = new NutritionRuleSet { RecompositionProteinGramsPerKg = protein, RecompositionDeficitFraction = fraction, MaximumRecompositionDeficitKcal = cap };
        var r = Calc(Recomp(), rules: rules);
        Assert.Null(r.Target);
        Assert.Contains(r.ValidationErrors, e => e.Code == "recomposition_rules_outside_validated_range");
    }

    [Fact]
    public void EveryExplanation_HasEnglishAndPortugueseText()
    {
        foreach (var e in Calc(Recomp()).Explanation.Concat(Calc(Recomp(), rules: SpecV11Rules()).Explanation))
        {
            Assert.True(ExplanationText.HasTemplate(e.Code), e.Code);
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "en"));
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "pt-BR"));
        }
    }
}

public class RecompositionWeeklyReviewTests
{
    private static WeeklyReviewRequest Request(double startKg, double kgPerWeek)
    {
        var start = Today.AddDays(-27);
        return new WeeklyReviewRequest
        {
            ReviewDate = Today,
            CurrentCalculation = new NutritionCalculationRequest { Profile = Adult(goal: PrimaryGoal.BodyRecomposition) },
            TargetEffectiveSince = Today.AddDays(-60),
            Weights = Enumerable.Range(0, 28).Select(i => new WeightRecord(start.AddDays(i), startKg + (kgPerWeek / 7 * i))).ToList(),
            DiaryDays = Enumerable.Range(0, 28).Select(i => new DiaryDayRecord(start.AddDays(i), 3, 2500, true)).ToList(),
            Wellbeing = [],
        };
    }

    private static WeeklyProgressReviewService Service() => new(TestData.Service(), new NutritionRuleSet(), new WeeklyReviewRules());

    [Theory]
    [InlineData(0)]    // steady weight: expected while building muscle
    [InlineData(0.1)]  // slight gain
    [InlineData(-0.1)] // slow loss
    public void SteadyWeight_IsNeverCutFurther(double kgPerWeek)
    {
        var r = Service().Review(Request(80, kgPerWeek));
        Assert.Equal(WeeklyReviewStatus.NoChangeRecommended, r.Status);
        Assert.Null(r.Proposal);
        Assert.Contains(r.Explanation, e => e.Code == "review_recomposition_weight_steady");
    }

    [Fact]
    public void LosingTooFast_ProposesMoreFood()
    {
        var r = Service().Review(Request(82, -1.2));
        Assert.Equal(WeeklyReviewStatus.AdjustmentProposed, r.Status);
        Assert.True(r.Proposal!.DeltaKcal > 0);
        Assert.True(r.RequiresUserConfirmation);
    }
}

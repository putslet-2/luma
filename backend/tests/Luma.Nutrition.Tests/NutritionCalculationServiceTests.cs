using Luma.Nutrition;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

public class EnergyEquationTests
{
    [Fact]
    public void MifflinStJeor_Male_MatchesPublishedFormula() =>
        Assert.Equal(1780, EnergyEquations.MifflinStJeorBmr(80, 180, 30, PhysiologicalCalculationProfile.Male), 6);

    [Fact]
    public void MifflinStJeor_Female_MatchesPublishedFormula() =>
        Assert.Equal(1320.25, EnergyEquations.MifflinStJeorBmr(60, 165, 30, PhysiologicalCalculationProfile.Female), 6);

    [Theory]
    [InlineData(2000, 1, 1, 2026, 11, 11, 26)]
    [InlineData(2000, 11, 11, 2026, 11, 11, 26)] // birthday today
    [InlineData(2000, 11, 12, 2026, 11, 11, 25)] // birthday tomorrow
    [InlineData(2004, 2, 29, 2026, 2, 28, 21)]   // leap-day birthday, non-leap year
    public void AgeOn_HandlesBirthdayBoundaries(int y, int m, int d, int oy, int om, int od, int expected) =>
        Assert.Equal(expected, NutritionCalculationService.AgeOn(new DateOnly(y, m, d), new DateOnly(oy, om, od)));
}

public class NutritionCalculationServiceTests
{
    [Fact]
    public void ValidProfile_ReceivesTarget_WithGradualDeficit()
    {
        var r = Calc(Adult());

        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus);
        Assert.NotNull(r.Target);
        Assert.Equal(1780, r.Estimates!.BmrKcal);
        Assert.Equal(2759, r.Estimates.TdeeKcal); // 1780 x 1.55
        // deficit = min(20% of TDEE, 500) = 500 (20% is 551.8) -> 2259 -> rounded to 10
        Assert.Equal(2260, r.Target!.DailyCalories);
        Assert.Contains(r.Explanation, e => e.Code == "goal_gradual_deficit");
    }

    [Fact]
    public void Deficit_IsCappedAtConfiguredMaximum()
    {
        var r = Calc(Adult(weightKg: 130, heightCm: 195, activity: ActivityLevel.VeryActive));
        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus);
        var deficit = r.Estimates!.TdeeKcal - r.Target!.DailyCalories;
        Assert.InRange(deficit, 495, 505); // 500 cap, +/- rounding
    }

    [Fact]
    public void DeficitParameters_AreConfigurable()
    {
        var rules = new NutritionRuleSet { WeightLossDeficitFraction = 0.10, MaximumWeightLossDeficitKcal = 250 };
        var r = Calc(Adult(), rules: rules);
        Assert.Equal(2510, r.Target!.DailyCalories); // 2759 - 250 = 2509 -> 2510
    }

    [Fact]
    public void Target_NeverBelowProfileFloorOrBmr()
    {
        // BMR 1007.75, TDEE 1209 (sedentary); 15% deficit would give ~1028.
        var r = Calc(Adult(age: 60, heightCm: 155, weightKg: 50, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary));
        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus);
        Assert.Equal(1200, r.Target!.DailyCalories);
        Assert.True(r.Target.MinimumCaloriesInRange >= 1200);
        Assert.Contains(r.Explanation, e => e.Code == "safety_floor_applied");
    }

    [Fact]
    public void MaleFloor_IsApplied()
    {
        var rules = new NutritionRuleSet { WeightLossDeficitFraction = 0.5, MaximumWeightLossDeficitKcal = 2000 };
        var r = Calc(Adult(), rules: rules);
        Assert.Equal(1780, r.Target!.DailyCalories); // floor = max(1500, BMR 1780)
    }

    [Fact]
    public void WhenMaintenanceIsAtOrBelowFloor_NoDeficitIsApplied()
    {
        // BMR 937.75, sedentary TDEE 1125 <= 1200 floor
        var r = Calc(Adult(age: 70, heightCm: 155, weightKg: 48, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary));
        Assert.Equal(SafetyStatus.Approved, r.SafetyStatus);
        Assert.Equal(1130, r.Target!.DailyCalories);
        Assert.Contains(r.Explanation, e => e.Code == "no_safe_deficit_available");
        Assert.True(r.Target.MaximumCaloriesInRange <= 1130);
    }

    [Theory]
    [InlineData(PrimaryGoal.MaintainWeight)]
    [InlineData(PrimaryGoal.ImproveEatingHabits)]
    public void MaintenanceGoals_TargetIsTdee(PrimaryGoal goal)
    {
        var r = Calc(Adult(goal: goal));
        Assert.Equal(2760, r.Target!.DailyCalories);
    }

    [Fact]
    public void GainGoal_AddsCappedSurplus()
    {
        var r = Calc(Adult(goal: PrimaryGoal.GainWeight, targetWeightKg: 85));
        Assert.Equal(3030, r.Target!.DailyCalories); // 2759 + min(275.9, 300) = 3034.9
    }

    [Fact]
    public void Range_ContainsTarget_AndIsCappedAtMaintenanceForWeightLoss()
    {
        var rules = new NutritionRuleSet { RangeFractionAboveTarget = 0.5 };
        var r = Calc(Adult(), rules: rules);
        var t = r.Target!;
        Assert.True(t.MinimumCaloriesInRange <= t.DailyCalories && t.DailyCalories <= t.MaximumCaloriesInRange);
        Assert.Equal(2760, t.MaximumCaloriesInRange); // capped at TDEE, not 3525
        Assert.Contains(r.Explanation, e => e.Code == "range_is_flexibility_not_goal");
    }

    [Fact]
    public void Range_DefaultIsFivePercentEachSide()
    {
        var t = Calc(Adult()).Target!;
        Assert.Equal(2150, t.MinimumCaloriesInRange);
        Assert.Equal(2370, t.MaximumCaloriesInRange);
    }

    [Theory]
    [InlineData(300, 2560)]
    [InlineData(1000, 2560)]   // clamped to +300
    [InlineData(-100, 2160)]
    public void AcceptedReviewAdjustment_IsAppliedAndBounded(int adjustment, int expected) =>
        Assert.Equal(expected, Calc(Adult(), adjustment).Target!.DailyCalories);

    [Fact]
    public void NegativeReviewAdjustment_CannotBreakFloor()
    {
        var r = Calc(Adult(age: 60, heightCm: 155, weightKg: 50, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary), adjustment: -300);
        Assert.Equal(1200, r.Target!.DailyCalories);
    }

    [Fact]
    public void Result_StoresVersionTimestampAndInputs()
    {
        var profile = Adult();
        var r = Calc(profile, 50);
        Assert.Equal(NutritionCalculationService.CalculationVersion, r.CalculationVersion);
        Assert.Equal(new NutritionRuleSet().Version, r.RuleSetVersion);
        Assert.Equal(Now, r.CalculatedAt);
        Assert.Same(profile, r.Inputs.Profile);
        Assert.Equal(50, r.Inputs.AcceptedReviewAdjustmentKcal);
        Assert.False(r.RuleSetClinicallyReviewed);
        Assert.Contains(r.Explanation, e => e.Code == "rules_pending_clinical_review");
    }

    [Fact]
    public void BmrIsExplainedAsEstimate_NotAsIntakeTarget()
    {
        var r = Calc(Adult());
        var bmrText = ExplanationText.Render(r.Explanation.Single(e => e.Code == "bmr_estimate"), "en");
        Assert.Contains("not an eating target", bmrText);
        Assert.NotEqual(r.Estimates!.BmrKcal, r.Target!.DailyCalories);
    }
}

public class SafetyRuleTests
{
    [Fact]
    public void Under18_ReceivesNoTarget_AndReferral()
    {
        var profile = Adult() with { DateOfBirth = Today.AddYears(-18).AddDays(1) }; // 17, turns 18 tomorrow
        var r = Calc(profile);
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
        Assert.Null(r.Target);
        Assert.Null(r.Estimates);
        Assert.Contains(r.Explanation, e => e.Code == "referral_under_minimum_age");
    }

    [Fact]
    public void Exactly18_IsEligible() =>
        Assert.Equal(SafetyStatus.Approved, Calc(Adult() with { DateOfBirth = Today.AddYears(-18) }).SafetyStatus);

    [Theory]
    [InlineData(PrimaryGoal.LoseWeight)]
    [InlineData(PrimaryGoal.MaintainWeight)]
    public void Under18_NoTargetForAnyGoal(PrimaryGoal goal) =>
        Assert.Null(Calc(Adult(age: 15, goal: goal)).Target);

    [Theory]
    [InlineData(SafetyFlag.Pregnant)]
    [InlineData(SafetyFlag.Breastfeeding)]
    [InlineData(SafetyFlag.EatingDisorderHistory)]
    [InlineData(SafetyFlag.DiabetesOnGlucoseLoweringMedication)]
    [InlineData(SafetyFlag.ChronicKidneyDisease)]
    [InlineData(SafetyFlag.RecentBariatricSurgery)]
    [InlineData(SafetyFlag.OtherConditionRequiringIndividualCare)]
    public void EachReferralFlag_BlocksTarget(SafetyFlag flag)
    {
        var r = Calc(Adult(profile: PhysiologicalCalculationProfile.Female, flags: flag));
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
        Assert.Null(r.Target);
        Assert.Null(r.Estimates);
        Assert.Contains(r.Explanation, e => e.Code == "referral_general_guidance");
        Assert.All(r.Explanation, e => Assert.True(ExplanationText.HasTemplate(e.Code), e.Code));
    }

    [Fact]
    public void ReferralFlags_BlockEvenMaintenanceTargets() =>
        Assert.Null(Calc(Adult(goal: PrimaryGoal.MaintainWeight, flags: SafetyFlag.Pregnant)).Target);

    [Fact]
    public void ReferralFlagList_IsConfigurable()
    {
        var rules = new NutritionRuleSet { ReferralFlags = [SafetyFlag.Pregnant] };
        Assert.Equal(SafetyStatus.Approved, Calc(Adult(flags: SafetyFlag.ChronicKidneyDisease), rules: rules).SafetyStatus);
    }

    [Fact]
    public void QuestionnaireNotCompleted_IsInsufficientData_NotSafe()
    {
        var r = Calc(Adult() with { SafetyQuestionnaireCompleted = false });
        Assert.Equal(SafetyStatus.InsufficientData, r.SafetyStatus);
        Assert.Contains("safetyQuestionnaire", r.MissingFields);
        Assert.Null(r.Target);
    }

    [Theory]
    [InlineData(18.4, SafetyStatus.ReferralRecommended)]
    [InlineData(18.5, SafetyStatus.Approved)]
    public void LowBmi_BlocksWeightLoss_AtBoundary(double bmi, SafetyStatus expected)
    {
        var weight = bmi * 1.7 * 1.7 + 0.0001;
        Assert.Equal(expected, Calc(Adult(heightCm: 170, weightKg: weight, profile: PhysiologicalCalculationProfile.Female)).SafetyStatus);
    }

    [Fact]
    public void LowBmi_StillAllowsMaintenance() =>
        Assert.Equal(SafetyStatus.Approved, Calc(Adult(heightCm: 170, weightKg: 50, goal: PrimaryGoal.MaintainWeight)).SafetyStatus);

    [Fact]
    public void TargetWeightBelowHealthyBmi_BlocksWeightLoss()
    {
        var r = Calc(Adult(heightCm: 170, weightKg: 65, targetWeightKg: 52)); // BMI 18.0
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
        Assert.Contains(r.Explanation, e => e.Code == "referral_target_weight_below_healthy_range");
    }

    [Theory]
    [InlineData(80, SafetyStatus.Approved)]
    [InlineData(81, SafetyStatus.ReferralRecommended)]
    public void OlderAdults_WeightLossBoundary(int age, SafetyStatus expected) =>
        Assert.Equal(expected, Calc(Adult(age: age)).SafetyStatus);

    [Fact]
    public void SafetyRulesRunBeforeMissingDataChecks()
    {
        // Pregnant with missing height: the referral is the more important message.
        var r = Calc(Adult(profile: PhysiologicalCalculationProfile.Female, flags: SafetyFlag.Pregnant) with { HeightCm = null });
        Assert.Equal(SafetyStatus.ReferralRecommended, r.SafetyStatus);
    }
}

public class MissingAndInvalidDataTests
{
    [Fact]
    public void MissingPhysiologicalProfile_DoesNotGuess()
    {
        var r = Calc(Adult(profile: null));
        Assert.Equal(SafetyStatus.InsufficientData, r.SafetyStatus);
        Assert.Null(r.Target);
        Assert.Null(r.Estimates);
        Assert.Contains("physiologicalCalculationProfile", r.MissingFields);
        Assert.Contains(r.Explanation, e => e.Code == "non_calorie_guidance");
    }

    [Fact]
    public void MissingFields_AreAllReported()
    {
        var r = Calc(Adult() with { HeightCm = null, WeightKg = null, DateOfBirth = null, ActivityLevel = null, PrimaryGoal = null });
        Assert.Equal(SafetyStatus.InsufficientData, r.SafetyStatus);
        Assert.Equal(["dateOfBirth", "height", "currentWeight", "activityLevel", "primaryGoal"], r.MissingFields);
    }

    [Fact]
    public void MissingFields_AreNamedAsOnTheForm_NeverAsCodes()
    {
        var r = Calc(Adult(profile: null) with { HeightCm = null, DateOfBirth = null, PrimaryGoal = null });
        var en = ExplanationText.RenderAll(r.Explanation, "en");
        var pt = ExplanationText.RenderAll(r.Explanation, "pt-BR");
        Assert.Contains("To estimate your energy needs, Luma still needs your date of birth, height and main goal.", en);
        Assert.Contains("Para estimar suas necessidades de energia, a Luma ainda precisa de: data de nascimento, altura e objetivo principal.", pt);
        foreach (var line in en.Concat(pt))
        {
            Assert.DoesNotContain("dateOfBirth", line);
            Assert.DoesNotContain("physiologicalCalculationProfile", line);
            Assert.DoesNotContain("primaryGoal", line);
        }
    }

    [Fact]
    public void OnlyTheOptionalProfileMissing_IsExplainedButNotListedAsMissing()
    {
        var r = Calc(Adult(profile: null));
        Assert.Contains("physiologicalCalculationProfile", r.MissingFields);
        Assert.DoesNotContain(r.Explanation, e => e.Code == "insufficient_data_for_energy_estimate");
        Assert.Contains(r.Explanation, e => e.Code == "physiological_profile_needed_for_equation");
    }

    [Fact]
    public void OneMissingField_HasNoListJoin()
    {
        var r = Calc(Adult() with { ActivityLevel = null });
        Assert.Contains("To estimate your energy needs, Luma still needs your activity level.", ExplanationText.RenderAll(r.Explanation, "en"));
    }

    [Theory]
    [InlineData(119.9, 70)]
    [InlineData(230.1, 70)]
    [InlineData(170, 29.9)]
    [InlineData(170, 300.1)]
    public void OutOfRangeMeasurements_AreInvalid(double height, double weight)
    {
        var r = Calc(Adult(heightCm: height, weightKg: weight));
        Assert.Equal(SafetyStatus.InvalidInput, r.SafetyStatus);
        Assert.Null(r.Target);
    }

    [Theory]
    [InlineData(120, 30)]
    [InlineData(230, 300)]
    public void BoundaryMeasurements_AreAccepted(double height, double weight) =>
        Assert.NotEqual(SafetyStatus.InvalidInput, Calc(Adult(heightCm: height, weightKg: weight, goal: PrimaryGoal.MaintainWeight)).SafetyStatus);

    [Fact]
    public void FutureDateOfBirth_IsInvalid() =>
        Assert.Contains(Calc(Adult() with { DateOfBirth = Today.AddDays(1) }).ValidationErrors, e => e.Code == "in_future");

    [Fact]
    public void TargetWeightNotBelowCurrent_ForWeightLoss_IsInvalid() =>
        Assert.Contains(Calc(Adult(targetWeightKg: 80)).ValidationErrors, e => e.Code == "not_below_current_for_weight_loss");

    [Fact]
    public void TargetWeightNotAboveCurrent_ForWeightGain_IsInvalid() =>
        Assert.Contains(Calc(Adult(goal: PrimaryGoal.GainWeight, targetWeightKg: 75)).ValidationErrors, e => e.Code == "not_above_current_for_weight_gain");
}

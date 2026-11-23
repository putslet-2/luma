using Luma.Nutrition;
using NSubstitute;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

public class WeeklyProgressReviewServiceTests
{
    private static readonly DateOnly ReviewDate = Today;

    private static WeeklyProgressReviewService Service(INutritionCalculationService? calc = null, WeeklyReviewRules? rules = null) =>
        new(calc ?? TestData.Service(), new NutritionRuleSet(), rules ?? new WeeklyReviewRules());

    /// <summary>Daily weigh-ins and complete diary days for the last <paramref name="days"/> days.</summary>
    private static WeeklyReviewRequest Request(NutritionProfile profile, double startKg, double kgPerWeek, int days = 28,
        int diaryDaysPerWeek = 7, int adjustment = 0, int? wellbeing = null, DateOnly? effectiveSince = null)
    {
        var start = ReviewDate.AddDays(-days + 1);
        var weights = Enumerable.Range(0, days).Select(i => new WeightRecord(start.AddDays(i), startKg + (kgPerWeek / 7 * i))).ToList();
        var diary = Enumerable.Range(0, days).Where(i => i % 7 < diaryDaysPerWeek)
            .Select(i => new DiaryDayRecord(start.AddDays(i), 3, 2300, true)).ToList();
        var wb = wellbeing is { } v ? Enumerable.Range(0, days).Select(i => new WellbeingRecord(start.AddDays(i), v, v, v)).ToList() : [];
        return new WeeklyReviewRequest
        {
            ReviewDate = ReviewDate,
            CurrentCalculation = new NutritionCalculationRequest { Profile = profile, AcceptedReviewAdjustmentKcal = adjustment },
            TargetEffectiveSince = effectiveSince ?? ReviewDate.AddDays(-60),
            Weights = weights,
            DiaryDays = diary,
            Wellbeing = wb,
        };
    }

    [Fact]
    public void Plateau_WithConsistentData_ProposesSmallDecrease_RequiringConfirmation()
    {
        var r = Service().Review(Request(Adult(), 80, 0));
        Assert.Equal(WeeklyReviewStatus.AdjustmentProposed, r.Status);
        Assert.True(r.RequiresUserConfirmation);
        Assert.Equal(-100, r.Proposal!.DeltaKcal);
        Assert.Equal(-100, r.Proposal.NewAcceptedAdjustmentKcal);
        Assert.Equal(2160, r.Proposal.ProposedTarget.DailyCalories);
        Assert.Equal(4, r.ConsistentWeeks);
    }

    [Fact]
    public void OnTrack_NoChange()
    {
        var r = Service().Review(Request(Adult(), 80, -0.4));
        Assert.Equal(WeeklyReviewStatus.NoChangeRecommended, r.Status);
        Assert.Null(r.Proposal);
        Assert.InRange(r.TrendKgPerWeek!.Value, -0.41, -0.39);
    }

    [Fact]
    public void LosingTooFast_ProposesIncrease()
    {
        var r = Service().Review(Request(Adult(), 82, -1.2));
        Assert.Equal(WeeklyReviewStatus.AdjustmentProposed, r.Status);
        Assert.Equal(100, r.Proposal!.DeltaKcal);
        Assert.Equal("review_losing_faster_than_intended", r.Proposal.ReasonCode);
    }

    [Fact]
    public void SingleWeighIn_DoesNotTriggerChange()
    {
        // Steady on-track trend, then one unusual low reading today.
        var req = Request(Adult(), 80, -0.4);
        req = req with { Weights = [.. req.Weights.Where(w => w.Date != ReviewDate), new WeightRecord(ReviewDate, 74)] };
        var r = Service().Review(req);
        Assert.Equal(WeeklyReviewStatus.NoChangeRecommended, r.Status);
        Assert.Contains("unreliable_weigh_ins_excluded", r.DataIssues);
    }

    [Fact]
    public void OneWeekOfLargeChange_IsNotEnough()
    {
        var r = Service().Review(Request(Adult(), 80, 1.5, days: 7));
        Assert.Equal(WeeklyReviewStatus.InsufficientData, r.Status);
        Assert.Null(r.Proposal);
    }

    [Theory]
    [InlineData(14, WeeklyReviewStatus.InsufficientData)]
    [InlineData(21, WeeklyReviewStatus.AdjustmentProposed)]
    public void MinimumConsistentWeeks_Boundary(int days, WeeklyReviewStatus expected) =>
        Assert.Equal(expected, Service().Review(Request(Adult(), 80, 0, days: days)).Status);

    [Fact]
    public void MinimumWeeks_IsConfigurable()
    {
        var r = Service(rules: new WeeklyReviewRules { MinimumConsistentWeeks = 2 }).Review(Request(Adult(), 80, 0, days: 14));
        Assert.Equal(WeeklyReviewStatus.AdjustmentProposed, r.Status);
    }

    [Fact]
    public void IncompleteDiary_IsInsufficientData()
    {
        var r = Service().Review(Request(Adult(), 80, 0, diaryDaysPerWeek: 3));
        Assert.Equal(WeeklyReviewStatus.InsufficientData, r.Status);
        Assert.Contains("incomplete_food_diary", r.DataIssues);
    }

    [Fact]
    public void DataBeforeCurrentTarget_IsIgnored()
    {
        var r = Service().Review(Request(Adult(), 80, 0, effectiveSince: ReviewDate.AddDays(-10)));
        Assert.Equal(WeeklyReviewStatus.InsufficientData, r.Status);
    }

    [Fact]
    public void LowWellbeing_BlocksReduction()
    {
        var r = Service().Review(Request(Adult(), 80, 0, wellbeing: 2));
        Assert.Equal(WeeklyReviewStatus.NoChangeRecommended, r.Status);
        Assert.Contains(r.Explanation, e => e.Code == "review_low_wellbeing_no_reduction");
    }

    [Fact]
    public void LowWellbeing_StillAllowsIncreaseWhenLosingTooFast() =>
        Assert.Equal(100, Service().Review(Request(Adult(), 82, -1.2, wellbeing: 1)).Proposal!.DeltaKcal);

    [Fact]
    public void ProposalBelowFloor_IsBlocked()
    {
        var atFloor = Adult(age: 60, heightCm: 155, weightKg: 50, profile: PhysiologicalCalculationProfile.Female, activity: ActivityLevel.Sedentary);
        var r = Service().Review(Request(atFloor, 50, 0));
        Assert.Equal(WeeklyReviewStatus.NoChangeRecommended, r.Status);
        Assert.Contains(r.Explanation, e => e.Code == "review_adjustment_blocked_by_safety");
    }

    [Fact]
    public void CumulativeAdjustmentLimit_IsRespected()
    {
        var r = Service().Review(Request(Adult(), 80, 0, adjustment: -300));
        Assert.Equal(WeeklyReviewStatus.NoChangeRecommended, r.Status);
        Assert.Null(r.Proposal);
    }

    [Fact]
    public void ReferralProfile_GetsNoProposal()
    {
        var r = Service().Review(Request(Adult(flags: SafetyFlag.EatingDisorderHistory), 80, 0));
        Assert.Equal(WeeklyReviewStatus.NotAvailable, r.Status);
        Assert.Null(r.Proposal);
    }

    [Fact]
    public void TargetWeightReached_SuggestsGoalReview_NotCalorieChange()
    {
        var r = Service().Review(Request(Adult(targetWeightKg: 79), 79.5, -0.4));
        Assert.Equal(WeeklyReviewStatus.GoalReviewSuggested, r.Status);
        Assert.Null(r.Proposal);
    }

    [Theory]
    [InlineData(0.5, -100)]
    [InlineData(-0.5, 100)]
    [InlineData(0.1, 0)]
    public void Maintenance_DriftCorrection(double kgPerWeek, int expectedDelta)
    {
        var r = Service().Review(Request(Adult(goal: PrimaryGoal.MaintainWeight), 80, kgPerWeek));
        Assert.Equal(expectedDelta, r.Proposal?.DeltaKcal ?? 0);
    }

    [Fact]
    public void Proposal_IsValidatedByCalculationEngine()
    {
        var real = TestData.Service();
        var calc = Substitute.For<INutritionCalculationService>();
        calc.Calculate(Arg.Any<NutritionCalculationRequest>()).Returns(ci => real.Calculate(ci.Arg<NutritionCalculationRequest>()));

        Service(calc).Review(Request(Adult(), 80, 0));

        calc.Received(1).Calculate(Arg.Is<NutritionCalculationRequest>(r => r.AcceptedReviewAdjustmentKcal == 0));
        calc.Received(1).Calculate(Arg.Is<NutritionCalculationRequest>(r => r.AcceptedReviewAdjustmentKcal == -100));
    }

    [Fact]
    public void EngineRejectingProposal_MeansNoProposal()
    {
        var real = TestData.Service();
        var calc = Substitute.For<INutritionCalculationService>();
        calc.Calculate(Arg.Any<NutritionCalculationRequest>()).Returns(ci =>
        {
            var req = ci.Arg<NutritionCalculationRequest>();
            var result = real.Calculate(req);
            return req.AcceptedReviewAdjustmentKcal == 0 ? result : result with { SafetyStatus = SafetyStatus.ReferralRecommended, Target = null };
        });

        var r = Service(calc).Review(Request(Adult(), 80, 0));
        Assert.Null(r.Proposal);
        Assert.Contains(r.Explanation, e => e.Code == "review_adjustment_blocked_by_safety");
    }

    [Fact]
    public void AllReviewExplanationCodes_HaveTranslations()
    {
        var requests = new[]
        {
            Request(Adult(), 80, 0), Request(Adult(), 80, -0.4), Request(Adult(), 82, -1.2), Request(Adult(), 80, 0, days: 7),
            Request(Adult(), 80, 0, wellbeing: 2), Request(Adult(flags: SafetyFlag.Pregnant), 80, 0), Request(Adult(targetWeightKg: 79), 79.5, -0.4),
            Request(Adult(goal: PrimaryGoal.MaintainWeight), 80, 0.5), Request(Adult(), 80, 0, adjustment: -300),
        };
        foreach (var e in requests.SelectMany(q => Service().Review(q).Explanation))
        {
            Assert.True(ExplanationText.HasTemplate(e.Code), e.Code);
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(e, "pt-BR"));
        }
    }

    [Fact]
    public void FewerWeighInDaysThanRequired_NeverProducesATrend()
    {
        var req = Request(Adult(), 80, 0);
        var sparse = req with { Weights = req.Weights.Where((_, i) => i % 9 == 0).ToList() }; // 4 weigh-ins over 28 days
        var rules = new WeeklyReviewRules { MinimumWeighInDaysForTrend = 5, MinimumWeighInsPerWeek = 1 };
        var r = Service(rules: rules).Review(sparse);
        Assert.Null(r.TrendKgPerWeek);
        Assert.Null(r.Proposal);
        Assert.False(r.RequiresUserConfirmation);
    }

    [Fact]
    public void Proposal_IsRevalidatedByTheMacroEngine()
    {
        var r = Service().Review(Request(Adult(), 80, 0));
        var proposed = r.Proposal!.ProposedTarget;
        Assert.Equal(176, proposed.ProteinGrams); // 2.2 g/kg x 80 kg: protein follows reference weight, not calories
        Assert.Equal(25, proposed.FibreGrams);
        Assert.InRange(MacroCalculator.MacroEnergyKcal(proposed.ProteinGrams, proposed.CarbohydrateGrams, proposed.FatGrams),
            proposed.DailyCalories - 2, proposed.DailyCalories + 2);
    }
}

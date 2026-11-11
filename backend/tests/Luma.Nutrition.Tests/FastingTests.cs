using Luma.Nutrition;
using Luma.Nutrition.Fasting;
using static Luma.Nutrition.Tests.TestData;

namespace Luma.Nutrition.Tests;

public class FastingSafetyTests
{
    private static readonly FastingRules Rules = new();

    private static FastingEligibility E(NutritionProfile p) => FastingSafety.Evaluate(p, Rules, Today);

    [Fact]
    public void HealthyAdult_IsEligible_UpTo16Hours()
    {
        var e = E(Adult(goal: PrimaryGoal.MaintainWeight));
        Assert.Equal(FastingEligibilityStatus.Eligible, e.Status);
        Assert.Equal([FastingProtocol.TwelveTwelve, FastingProtocol.FourteenTen, FastingProtocol.SixteenEight], FastingSafety.AllowedProtocols(e, Rules));
        Assert.Contains(e.Explanation, x => x.Code == "fasting_eligible_info");
    }

    [Theory]
    [InlineData(SafetyFlag.Pregnant)]
    [InlineData(SafetyFlag.Breastfeeding)]
    [InlineData(SafetyFlag.EatingDisorderHistory)]
    [InlineData(SafetyFlag.DiabetesOnGlucoseLoweringMedication)]
    [InlineData(SafetyFlag.ChronicKidneyDisease)]
    [InlineData(SafetyFlag.RecentBariatricSurgery)]
    [InlineData(SafetyFlag.OtherConditionRequiringIndividualCare)]
    public void SafetyFlags_BlockFasting(SafetyFlag flag)
    {
        var e = E(Adult(profile: PhysiologicalCalculationProfile.Female, flags: flag));
        Assert.Equal(FastingEligibilityStatus.NotRecommended, e.Status);
        Assert.Empty(FastingSafety.AllowedProtocols(e, Rules));
        Assert.Contains(e.Explanation, x => x.Code == "fasting_professional_guidance");
        Assert.All(e.Explanation, x => Assert.True(ExplanationText.HasTemplate(x.Code), x.Code));
    }

    [Theory]
    [InlineData(17, FastingEligibilityStatus.NotRecommended)]
    [InlineData(18, FastingEligibilityStatus.Eligible)]
    [InlineData(80, FastingEligibilityStatus.Eligible)]
    [InlineData(81, FastingEligibilityStatus.NotRecommended)]
    public void AgeBoundaries(int age, FastingEligibilityStatus expected) => Assert.Equal(expected, E(Adult(age: age)).Status);

    [Theory]
    [InlineData(18.4, FastingEligibilityStatus.NotRecommended)]
    [InlineData(18.5, FastingEligibilityStatus.Eligible)]
    public void LowBmi_Blocks(double bmi, FastingEligibilityStatus expected) =>
        Assert.Equal(expected, E(Adult(heightCm: 170, weightKg: bmi * 1.7 * 1.7 + 0.0001)).Status);

    [Fact]
    public void UnansweredQuestionnaire_IsNotTreatedAsSafe()
    {
        var e = E(Adult() with { SafetyQuestionnaireCompleted = false });
        Assert.Equal(FastingEligibilityStatus.InsufficientData, e.Status);
        Assert.Empty(FastingSafety.AllowedProtocols(e, Rules));
    }

    [Fact]
    public void MissingDateOfBirth_IsInsufficientData() =>
        Assert.Equal(FastingEligibilityStatus.InsufficientData, E(Adult() with { DateOfBirth = null }).Status);

    [Fact]
    public void MaximumHours_IsConfigurable()
    {
        var rules = new FastingRules { MaximumFastingHours = 12 };
        var e = FastingSafety.Evaluate(Adult(), rules, Today);
        Assert.Equal([FastingProtocol.TwelveTwelve], FastingSafety.AllowedProtocols(e, rules));
    }

    [Fact]
    public void AllExplanations_HavePortuguese()
    {
        foreach (var p in new[] { Adult(), Adult(age: 15), Adult(age: 85), Adult(flags: SafetyFlag.Pregnant), Adult(heightCm: 170, weightKg: 50) })
        foreach (var x in E(p).Explanation)
        {
            Assert.True(ExplanationText.HasTemplate(x.Code), x.Code);
            Assert.DoesNotMatch(@"\{\w+\}", ExplanationText.Render(x, "pt-BR"));
        }
    }
}

public class FastingClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 11, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NotStarted_IsInactive() => Assert.False(FastingClock.Status(null, 16, Start).Active);

    [Fact]
    public void HalfWay()
    {
        var s = FastingClock.Status(Start, 16, Start.AddHours(8));
        Assert.True(s.Active);
        Assert.Equal(8, s.ElapsedHours);
        Assert.Equal(8, s.RemainingHours);
        Assert.Equal(50, s.ProgressPercent);
        Assert.False(s.TargetReached);
        Assert.Equal(Start.AddHours(16), s.TargetEndAt);
    }

    [Fact]
    public void PastTarget_CapsProgressAt100()
    {
        var s = FastingClock.Status(Start, 14, Start.AddHours(15));
        Assert.True(s.TargetReached);
        Assert.Equal(0, s.RemainingHours);
        Assert.Equal(100, s.ProgressPercent);
    }

    [Fact]
    public void StartInTheFuture_IsInactive() => Assert.False(FastingClock.Status(Start, 16, Start.AddHours(-1)).Active);
}

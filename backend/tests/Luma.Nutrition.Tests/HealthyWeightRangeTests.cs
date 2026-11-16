using Luma.Nutrition;

namespace Luma.Nutrition.Tests;

public class HealthyWeightRangeTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);
    private static readonly NutritionRuleSet Rules = new();

    [Fact]
    public void Adult_UsesBmi18_5To24_9_RoundedInwards()
    {
        var r = HealthyWeightRanges.For(168, new DateOnly(1990, 5, 13), Today, Rules)!;
        Assert.False(r.OlderAdult);
        Assert.Equal((18.5, 24.9), (r.MinimumBmi, r.MaximumBmi));
        Assert.Equal((53, 70), (r.MinimumKg, r.MaximumKg)); // 52.2–70.3 kg at 1.68 m
        Assert.Equal((116, 154), (r.MinimumLb, r.MaximumLb)); // 115.1–154.9 lb
    }

    [Fact]
    public void From60_UsesTheOlderAdultBand()
    {
        var sixtyToday = HealthyWeightRanges.For(168, new DateOnly(1966, 11, 13), Today, Rules)!;
        Assert.True(sixtyToday.OlderAdult);
        Assert.Equal((22, 27), (sixtyToday.MinimumBmi, sixtyToday.MaximumBmi));
        Assert.Equal((63, 76), (sixtyToday.MinimumKg, sixtyToday.MaximumKg)); // 62.1–76.2 kg

        var sixtyTomorrow = HealthyWeightRanges.For(168, new DateOnly(1966, 11, 14), Today, Rules)!;
        Assert.False(sixtyTomorrow.OlderAdult); // still 59
    }

    [Theory]
    [InlineData(2009, 11, 14, 168)] // 16, not yet 17: adult ranges don't apply
    [InlineData(2008, 11, 14, 168)] // 17
    [InlineData(1990, 5, 13, 110)]  // implausible height
    [InlineData(1990, 5, 13, 240)]
    public void NoRange_WhenAdultRangesDontApply(int y, int m, int d, double heightCm) =>
        Assert.Null(HealthyWeightRanges.For(heightCm, new DateOnly(y, m, d), Today, Rules));

    [Fact]
    public void Exactly18_GetsTheAdultBand() =>
        Assert.NotNull(HealthyWeightRanges.For(168, new DateOnly(2008, 11, 13), Today, Rules));

    [Fact]
    public void RangeFollowsConfiguredRules()
    {
        var custom = new NutritionRuleSet { OlderAdultFromAgeYears = 65 };
        Assert.False(HealthyWeightRanges.For(168, new DateOnly(1964, 1, 1), Today, custom)!.OlderAdult); // 62
    }
}

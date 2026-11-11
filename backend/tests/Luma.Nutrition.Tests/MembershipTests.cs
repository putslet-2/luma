using Luma.Nutrition;
using Luma.Nutrition.Membership;

namespace Luma.Nutrition.Tests;

public class MembershipRulesTests
{
    private static readonly MembershipRules Rules = new();

    [Theory]
    [InlineData("2026-11-09T00:00:00Z", "2026-11-09")] // Monday 00:00
    [InlineData("2026-11-11T15:00:00Z", "2026-11-09")] // Wednesday
    [InlineData("2026-11-15T23:59:59Z", "2026-11-09")] // Sunday night
    [InlineData("2026-11-16T00:00:00Z", "2026-11-16")] // next Monday
    public void Week_StartsMondayUtc(string now, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), UsageWeek.Start(DateTimeOffset.Parse(now)));

    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(2, 1, true)]
    [InlineData(3, 0, false)]
    [InlineData(9, 0, false)]
    public void FreePhotoAllowance(int used, int remaining, bool canUse)
    {
        var a = Allowances.For(MeteredFeature.PhotoAnalysis, MembershipPlan.Free, used, Rules, DateTimeOffset.Parse("2026-11-11T12:00:00Z"));
        Assert.Equal(3, a.Limit);
        Assert.Equal(remaining, a.Remaining);
        Assert.Equal(canUse, Allowances.CanUse(a));
        Assert.Equal(new DateOnly(2026, 11, 16), a.ResetsOn);
    }

    [Fact]
    public void Premium_IsUnlimited()
    {
        var a = Allowances.For(MeteredFeature.CoachMessage, MembershipPlan.Premium, 500, Rules, DateTimeOffset.UtcNow);
        Assert.Null(a.Limit);
        Assert.True(Allowances.CanUse(a));
    }

    [Fact]
    public void CoachAllowance_IsFive() => Assert.Equal(5, Rules.FreeAllowance(MeteredFeature.CoachMessage));

    [Theory]
    [InlineData(MembershipPlan.Free, SafetyStatus.Approved, true)]
    [InlineData(MembershipPlan.Free, null, true)]
    [InlineData(MembershipPlan.Free, SafetyStatus.ReferralRecommended, false)] // e.g. eating-disorder history: no food ads
    [InlineData(MembershipPlan.Premium, SafetyStatus.Approved, false)]
    public void Ads(MembershipPlan plan, SafetyStatus? status, bool expected) => Assert.Equal(expected, AdPolicy.ShowAds(plan, status));
}

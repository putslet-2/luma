using Luma.Nutrition;
using Luma.Nutrition.Membership;

namespace Luma.Nutrition.Tests;

public class AiUsagePolicyTests
{
    private static readonly MembershipRules Rules = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-11T15:00:00Z");

    private static AiUsageCounts Counts(int free = 0, int premiumToday = 0, int inFlight = 0, int network = 0) => new(free, premiumToday, inFlight, network);

    [Fact]
    public void Defaults_AreTwoLifetimeFreeInteractions()
    {
        Assert.Equal(2, Rules.FreeLifetimeInteractions);
        Assert.True(Rules.PremiumInteractionsPerDay > Rules.FreeLifetimeInteractions);
    }

    [Theory]
    [InlineData(0, 2, true)]
    [InlineData(1, 1, true)]
    [InlineData(2, 0, false)]
    [InlineData(7, 0, false)] // e.g. legacy usage above the limit never shows negative
    public void FreeQuota(int used, int remaining, bool available)
    {
        var q = AiUsagePolicy.Quota(MembershipPlan.Free, used, 0, Rules, Now);
        Assert.Equal(2, q.FreeLimit);
        Assert.Equal(used, q.UsedInteractions);
        Assert.Equal(remaining, q.RemainingInteractions);
        Assert.Equal(available, q.AiAvailable);
        Assert.True(q.UpgradeAvailable);
        Assert.Equal(100, q.FairUseLimit); // what Premium would include
        Assert.Null(q.FairUseUsed);
    }

    [Fact]
    public void PremiumQuota_KeepsUnusedFreeInteractions_AndShowsFairUse()
    {
        var q = AiUsagePolicy.Quota(MembershipPlan.Premium, 1, 40, Rules, Now);
        Assert.True(q.AiAvailable);
        Assert.False(q.UpgradeAvailable);
        Assert.Equal(1, q.RemainingInteractions);
        Assert.Equal(100, q.FairUseLimit);
        Assert.Equal(40, q.FairUseUsed);
        Assert.Equal(DateTimeOffset.Parse("2026-11-12T00:00:00Z"), q.FairUseResetsAt);
    }

    [Theory]
    [InlineData(0, AiDenial.None)]
    [InlineData(1, AiDenial.None)]
    [InlineData(2, AiDenial.QuotaExceeded)]
    [InlineData(3, AiDenial.QuotaExceeded)]
    public void Free_FirstAndSecondAllowed_ThirdBlocked(int used, AiDenial expected) =>
        Assert.Equal(expected, AiUsagePolicy.Check(MembershipPlan.Free, Counts(free: used), Rules));

    [Fact]
    public void Free_ReservationsInFlightCountAsUsed()
    {
        // One completed + one reserved = the pool is spoken for, so a concurrent third request is refused.
        Assert.Equal(AiDenial.QuotaExceeded, AiUsagePolicy.Check(MembershipPlan.Free, Counts(free: 2, inFlight: 1), Rules));
    }

    [Fact]
    public void Free_QuotaIsReportedBeforeOtherLimits() =>
        Assert.Equal(AiDenial.QuotaExceeded, AiUsagePolicy.Check(MembershipPlan.Free, Counts(free: 2, inFlight: 5, network: 999), Rules));

    [Fact]
    public void Premium_IgnoresTheFreePool() =>
        Assert.Equal(AiDenial.None, AiUsagePolicy.Check(MembershipPlan.Premium, Counts(free: 2, premiumToday: 10, network: 999), Rules));

    [Fact]
    public void Premium_FairUseCap() =>
        Assert.Equal(AiDenial.FairUseExceeded, AiUsagePolicy.Check(MembershipPlan.Premium, Counts(premiumToday: 100), Rules));

    [Theory]
    [InlineData(MembershipPlan.Free)]
    [InlineData(MembershipPlan.Premium)]
    public void TooManyRequestsInFlight(MembershipPlan plan) =>
        Assert.Equal(AiDenial.TooManyInFlight, AiUsagePolicy.Check(plan, Counts(inFlight: 2), Rules));

    [Fact]
    public void Free_NetworkCapAcrossAccounts()
    {
        Assert.Equal(AiDenial.None, AiUsagePolicy.Check(MembershipPlan.Free, Counts(network: 19), Rules));
        Assert.Equal(AiDenial.NetworkLimit, AiUsagePolicy.Check(MembershipPlan.Free, Counts(network: 20), Rules));
    }

    [Theory]
    [InlineData("2026-11-11T00:00:00Z", "2026-11-11T00:00:00Z")]
    [InlineData("2026-11-11T23:59:59Z", "2026-11-11T00:00:00Z")]
    [InlineData("2026-11-11T22:00:00-03:00", "2026-11-12T00:00:00Z")] // UTC day, not local
    public void FairUseDay_IsUtc(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), AiUsagePolicy.DayStart(DateTimeOffset.Parse(now)));

    [Fact]
    public void PremiumFeatures_OnlyForPremium()
    {
        Assert.True(AiUsagePolicy.HasPremiumFeatures(MembershipPlan.Premium));
        Assert.False(AiUsagePolicy.HasPremiumFeatures(MembershipPlan.Free));
    }

    [Theory]
    [InlineData(MembershipPlan.Free, SafetyStatus.Approved, true)]
    [InlineData(MembershipPlan.Free, null, true)]
    [InlineData(MembershipPlan.Free, SafetyStatus.ReferralRecommended, false)] // e.g. eating-disorder history: no food ads
    [InlineData(MembershipPlan.Premium, SafetyStatus.Approved, false)]
    public void Ads(MembershipPlan plan, SafetyStatus? status, bool expected) => Assert.Equal(expected, AdPolicy.ShowAds(plan, status));
}

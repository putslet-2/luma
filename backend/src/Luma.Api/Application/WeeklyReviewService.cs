using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record ReviewProposalResponse(int DeltaKcal, NutritionTargetValues ProposedTarget, string ReasonCode);

public sealed record WeeklyReviewResponse(
    Guid? Id, WeeklyReviewStatus Status, ReviewDecision? Decision, DateOnly PeriodStart, DateOnly PeriodEnd,
    IReadOnlyList<WeekSummary> Weeks, double? TrendKgPerWeek, int ConsistentWeeks, double DiaryCompleteness,
    IReadOnlyList<string> DataIssues, ReviewProposalResponse? Proposal, bool RequiresUserConfirmation,
    IReadOnlyList<string> Explanation, IReadOnlyList<string> ExplanationCodes, string ReviewVersion, string RuleSetVersion);

public sealed class WeeklyReviewService(
    LumaDbContext db, IWeeklyProgressReviewService reviewer, INutritionCalculationService engine,
    NutritionTargetService targets, WeeklyReviewRules rules, IAuditLog audit, TimeProvider clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>Computes a review from stored data without saving it (dashboard "weekly progress").</summary>
    public async Task<WeeklyReviewResult> ComputeAsync(Guid userId, CancellationToken ct)
    {
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(t => t.UserId == userId && t.IsCurrent, ct)
                     ?? throw new ApiException(404, "no_target");
        var request = await targets.CurrentRequestAsync(userId, ct);
        var from = Today.AddDays(-7 * rules.WindowWeeks);

        var weights = await db.WeightEntries.AsNoTracking().Where(w => w.UserId == userId && w.Date >= from)
            .Select(w => new WeightRecord(w.Date, w.WeightKg)).ToListAsync(ct);
        var mealDays = await db.Meals.AsNoTracking().Where(m => m.UserId == userId && m.Date >= from)
            .Select(m => new { m.Date, Count = m.Items.Count, Calories = m.Items.Sum(i => i.Calories) }).ToListAsync(ct);
        var complete = await db.DiaryDays.AsNoTracking().Where(d => d.UserId == userId && d.Date >= from && d.MarkedComplete)
            .Select(d => d.Date).ToListAsync(ct);
        var diary = mealDays.Where(m => m.Count > 0).GroupBy(m => m.Date)
            .Select(g => new DiaryDayRecord(g.Key, g.Count(), (int)Math.Round(g.Sum(x => x.Calories)), complete.Contains(g.Key)))
            .Concat(complete.Where(d => mealDays.All(m => m.Date != d || m.Count == 0)).Select(d => new DiaryDayRecord(d, 0, 0, true)))
            .ToList();
        var activity = await db.ActivityEntries.AsNoTracking().Where(a => a.UserId == userId && a.Date >= from)
            .Select(a => new ActivityRecord(a.Date, a.Minutes)).ToListAsync(ct);
        var wellbeing = await db.WellbeingEntries.AsNoTracking().Where(w => w.UserId == userId && w.Date >= from)
            .Select(w => new WellbeingRecord(w.Date, w.Energy, w.Hunger, w.Mood)).ToListAsync(ct);

        return reviewer.Review(new WeeklyReviewRequest
        {
            ReviewDate = Today,
            CurrentCalculation = request,
            TargetEffectiveSince = target.EffectiveFrom,
            Weights = weights,
            DiaryDays = diary,
            Activities = activity,
            Wellbeing = wellbeing,
        });
    }

    /// <summary>Returns this week's stored review, creating it if needed.</summary>
    public async Task<WeeklyReviewResponse> GetOrCreateAsync(Guid userId, string language, CancellationToken ct)
    {
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(t => t.UserId == userId && t.IsCurrent, ct)
                     ?? throw new ApiException(404, "no_target");
        var weekAgo = Today.AddDays(-6);
        var existing = await db.WeeklyReviews.Where(r => r.UserId == userId && r.TargetId == target.Id && r.PeriodEnd >= weekAgo &&
                                                         (r.Decision == ReviewDecision.Pending || r.Decision == ReviewDecision.NoActionNeeded))
            .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return ToResponse(existing, Json.Deserialize<WeeklyReviewResult>(existing.ResultJson), language);
        }

        var result = await ComputeAsync(userId, ct);
        foreach (var old in await db.WeeklyReviews.Where(r => r.UserId == userId && r.Decision == ReviewDecision.Pending).ToListAsync(ct))
        {
            old.Decision = ReviewDecision.Superseded;
        }

        var review = new WeeklyProgressReview
        {
            UserId = userId,
            TargetId = target.Id,
            PeriodStart = result.PeriodStart,
            PeriodEnd = result.PeriodEnd,
            Status = result.Status,
            Decision = result.Proposal is null ? ReviewDecision.NoActionNeeded : ReviewDecision.Pending,
            ProposedDeltaKcal = result.Proposal?.DeltaKcal,
            ProposedAdjustmentKcal = result.Proposal?.NewAcceptedAdjustmentKcal,
            ProposedDailyCalories = result.Proposal?.ProposedTarget.DailyCalories,
            ReviewVersion = result.ReviewVersion,
            RuleSetVersion = result.RuleSetVersion,
            ResultJson = Json.Serialize(result),
        };
        db.WeeklyReviews.Add(review);
        audit.Record(userId, "weekly_review.created", nameof(WeeklyProgressReview), review.Id);
        await db.SaveChangesAsync(ct);
        return ToResponse(review, result, language);
    }

    /// <summary>Applies a proposal only with the user's confirmation, after re-validating it.</summary>
    public async Task<TargetResponse> AcceptAsync(Guid userId, Guid reviewId, string language, CancellationToken ct)
    {
        var review = await db.WeeklyReviews.SingleOrDefaultAsync(r => r.Id == reviewId && r.UserId == userId, ct)
                     ?? throw new ApiException(404, "review_not_found");
        if (review.Decision != ReviewDecision.Pending || review.ProposedAdjustmentKcal is not { } adjustment)
            throw new ApiException(409, "review_not_pending");

        var current = await db.Targets.AsNoTracking().SingleOrDefaultAsync(t => t.UserId == userId && t.IsCurrent, ct);
        if (current?.Id != review.TargetId)
            throw new ApiException(409, "review_outdated");

        // Re-validate against today's profile and rules before changing anything.
        var request = await targets.CurrentRequestAsync(userId, ct);
        var check = engine.Calculate(request with { AcceptedReviewAdjustmentKcal = adjustment });
        if (check.SafetyStatus != SafetyStatus.Approved || check.Target?.DailyCalories != review.ProposedDailyCalories)
        {
            review.Decision = ReviewDecision.Superseded;
            await db.SaveChangesAsync(ct);
            throw new ApiException(409, "proposal_no_longer_valid");
        }

        review.Decision = ReviewDecision.Accepted;
        review.DecidedAt = clock.GetUtcNow();
        audit.Record(userId, "weekly_review.accepted", nameof(WeeklyProgressReview), review.Id);
        var (target, result) = await targets.RecalculateAsync(userId, CalculationTrigger.WeeklyReviewAccepted, adjustment, ct);
        return NutritionTargetService.ToResponse(target, result, language);
    }

    public async Task RejectAsync(Guid userId, Guid reviewId, CancellationToken ct)
    {
        var review = await db.WeeklyReviews.SingleOrDefaultAsync(r => r.Id == reviewId && r.UserId == userId, ct)
                     ?? throw new ApiException(404, "review_not_found");
        if (review.Decision != ReviewDecision.Pending) throw new ApiException(409, "review_not_pending");
        review.Decision = ReviewDecision.Rejected;
        review.DecidedAt = clock.GetUtcNow();
        audit.Record(userId, "weekly_review.rejected", nameof(WeeklyProgressReview), review.Id);
        await db.SaveChangesAsync(ct);
    }

    public static WeeklyReviewResponse ToResponse(WeeklyProgressReview? row, WeeklyReviewResult r, string language) => new(
        row?.Id, r.Status, row?.Decision, r.PeriodStart, r.PeriodEnd, r.Weeks, r.TrendKgPerWeek, r.ConsistentWeeks,
        r.DiaryCompleteness, r.DataIssues,
        r.Proposal is { } p ? new ReviewProposalResponse(p.DeltaKcal, p.ProposedTarget, p.ReasonCode) : null,
        r.Proposal is not null && (row is null || row.Decision == ReviewDecision.Pending),
        ExplanationText.RenderAll(r.Explanation, language), r.Explanation.Select(e => e.Code).ToList(),
        r.ReviewVersion, r.RuleSetVersion);
}

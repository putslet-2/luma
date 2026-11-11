using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Luma.Nutrition.Fasting;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record FastingPlanRequest(FastingProtocol Protocol, [RegularExpression(@"^([01]\d|2[0-3]):[0-5]\d$")] string EatingWindowStart);

public sealed record StartFastRequest
{
    /// <summary>Optional: when the fast actually began (e.g. after dinner), up to 16 hours ago. Defaults to now.</summary>
    public DateTimeOffset? StartedAt { get; init; }
}

public sealed record FastingPlanResponse(FastingProtocol Protocol, int FastingHours, int EatingHours, string EatingWindowStart, bool Active);

public sealed record FastingSessionResponse(Guid Id, DateTimeOffset StartedAt, int TargetHours, DateTimeOffset? EndedAt, FastEndReason? EndReason, double DurationHours);

public sealed record FastingOverview(
    FastingEligibilityStatus Eligibility,
    IReadOnlyList<string> Explanation,
    IReadOnlyList<FastingProtocol> AllowedProtocols,
    FastingPlanResponse? Plan,
    FastingStatus Current,
    Guid? CurrentSessionId,
    IReadOnlyList<FastingSessionResponse> Recent,
    string RulesVersion);

/// <summary>
/// Optional time-restricted eating. Eligibility is re-checked on every action (the profile can change), and a
/// fast is stopped automatically after the hard limit. Fasting never changes calorie targets.
/// </summary>
public sealed class FastingService(LumaDbContext db, FastingRules rules, IAuditLog audit, TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();

    private async Task<FastingEligibility> EligibilityAsync(Guid userId, CancellationToken ct)
    {
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct)
                      ?? throw new ApiException(404, "profile_not_found");
        return FastingSafety.Evaluate(NutritionTargetService.ToEngineProfile(profile), rules, DateOnly.FromDateTime(Now.UtcDateTime));
    }

    public async Task<FastingOverview> GetAsync(Guid userId, string language, CancellationToken ct)
    {
        var eligibility = await ReconcileAsync(userId, ct);
        var plan = await db.FastingPlans.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var active = await db.FastingSessions.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId && s.EndedAt == null, ct);
        var recent = await db.FastingSessions.AsNoTracking().Where(s => s.UserId == userId && s.EndedAt != null)
            .OrderByDescending(s => s.StartedAt).Take(14).ToListAsync(ct);
        return new FastingOverview(
            eligibility.Status,
            ExplanationText.RenderAll(eligibility.Explanation, language),
            FastingSafety.AllowedProtocols(eligibility, rules),
            plan is null ? null : ToResponse(plan),
            FastingClock.Status(active?.StartedAt, active?.TargetHours ?? 0, Now),
            active?.Id,
            recent.Select(ToResponse).ToList(),
            rules.Version);
    }

    public async Task<FastingPlanResponse> SavePlanAsync(Guid userId, FastingPlanRequest r, CancellationToken ct)
    {
        var eligibility = await EligibilityAsync(userId, ct);
        if (eligibility.Status != FastingEligibilityStatus.Eligible) throw new ApiException(403, "fasting_not_recommended");
        if (!FastingSafety.AllowedProtocols(eligibility, rules).Contains(r.Protocol)) throw new ApiException(400, "protocol_not_allowed");

        var plan = await db.FastingPlans.SingleOrDefaultAsync(p => p.UserId == userId, ct);
        if (plan is null)
        {
            plan = new FastingPlan { UserId = userId, RulesVersion = rules.Version };
            db.FastingPlans.Add(plan);
        }

        plan.Protocol = r.Protocol;
        plan.EatingWindowStart = TimeOnly.Parse(r.EatingWindowStart, System.Globalization.CultureInfo.InvariantCulture);
        plan.Active = true;
        plan.RulesVersion = rules.Version;
        audit.Record(userId, "fasting.plan_saved", nameof(FastingPlan), plan.Id);
        await db.SaveChangesAsync(ct);
        return ToResponse(plan);
    }

    public async Task StopPlanAsync(Guid userId, CancellationToken ct)
    {
        var plan = await db.FastingPlans.SingleOrDefaultAsync(p => p.UserId == userId, ct);
        if (plan is not null) plan.Active = false;
        await EndActiveAsync(userId, FastEndReason.EndedEarly, ct);
        audit.Record(userId, "fasting.plan_stopped");
        await db.SaveChangesAsync(ct);
    }

    public async Task<FastingSessionResponse> StartAsync(Guid userId, StartFastRequest r, CancellationToken ct)
    {
        var eligibility = await ReconcileAsync(userId, ct);
        if (eligibility.Status != FastingEligibilityStatus.Eligible) throw new ApiException(403, "fasting_not_recommended");
        var plan = await db.FastingPlans.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId && p.Active, ct)
                   ?? throw new ApiException(400, "no_fasting_plan");
        if (await db.FastingSessions.AnyAsync(s => s.UserId == userId && s.EndedAt == null, ct)) throw new ApiException(409, "fast_already_running");

        var hours = Math.Min(FastingRules.FastingHours(plan.Protocol), rules.MaximumFastingHours);
        var started = r.StartedAt ?? Now;
        if (started > Now.AddMinutes(1) || started < Now.AddHours(-hours)) throw new ApiException(400, "invalid_start_time");

        var session = new FastingSession { UserId = userId, StartedAt = started, TargetHours = hours };
        db.FastingSessions.Add(session);
        audit.Record(userId, "fasting.started", nameof(FastingSession), session.Id);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new ApiException(409, "fast_already_running"); // concurrent start
        }

        return ToResponse(session);
    }

    public async Task<FastingSessionResponse> EndAsync(Guid userId, CancellationToken ct)
    {
        var session = await db.FastingSessions.SingleOrDefaultAsync(s => s.UserId == userId && s.EndedAt == null, ct)
                      ?? throw new ApiException(404, "no_fast_running");
        session.EndedAt = Now;
        session.EndReason = (Now - session.StartedAt).TotalHours >= session.TargetHours ? FastEndReason.Completed : FastEndReason.EndedEarly;
        audit.Record(userId, "fasting.ended", nameof(FastingSession), session.Id);
        await db.SaveChangesAsync(ct);
        return ToResponse(session);
    }

    /// <summary>
    /// Applies safety on every visit: stops the plan and any running fast if the user is no longer eligible
    /// (e.g. a pregnancy flag was added), and ends fasts that passed the hard limit.
    /// </summary>
    public async Task<FastingEligibility> ReconcileAsync(Guid userId, CancellationToken ct)
    {
        var eligibility = await EligibilityAsync(userId, ct);
        var changed = false;
        if (eligibility.Status != FastingEligibilityStatus.Eligible)
        {
            var plan = await db.FastingPlans.SingleOrDefaultAsync(p => p.UserId == userId && p.Active, ct);
            if (plan is not null) { plan.Active = false; changed = true; }
            changed |= await EndActiveAsync(userId, FastEndReason.SafetyStopped, ct);
        }
        else
        {
            var running = await db.FastingSessions.SingleOrDefaultAsync(s => s.UserId == userId && s.EndedAt == null, ct);
            if (running is not null && (Now - running.StartedAt).TotalHours >= rules.HardStopHours)
            {
                running.EndedAt = running.StartedAt.AddHours(rules.HardStopHours);
                running.EndReason = FastEndReason.AutoStopped;
                changed = true;
            }
        }

        if (changed)
        {
            audit.Record(userId, "fasting.reconciled");
            await db.SaveChangesAsync(ct);
        }

        return eligibility;
    }

    private async Task<bool> EndActiveAsync(Guid userId, FastEndReason reason, CancellationToken ct)
    {
        var running = await db.FastingSessions.SingleOrDefaultAsync(s => s.UserId == userId && s.EndedAt == null, ct);
        if (running is null) return false;
        running.EndedAt = Now;
        running.EndReason = reason;
        return true;
    }

    private static FastingPlanResponse ToResponse(FastingPlan p)
    {
        var hours = FastingRules.FastingHours(p.Protocol);
        return new FastingPlanResponse(p.Protocol, hours, 24 - hours, p.EatingWindowStart.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), p.Active);
    }

    private FastingSessionResponse ToResponse(FastingSession s) => new(s.Id, s.StartedAt, s.TargetHours, s.EndedAt, s.EndReason,
        Math.Round(((s.EndedAt ?? Now) - s.StartedAt).TotalHours, 2));
}

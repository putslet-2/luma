using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record TargetResponse(
    Guid? TargetId,
    SafetyStatus SafetyStatus,
    int? DailyCalories,
    int? MinimumCaloriesInRange,
    int? MaximumCaloriesInRange,
    int? ProteinGrams,
    int? CarbohydrateGrams,
    int? FatGrams,
    int? FibreGrams,
    int? EstimatedBmrKcal,
    int? EstimatedTdeeKcal,
    string CalculationMethod,
    string CalculationVersion,
    string RuleSetVersion,
    bool RuleSetClinicallyReviewed,
    DateTimeOffset CalculatedAt,
    DateOnly? EffectiveFrom,
    IReadOnlyList<string> Explanation,
    IReadOnlyList<string> ExplanationCodes,
    IReadOnlyList<string> MissingFields,
    IReadOnlyList<ValidationError> ValidationErrors,
    MacroCalculationResult? Macros = null);

public sealed record CalculationHistoryItem(
    Guid Id, DateTimeOffset CalculatedAt, CalculationTrigger Trigger, SafetyStatus SafetyStatus,
    string CalculationMethod, string CalculationVersion, string RuleSetVersion, int? DailyCalories);

/// <summary>
/// Orchestrates profile -> engine -> persistence. The engine is the only place targets are calculated;
/// this service never alters its numbers.
/// </summary>
public sealed class NutritionTargetService(LumaDbContext db, INutritionCalculationService engine, IAuditLog audit, TimeProvider clock)
{
    public static NutritionProfile ToEngineProfile(UserProfile p) => new()
    {
        DateOfBirth = p.DateOfBirth,
        HeightCm = p.HeightCm,
        WeightKg = p.CurrentWeightKg,
        PhysiologicalProfile = p.PhysiologicalProfile,
        ActivityLevel = p.ActivityLevel,
        PrimaryGoal = p.PrimaryGoal,
        TargetWeightKg = p.TargetWeightKg,
        ReferenceWeightKg = p.ReferenceWeightKg,
        ExerciseType = p.ExerciseType,
        ExerciseSessionsPerWeek = p.ExerciseSessionsPerWeek,
        MacroPreference = p.MacroPreference,
        DietaryPattern = p.DietaryPattern,
        SafetyQuestionnaireCompleted = p.SafetyQuestionnaireCompleted,
        SafetyFlags = p.SafetyFlags.ToList(),
    };

    public async Task<NutritionCalculationRequest> CurrentRequestAsync(Guid userId, CancellationToken ct)
    {
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct)
                      ?? throw new ApiException(404, "profile_not_found");
        var adjustment = await db.Targets.Where(t => t.UserId == userId && t.IsCurrent)
            .Select(t => (int?)t.AcceptedReviewAdjustmentKcal).SingleOrDefaultAsync(ct) ?? 0;
        return new NutritionCalculationRequest { Profile = ToEngineProfile(profile), AcceptedReviewAdjustmentKcal = adjustment };
    }

    /// <summary>
    /// Runs the engine, stores the calculation, and replaces the current target. If the new numbers are
    /// identical to the current target, the current target (and its effective date) is kept so weekly
    /// reviews aren't reset by unrelated profile edits.
    /// </summary>
    public async Task<(NutritionTarget Target, NutritionCalculationResult Result)> RecalculateAsync(
        Guid userId, CalculationTrigger trigger, int? overrideAdjustment, CancellationToken ct)
    {
        var request = await CurrentRequestAsync(userId, ct);
        if (overrideAdjustment is { } adj) request = request with { AcceptedReviewAdjustmentKcal = adj };
        var result = engine.Calculate(request);

        var history = new NutritionCalculationHistory
        {
            UserId = userId,
            CalculatedAt = result.CalculatedAt,
            Trigger = trigger,
            CalculationMethod = result.CalculationMethod,
            CalculationVersion = result.CalculationVersion,
            RuleSetVersion = result.RuleSetVersion,
            RuleSetClinicallyReviewed = result.RuleSetClinicallyReviewed,
            SafetyStatus = result.SafetyStatus,
            InputsJson = Json.Serialize(result.Inputs),
            ResultJson = Json.Serialize(result with { Inputs = null! }),
        };
        db.CalculationHistory.Add(history);

        var current = await db.Targets.SingleOrDefaultAsync(t => t.UserId == userId && t.IsCurrent, ct);
        var t = result.Target;
        var unchanged = current is not null && current.SafetyStatus == result.SafetyStatus &&
                        current.DailyCalories == t?.DailyCalories && current.MinimumCaloriesInRange == t?.MinimumCaloriesInRange &&
                        current.MaximumCaloriesInRange == t?.MaximumCaloriesInRange && current.ProteinGrams == t?.ProteinGrams &&
                        current.CarbohydrateGrams == t?.CarbohydrateGrams && current.FatGrams == t?.FatGrams &&
                        current.FibreGrams == t?.FibreGrams && current.AcceptedReviewAdjustmentKcal == request.AcceptedReviewAdjustmentKcal;

        NutritionTarget target;
        if (unchanged)
        {
            target = current!;
            target.CalculationId = history.Id;
        }
        else
        {
            if (current is not null)
            {
                current.IsCurrent = false;
                await db.SaveChangesAsync(ct); // free the unique "current" slot first
            }

            target = new NutritionTarget
            {
                UserId = userId,
                CalculationId = history.Id,
                IsCurrent = true,
                EffectiveFrom = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime),
                SafetyStatus = result.SafetyStatus,
                AcceptedReviewAdjustmentKcal = request.AcceptedReviewAdjustmentKcal,
                DailyCalories = t?.DailyCalories,
                MinimumCaloriesInRange = t?.MinimumCaloriesInRange,
                MaximumCaloriesInRange = t?.MaximumCaloriesInRange,
                ProteinGrams = t?.ProteinGrams,
                CarbohydrateGrams = t?.CarbohydrateGrams,
                FatGrams = t?.FatGrams,
                FibreGrams = t?.FibreGrams,
            };
            db.Targets.Add(target);
        }

        audit.Record(userId, "nutrition.calculated", nameof(NutritionCalculationHistory), history.Id);
        await db.SaveChangesAsync(ct);
        return (target, result);
    }

    public async Task<TargetResponse?> GetCurrentAsync(Guid userId, string language, CancellationToken ct)
    {
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(t => t.UserId == userId && t.IsCurrent, ct);
        if (target is null) return null;
        var history = await db.CalculationHistory.AsNoTracking().SingleAsync(h => h.Id == target.CalculationId, ct);
        var result = Json.Deserialize<NutritionCalculationResult>(history.ResultJson);
        return ToResponse(target, result, language);
    }

    public async Task<IReadOnlyList<CalculationHistoryItem>> HistoryAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.CalculationHistory.AsNoTracking().Where(h => h.UserId == userId)
            .OrderByDescending(h => h.CalculatedAt).Take(100).ToListAsync(ct);
        return rows.Select(h => new CalculationHistoryItem(h.Id, h.CalculatedAt, h.Trigger, h.SafetyStatus, h.CalculationMethod,
            h.CalculationVersion, h.RuleSetVersion, Json.Deserialize<NutritionCalculationResult>(h.ResultJson).Target?.DailyCalories)).ToList();
    }

    public static TargetResponse ToResponse(NutritionTarget? target, NutritionCalculationResult r, string language) => new(
        target?.Id, r.SafetyStatus,
        r.Target?.DailyCalories, r.Target?.MinimumCaloriesInRange, r.Target?.MaximumCaloriesInRange,
        r.Target?.ProteinGrams, r.Target?.CarbohydrateGrams, r.Target?.FatGrams, r.Target?.FibreGrams,
        r.Estimates?.BmrKcal, r.Estimates?.TdeeKcal,
        r.CalculationMethod, r.CalculationVersion, r.RuleSetVersion, r.RuleSetClinicallyReviewed, r.CalculatedAt,
        target?.EffectiveFrom,
        ExplanationText.RenderAll(r.Explanation, language), r.Explanation.Select(e => e.Code).ToList(),
        r.MissingFields, r.ValidationErrors, r.Macros);
}

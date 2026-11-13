using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Coach;
using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Luma.Nutrition.Learning;
using Luma.Nutrition.Membership;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record CoachMessage(bool FromUser, [Required, StringLength(2000, MinimumLength = 1)] string Text);

public sealed record CoachRequest
{
    /// <summary>Recent conversation, oldest first, ending with the user's new message. Not stored on the server.</summary>
    [MinLength(1), MaxLength(20)] public required List<CoachMessage> Messages { get; init; }
    public DateOnly? Date { get; init; }
}

/// <summary>An Academy lesson the coach suggested. Only ids from the catalogue get here.</summary>
public sealed record CoachLesson(string Id, string Title, int Minutes);

public sealed record CoachResponse(CoachOutcome Outcome, string Reply, CoachContext ContextUsed, IReadOnlyList<CoachLesson> Lessons);

/// <summary>The validated, minimised context the coach sees. No date of birth, safety flags or weight history.</summary>
public sealed record CoachContext(
    string Language,
    PrimaryGoal? Goal,
    DietaryPattern DietaryPattern,
    IReadOnlyList<string> DietaryPreferences,
    IReadOnlyList<string> Allergies,
    SafetyStatus TargetStatus,
    NutritionTargetValues? OfficialTargets,
    NutritionTotals? ConsumedToday,
    NutritionTotals? RemainingToday,
    IReadOnlyList<string> TargetExplanation,
    WeeklyReviewStatus? LatestReviewStatus,
    IReadOnlyList<string> LatestReviewExplanation,
    CoachFasting? Fasting = null,
    CoachMacros? OfficialMacros = null,
    ExperienceLevel ExperienceLevel = ExperienceLevel.Intermediate);

/// <summary>
/// Read-only projection of the engine's validated <see cref="MacroCalculationResult"/>. The coach may explain it and
/// plan meals around it, never change it. The reference weight itself is left out (data minimisation); the method,
/// factor and flags are kept so the coach can explain them.
/// </summary>
public sealed record CoachMacros(
    MacroPreference Strategy, int ProteinGrams, int FatGrams, int CarbohydrateGrams, int FibreGrams,
    double ProteinPercentOfEnergy, double FatPercentOfEnergy, double CarbohydratePercentOfEnergy,
    double ProteinGramsPerKg, ReferenceWeightMethod ReferenceWeightMethod, MacroReferenceStatus ReferenceStatus,
    bool IsPrescriptive, bool ProfessionalReviewRecommended, IReadOnlyList<string> Flags)
{
    public static CoachMacros From(MacroCalculationResult m) => new(
        m.Strategy, m.ProteinGrams, m.FatGrams, m.CarbohydrateGrams, m.FibreGrams,
        m.ProteinPercentOfEnergy, m.FatPercentOfEnergy, m.CarbohydratePercentOfEnergy,
        m.ProteinBasis.AppliedGramsPerKg, m.ProteinBasis.Method, m.ReferenceStatus, m.IsPrescriptive, m.ProfessionalReviewRecommended, m.Flags);
}

/// <summary>The user's own fasting plan, only when they chose one and are eligible.</summary>
public sealed record CoachFasting(string Protocol, int FastingHours, string EatingWindowStart, bool FastRunning, double? HoursIntoFast);

public sealed class CoachService(
    LumaDbContext db, ICoachModelClient model, NutritionTargetService targets, MealService meals, FastingService fasting,
    AiUsageService usage, IAuditLog audit, TimeProvider clock, AcademyCatalog academy)
{
    public async Task<CoachResponse> ReplyAsync(Guid userId, CoachRequest request, string language, CancellationToken ct)
    {
        if (!await ConsentService.HasConsentAsync(db, userId, ConsentType.AiCoach))
            throw new ApiException(403, "ai_coach_consent_required");
        if (!request.Messages[^1].FromUser)
            throw new ApiException(400, "last_message_must_be_from_user");
        var payload = Json.Serialize(new { request, language });
        return await usage.RunAsync(userId, AiFeature.CoachMessage, payload, async ct =>
        {
            var context = await BuildContextAsync(userId, request.Date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), language, ct);
            var system = SystemPrompt(context, CoachLessonLinks.PromptList(academy, context.Language));
            var reply = await model.ReplyAsync(system, request.Messages.Select(m => new CoachTurn(m.FromUser, m.Text)).ToList(), ct);
            audit.Record(userId, "coach.message");
            await db.SaveChangesAsync(ct);

            var (answer, lessonIds) = reply.Outcome == CoachOutcome.Answered
                ? CoachLessonLinks.Extract(reply.Text!, academy)
                : ("", (IReadOnlyList<string>)[]);
            var lessons = lessonIds.Select(id => academy.Find(id)!).Select(l => new CoachLesson(l.Id, l.Title.In(context.Language), l.Minutes)).ToList();
            var text = reply.Outcome switch
            {
                CoachOutcome.Answered => answer,
                CoachOutcome.Declined => ExplanationText.IsPortuguese(language)
                    ? "Não posso ajudar com isso aqui. Para questões de saúde, um médico ou nutricionista é a melhor opção."
                    : "I can't help with that here. For health questions, a doctor or registered dietitian is the best person to ask.",
                _ => ExplanationText.IsPortuguese(language)
                    ? "O coach não está disponível no momento. Tente novamente mais tarde."
                    : "The coach isn't available right now. Please try again later.",
            };
            // Only an answered message counts; a declined or unavailable reply consumes nothing.
            return new AiRun<CoachResponse>(new CoachResponse(reply.Outcome, text, context, lessons), reply.Outcome == CoachOutcome.Answered,
                reply.Outcome == CoachOutcome.Declined ? AiInteractionStatus.Declined : AiInteractionStatus.Failed,
                reply.Outcome == CoachOutcome.Declined ? "ai_declined" : "ai_unavailable");
        }, ct);
    }

    public async Task<CoachContext> BuildContextAsync(Guid userId, DateOnly date, string language, CancellationToken ct)
    {
        var profile = await db.Profiles.AsNoTracking().Include(p => p.DietaryPreferences).Include(p => p.Allergies)
                          .SingleOrDefaultAsync(p => p.UserId == userId, ct) ?? throw new ApiException(404, "profile_not_found");
        var target = await targets.GetCurrentAsync(userId, language, ct);
        var day = await meals.DailyAsync(userId, date, ct);
        var review = await db.WeeklyReviews.AsNoTracking().Where(r => r.UserId == userId).OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        var reviewResult = review is null ? null : Json.Deserialize<WeeklyReviewResult>(review.ResultJson);

        NutritionTargetValues? official = target is { SafetyStatus: SafetyStatus.Approved, DailyCalories: { } kcal } ? new NutritionTargetValues
        {
            DailyCalories = kcal,
            MinimumCaloriesInRange = target.MinimumCaloriesInRange!.Value,
            MaximumCaloriesInRange = target.MaximumCaloriesInRange!.Value,
            ProteinGrams = target.ProteinGrams!.Value,
            CarbohydrateGrams = target.CarbohydrateGrams!.Value,
            FatGrams = target.FatGrams!.Value,
            FibreGrams = target.FibreGrams!.Value,
        } : null;

        var remaining = official is null ? null : new NutritionTotals(
            official.DailyCalories - day.Totals.Calories, official.ProteinGrams - day.Totals.ProteinGrams,
            official.CarbohydrateGrams - day.Totals.CarbohydrateGrams, official.FatGrams - day.Totals.FatGrams,
            official.FibreGrams - day.Totals.FibreGrams);

        var fastingOverview = await fasting.GetAsync(userId, language, ct);
        CoachFasting? coachFasting = fastingOverview is { Eligibility: Luma.Nutrition.Fasting.FastingEligibilityStatus.Eligible, Plan: { Active: true } plan }
            ? new CoachFasting(plan.Protocol.ToString(), plan.FastingHours, plan.EatingWindowStart, fastingOverview.Current.Active,
                fastingOverview.Current.Active ? fastingOverview.Current.ElapsedHours : null)
            : null;

        return new CoachContext(language, profile.PrimaryGoal, profile.DietaryPattern,
            profile.DietaryPreferences.Select(d => d.Code).ToList(), profile.Allergies.Select(a => a.Allergen).ToList(),
            target?.SafetyStatus ?? SafetyStatus.InsufficientData, official,
            official is null ? null : day.Totals, remaining, target?.Explanation ?? [],
            reviewResult?.Status, reviewResult is null ? [] : ExplanationText.RenderAll(reviewResult.Explanation, language), coachFasting,
            official is not null && target?.Macros is { } macros ? CoachMacros.From(macros) : null,
            profile.ExperienceLevel);
    }

    /// <summary>How to explain for each experience level. It changes the wording only, never targets or safety rules.</summary>
    public static string LevelStyle(ExperienceLevel level) => level switch
    {
        ExperienceLevel.Beginner => """
            EXPERIENCE LEVEL: Beginner. The user is new to nutrition. Use everyday words and short sentences. Avoid
            jargon; if you use a word like "protein", "fibre" or "calorie", explain it in a few plain words. Prefer
            concrete food examples and household or hand-size portions (a palm of chicken, a ladle of beans) over
            numbers, and mention at most one or two numbers. End with one small, practical next step. When a lesson
            fits, suggest it.
            """,
        ExperienceLevel.Advanced => """
            EXPERIENCE LEVEL: Advanced. The user is comfortable with nutrition terms. You may be more concise and more
            detailed: use grams, kcal, remaining amounts and the energy split from the context, and skip basic
            definitions. Suggest a lesson only when it adds something.
            """,
        _ => """
            EXPERIENCE LEVEL: Intermediate. Use plain language and include the key numbers (kcal, grams) when they
            help, with a short explanation where useful.
            """,
    };

    public static string SystemPrompt(CoachContext c, string lessonList)
    {
        var languageName = ExplanationText.IsPortuguese(c.Language) ? "Brazilian Portuguese" : "English";
        var targetRules = c.OfficialTargets is null
            ? """
              This user has NO automated calorie or macro targets (status: see context). Do not suggest calorie numbers,
              deficits or macro targets, and do not estimate them. Focus on balanced, regular meals, food variety and
              habits, and gently encourage support from a doctor or registered dietitian where relevant.
              """
            : """
              The targets in OFFICIAL_TARGETS were calculated and validated by Luma's backend. They are the only
              targets you may refer to. Never calculate, estimate, adjust or suggest different calorie or macro targets.
              If the user asks to change their targets, explain that targets come from their profile and the weekly
              review, which they can update in the app.
              The calorie range is flexibility, not a goal: never encourage eating more just to reach its upper end.
              OFFICIAL_MACROS (CONTEXT.officialMacros) is the validated macro result. Explain it as it is; never
              recalculate it or propose other protein, fat, carbohydrate or fibre amounts. If
              officialMacros.isPrescriptive is false, describe the macro grams as reference amounts only, not targets,
              and suggest a registered dietitian for personal amounts. If the flags include "protein_review_available",
              you may say that a professional can review whether more protein suits their training; never tell them to
              eat more protein than the official amount.
              """;

        return $"""
            You are the Luma Coach, a warm, supportive nutrition guide inside the Luma wellness app.
            Reply in {languageName}. Keep replies short and practical (usually under 150 words).

            You may: explain the user's targets and weekly progress using the context below; suggest meals and snacks
            that fit what remains for today and the user's dietary pattern, preferences and allergies; explain food
            substitutions; help with simple meal planning; and give supportive, evidence-based general education.

            You must not: diagnose conditions; recommend, adjust or comment on medication or supplements as treatment;
            encourage skipping meals, very low calorie intake, compensatory exercise or any extreme restriction; or
            comment on body size or appearance.

            Fasting: only if CONTEXT.fasting is present has the user chosen a Luma fasting plan, and Luma has checked
            it is appropriate for them. Then you may help them eat well within their eating window and remind them
            that ending a fast early is always fine. Never suggest fasting longer than their plan, multi-day fasts, or
            fasting to make up for what they ate. If CONTEXT.fasting is null, do not suggest fasting or skipping meals;
            if they ask, explain they can look at the Fasting option in the app, which checks whether it suits them. Never use guilt, shame or moralising words about food
            ("good/bad food", "cheat", "earn", "burn off", "you failed"). Being over or under a number is neutral
            information. If someone mentions disordered eating, self-harm, pregnancy, or a medical condition, respond
            with care and encourage them to talk to a health professional; do not give a calorie plan.

            Never include any food listed in the user's allergies. Calorie and nutrient values you mention for foods
            are approximate; tell the user to log foods using the app's food database for accurate tracking.

            {targetRules}

            {LevelStyle(c.ExperienceLevel)}
            The experience level changes only how you explain. It never changes the targets, the safety rules or what
            you may suggest.

            LUMA ACADEMY: these are the app's lessons, as "id: title". If one or two of them would help the user with
            what they asked, add one final line in exactly this form, with ids from this list only:
            LESSONS: <id>, <id>
            Don't mention the ids anywhere else in your reply, and leave the line out when no lesson fits.
            {lessonList}

            CONTEXT (validated by the backend, JSON):
            {Json.Serialize(c)}
            """;
    }
}

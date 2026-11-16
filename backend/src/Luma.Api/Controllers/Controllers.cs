using Luma.Api.Application;
using Luma.Nutrition;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Luma.Api.Controllers;

// Controllers only translate HTTP <-> application services. No calculation logic lives here.

[ApiController, Route("api/auth"), EnableRateLimiting("auth")]
public sealed class AuthController(AuthService auth) : ControllerBase
{
    [HttpPost("register")]
    public Task<AuthResponse> Register(RegisterRequest r, CancellationToken ct) => auth.RegisterAsync(r, ct);

    [HttpPost("login")]
    public Task<AuthResponse> Login(LoginRequest r, CancellationToken ct) => auth.LoginAsync(r, ct);

    /// <summary>Always 202, whether or not the email has an account.</summary>
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest r, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(r, ct);
        return Accepted();
    }

    [HttpPost("reset-password")]
    public Task<AuthResponse> ResetPassword(ResetPasswordRequest r, CancellationToken ct) => auth.ResetPasswordAsync(r, ct);
}

[ApiController, Route("api/consents"), Authorize]
public sealed class ConsentsController(ConsentAppService consents) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ConsentState>> Get(CancellationToken ct) => consents.GetAsync(User.UserId(), ct);

    [HttpPost]
    public async Task<IActionResult> Record(ConsentRequest r, CancellationToken ct)
    {
        await consents.RecordAsync(User.UserId(), r, ct);
        return NoContent();
    }
}

[ApiController, Route("api/profile"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class ProfileController(ProfileService profiles) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ProfileResponse>> Get(CancellationToken ct) =>
        await profiles.GetAsync(User.UserId(), ct) is { } p ? p : NotFound();

    [HttpPut]
    public Task<ProfileUpdateResponse> Put(ProfileRequest r, CancellationToken ct) => profiles.UpdateAsync(User.UserId(), r, Request.Language(), ct);

    /// <summary>Beginner / Intermediate / Advanced: how much the app explains. Never changes targets.</summary>
    [HttpPut("experience-level")]
    public Task<ProfileResponse> SetExperienceLevel(ExperienceLevelRequest r, CancellationToken ct) =>
        profiles.SetExperienceLevelAsync(User.UserId(), r.ExperienceLevel!.Value, ct);
}

[ApiController, Route("api/nutrition"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class NutritionController(NutritionTargetService targets, WeeklyReviewService reviews, NutritionRuleSet rules, TimeProvider clock)
    : ControllerBase
{
    /// <summary>
    /// The healthy weight range for a height and date of birth, to guide a goal weight (the older-adult band from 60).
    /// Sent in the body, not the address, and nothing is stored. 204 when adult ranges don't apply (under 18) or the
    /// height is outside the plausible range.
    /// </summary>
    [HttpPost("healthy-weight-range")]
    public ActionResult<HealthyWeightRange> GetHealthyWeightRange(HealthyWeightRangeRequest r)
    {
        var heightCm = r.HeightCm ?? (r.HeightFeet is null && r.HeightInches is null ? null : UnitConversion.FeetAndInchesToCm(r.HeightFeet ?? 0, r.HeightInches ?? 0));
        if (heightCm is not { } h || double.IsNaN(h)) return ValidationProblem("heightCm or heightFeet/heightInches is required.");
        var range = HealthyWeightRanges.For(h, r.DateOfBirth, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), rules);
        return range is null ? NoContent() : range;
    }

    [HttpGet("targets/current")]
    public async Task<ActionResult<TargetResponse>> Current(CancellationToken ct) =>
        await targets.GetCurrentAsync(User.UserId(), Request.Language(), ct) is { } t ? t : NotFound();

    /// <summary>Recalculates from the stored profile. The client cannot supply target values.</summary>
    [HttpPost("calculate")]
    public async Task<TargetResponse> Calculate(CancellationToken ct)
    {
        var (target, result) = await targets.RecalculateAsync(User.UserId(), Infrastructure.Data.CalculationTrigger.ManualRecalculation, null, ct);
        return NutritionTargetService.ToResponse(target, result, Request.Language());
    }

    [HttpGet("history")]
    public Task<IReadOnlyList<CalculationHistoryItem>> History(CancellationToken ct) => targets.HistoryAsync(User.UserId(), ct);

    [HttpGet("weekly-review")]
    public Task<WeeklyReviewResponse> WeeklyReview(CancellationToken ct) => reviews.GetOrCreateAsync(User.UserId(), Request.Language(), ct);

    [HttpPost("weekly-review/{id:guid}/accept")]
    public Task<TargetResponse> Accept(Guid id, CancellationToken ct) => reviews.AcceptAsync(User.UserId(), id, Request.Language(), ct);

    [HttpPost("weekly-review/{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct)
    {
        await reviews.RejectAsync(User.UserId(), id, ct);
        return NoContent();
    }
}

[ApiController, Route("api/foods"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class FoodsController(FoodService foods, GuideAndCompareService compare) : ControllerBase
{
    /// <summary>Two foods side by side at the same amount (in each food's base unit), with neutral difference sentences. Free.</summary>
    [HttpGet("compare")]
    public Task<FoodCompareResponse> Compare([FromQuery] Guid a, [FromQuery] Guid b, CancellationToken ct, [FromQuery] double amount = 100) =>
        compare.CompareAsync(User.UserId(), a, b, amount, Request.Language(), ct);

    /// <summary>Search by food name and/or brand.</summary>
    [HttpGet("search")]
    public Task<IReadOnlyList<FoodResponse>> Search([FromQuery] string q, CancellationToken ct) => foods.SearchAsync(User.UserId(), q ?? "", ct, Request.Language());

    /// <summary>Food details including standard portions.</summary>
    [HttpGet("{id:guid}")]
    public async Task<FoodResponse> Get(Guid id, CancellationToken ct) => FoodService.ToResponse(await foods.GetFoodAsync(User.UserId(), id, ct), Request.Language());

    /// <summary>Packaged food by barcode (GTIN/UPC/EAN). Extension point for a future scanner.</summary>
    [HttpGet("barcode/{code}")]
    public async Task<ActionResult<FoodResponse>> Barcode(string code, CancellationToken ct) =>
        await foods.LookupBarcodeAsync(code, ct) is { } f ? f : NotFound();

    /// <summary>A user-entered food. Always labelled as user-entered, never as verified database data.</summary>
    [HttpPost]
    public Task<FoodResponse> Create(CreateFoodRequest r, CancellationToken ct) => foods.CreateUserFoodAsync(User.UserId(), r, ct);
}

[ApiController, Route("api/meals"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class MealsController(MealService meals, MealLoggingService logging, QuickLoggingService quick, MealSuggestionService suggestions, TimeProvider clock)
    : ControllerBase
{
    /// <summary>Everyday Brazilian meals sized to the user's target for this meal, fitting their diet and allergies.</summary>
    [HttpGet("suggestions")]
    public Task<MealSuggestionsResponse> Suggestions([FromQuery] Luma.Infrastructure.Data.MealType mealType, [FromQuery] DateOnly? date, CancellationToken ct = default) =>
        suggestions.SuggestAsync(User.UserId(), date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), mealType, Request.Language(), ct);

    /// <summary>Adds a suggested meal with the portions shown.</summary>
    [HttpPost("suggestions/{id}/log")]
    public Task<SaveMealResponse> LogSuggestion(string id, LogSuggestionRequest r, CancellationToken ct) =>
        suggestions.LogAsync(User.UserId(), id, r, Request.Language(), ct);

    /// <summary>Foods the user logs most, with last time's portion, for one-tap adding.</summary>
    [HttpGet("recent-foods")]
    public Task<IReadOnlyList<RecentFoodResponse>> RecentFoods([FromQuery] int limit = 15, CancellationToken ct = default) =>
        quick.RecentFoodsAsync(User.UserId(), limit, ct);

    /// <summary>Adds earlier items again, values exactly as logged (a recent food, or all of yesterday's breakfast).</summary>
    [HttpPost("repeat")]
    public Task<SaveMealResponse> Repeat(RepeatItemsRequest r, CancellationToken ct) => quick.RepeatAsync(User.UserId(), r, ct);

    /// <summary>Saves confirmed items (from search, text or photo). Send an IdempotencyKey to make retries safe.</summary>
    [HttpPost]
    public Task<SaveMealResponse> Create(CreateMealRequest r, CancellationToken ct) => meals.AddAsync(User.UserId(), r, ct, Request.Language());

    /// <summary>"I ate 100 g rice and a grilled chicken breast" → a draft to review. Saves nothing.</summary>
    [HttpPost("parse-text"), EnableRateLimiting("ai")]
    public Task<MealDraftResponse> ParseText(ParseMealTextRequest r, CancellationToken ct) =>
        logging.ParseTextAsync(User.UserId(), r, Request.Language(), ct);

    /// <summary>Meal photo → a draft with estimated portions to review. Saves nothing but the (encrypted, short-lived) photo.</summary>
    [HttpPost("analyze-photo"), EnableRateLimiting("ai"), RequestSizeLimit(6 * 1024 * 1024)]
    public Task<MealDraftResponse> AnalyzePhoto(IFormFile photo, CancellationToken ct) =>
        logging.AnalyzePhotoAsync(User.UserId(), photo, Request.Language(), ct);

    [HttpGet("daily")]
    public Task<DailyMealsResponse> Daily([FromQuery] DateOnly? date, CancellationToken ct) =>
        meals.DailyAsync(User.UserId(), date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), ct);

    [HttpGet("history")]
    public Task<IReadOnlyList<DailySummary>> History([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        meals.HistoryAsync(User.UserId(), from, to, ct);

    [HttpPatch("items/{id:guid}")]
    public Task<MealItemResponse> UpdateItem(Guid id, UpdateMealItemRequest r, CancellationToken ct) => meals.UpdateItemAsync(User.UserId(), id, r, ct, Request.Language());

    [HttpDelete("items/{id:guid}")]
    public async Task<IActionResult> DeleteItem(Guid id, CancellationToken ct)
    {
        await meals.DeleteItemAsync(User.UserId(), id, ct);
        return NoContent();
    }

    [HttpPut("days/{date}/complete")]
    public async Task<IActionResult> SetComplete(DateOnly date, [FromQuery] bool complete = true, CancellationToken ct = default)
    {
        await meals.SetDayCompleteAsync(User.UserId(), date, complete, ct);
        return NoContent();
    }
}

[ApiController, Route("api"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class TrackingController(TrackingService tracking, WeeklyReviewService reviews, DashboardService dashboard, TimeProvider clock) : ControllerBase
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    [HttpPost("weight-entries")]
    public Task<WeightEntryResponse> AddWeight(WeightEntryRequest r, CancellationToken ct) => tracking.AddWeightAsync(User.UserId(), r, ct);

    [HttpGet("weight-entries")]
    public Task<IReadOnlyList<WeightEntryResponse>> Weights([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        tracking.WeightsAsync(User.UserId(), from ?? Today.AddDays(-90), to ?? Today, ct);

    [HttpDelete("weight-entries/{id:guid}")]
    public async Task<IActionResult> DeleteWeight(Guid id, CancellationToken ct)
    {
        await tracking.DeleteWeightAsync(User.UserId(), id, ct);
        return NoContent();
    }

    [HttpPost("activity-entries")]
    public async Task<IActionResult> AddActivity(ActivityEntryRequest r, CancellationToken ct)
    {
        await tracking.AddActivityAsync(User.UserId(), r, ct);
        return NoContent();
    }

    [HttpPost("wellbeing-entries")]
    public async Task<IActionResult> AddWellbeing(WellbeingEntryRequest r, CancellationToken ct)
    {
        await tracking.AddWellbeingAsync(User.UserId(), r, ct);
        return NoContent();
    }

    /// <summary>Weekly progress computed from stored data; nothing is saved or changed.</summary>
    [HttpGet("progress/weekly")]
    public async Task<WeeklyReviewResponse> WeeklyProgress(CancellationToken ct) =>
        WeeklyReviewService.ToResponse(null, await reviews.ComputeAsync(User.UserId(), ct), Request.Language()) with { RequiresUserConfirmation = false, Proposal = null };

    [HttpGet("dashboard")]
    public Task<DashboardResponse> Dashboard([FromQuery] DateOnly? date, CancellationToken ct) =>
        dashboard.GetAsync(User.UserId(), date ?? Today, Request.Language(), ct);
}

[ApiController, Route("api"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class HabitsAndMeasurementsController(HabitsAndMeasurementsService service, TimeProvider clock) : ControllerBase
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    [HttpGet("habits")]
    public Task<IReadOnlyList<HabitDay>> Habits([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        service.HabitsAsync(User.UserId(), from ?? Today.AddDays(-30), to ?? Today.AddDays(1), ct);

    [HttpGet("habits/{date}")]
    public Task<HabitDay> Habit(DateOnly date, CancellationToken ct) => service.HabitAsync(User.UserId(), date, ct);

    /// <summary>Saves the day's water, sleep and steps (null = not recorded; all null removes the day).</summary>
    [HttpPut("habits/{date}")]
    public Task<HabitDay> SetHabits(DateOnly date, HabitRequest r, CancellationToken ct) => service.SetHabitsAsync(User.UserId(), date, r, ct);

    [HttpGet("body-measurements")]
    public Task<IReadOnlyList<MeasurementDay>> Measurements([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        service.MeasurementsAsync(User.UserId(), from ?? Today.AddDays(-365), to ?? Today.AddDays(1), ct);

    /// <summary>Saves (or replaces) the measurements for a day. Stored in cm.</summary>
    [HttpPut("body-measurements/{date}")]
    public Task<MeasurementDay> SetMeasurements(DateOnly date, MeasurementRequest r, CancellationToken ct) =>
        service.SetMeasurementsAsync(User.UserId(), date, r, ct);

    [HttpDelete("body-measurements/{date}")]
    public async Task<IActionResult> DeleteMeasurements(DateOnly date, CancellationToken ct)
    {
        await service.DeleteMeasurementsAsync(User.UserId(), date, ct);
        return NoContent();
    }
}

/// <summary>Progress reports, calculated from raw entries on request. Premium parts are checked here, on the server.</summary>
[ApiController, Route("api/reports"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class ReportsController(ReportService reports) : ControllerBase
{
    /// <summary>Monday-to-Sunday week containing <paramref name="weekStart"/> (default: this week).</summary>
    [HttpGet("weekly")]
    public Task<WeeklyReportResponse> Weekly([FromQuery] DateOnly? weekStart, CancellationToken ct) =>
        reports.WeeklyAsync(User.UserId(), weekStart, Request.Language(), ct);

    /// <summary><paramref name="month"/> as yyyy-MM (default: this month). Free: this and last month.</summary>
    [HttpGet("monthly")]
    public Task<MonthlyReportResponse> Monthly([FromQuery] string? month, CancellationToken ct) =>
        reports.MonthlyAsync(User.UserId(), month, Request.Language(), ct);

    /// <summary>Premium: the monthly report as a PDF file.</summary>
    [HttpGet("monthly/pdf")]
    public async Task<IActionResult> MonthlyPdf([FromQuery] string? month, CancellationToken ct)
    {
        var bytes = await reports.MonthlyPdfAsync(User.UserId(), month, Request.Language(), ct);
        return File(bytes, "application/pdf", $"luma-report-{(string.IsNullOrEmpty(month) ? "month" : month)}.pdf");
    }

    /// <summary>Chart data. 30 or 90 days on Free; 180 or 365 on Premium.</summary>
    [HttpGet("trends")]
    public Task<Luma.Nutrition.Reports.TrendReport> Trends([FromQuery] int days = 90, CancellationToken ct = default) =>
        reports.TrendAsync(User.UserId(), days, ct);

    /// <summary>Premium: month-by-month averages over the last 3, 6 or 12 months.</summary>
    [HttpGet("compare")]
    public Task<MonthComparisonResponse> Compare([FromQuery] int months = 3, CancellationToken ct = default) =>
        reports.CompareAsync(User.UserId(), months, ct);
}

[ApiController, Route("api/favourites"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class FavouritesController(QuickLoggingService quick) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<FavouriteResponse>> List(CancellationToken ct) => quick.FavouritesAsync(User.UserId(), ct);

    /// <summary>Saves logged items as a favourite meal, e.g. "My usual breakfast".</summary>
    [HttpPost]
    public Task<FavouriteResponse> Create(CreateFavouriteRequest r, CancellationToken ct) => quick.CreateFavouriteAsync(User.UserId(), r, ct);

    [HttpPost("{id:guid}/log")]
    public Task<SaveMealResponse> Log(Guid id, LogFavouriteRequest r, CancellationToken ct) => quick.LogFavouriteAsync(User.UserId(), id, r, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await quick.DeleteFavouriteAsync(User.UserId(), id, ct);
        return NoContent();
    }
}

[ApiController, Route("api/fasting"), Authorize(Policy = ConsentPolicies.HealthData)]
public sealed class FastingController(FastingService fasting) : ControllerBase
{
    /// <summary>Eligibility, allowed schedules, plan, the running fast and recent fasts.</summary>
    [HttpGet]
    public Task<FastingOverview> Get(CancellationToken ct) => fasting.GetAsync(User.UserId(), Request.Language(), ct);

    [HttpPut("plan")]
    public Task<FastingPlanResponse> SavePlan(FastingPlanRequest r, CancellationToken ct) => fasting.SavePlanAsync(User.UserId(), r, ct);

    [HttpDelete("plan")]
    public async Task<IActionResult> StopPlan(CancellationToken ct)
    {
        await fasting.StopPlanAsync(User.UserId(), ct);
        return NoContent();
    }

    [HttpPost("start")]
    public Task<FastingSessionResponse> Start(StartFastRequest r, CancellationToken ct) => fasting.StartAsync(User.UserId(), r, ct);

    [HttpPost("end")]
    public Task<FastingSessionResponse> End(CancellationToken ct) => fasting.EndAsync(User.UserId(), ct);
}

[ApiController, Route("api/coach"), Authorize(Policy = ConsentPolicies.HealthData), EnableRateLimiting("coach")]
public sealed class CoachController(CoachService coach) : ControllerBase
{
    [HttpPost("messages")]
    public Task<CoachResponse> Message(CoachRequest r, CancellationToken ct) => coach.ReplyAsync(User.UserId(), r, Request.Language(), ct);
}

/// <summary>
/// Luma Academy. Free on every plan. Only needs sign-in: lesson progress is not health data, and people can read lessons
/// before finishing their profile.
/// </summary>
[ApiController, Route("api/learn"), Authorize]
public sealed class LearnController(AcademyService academy) : ControllerBase
{
    [HttpGet("modules")]
    public Task<AcademyOverview> Modules(CancellationToken ct) => academy.OverviewAsync(User.UserId(), Request.Language(), ct);

    /// <summary>The visual portion guide: hand sizes and common household measures. Free, sign-in only.</summary>
    [HttpGet("portion-guide")]
    public PortionGuideView PortionGuide() => GuideAndCompareService.PortionGuideFor(Request.Language());

    [HttpGet("lessons/{id}")]
    public Task<LessonView> Lesson(string id, CancellationToken ct) => academy.LessonAsync(User.UserId(), id, Request.Language(), ct);

    /// <summary>Finishes a lesson; quiz answers are scored here, never trusted from the app.</summary>
    [HttpPost("lessons/{id}/complete")]
    public Task<CompleteLessonResponse> Complete(string id, CompleteLessonRequest r, CancellationToken ct) =>
        academy.CompleteAsync(User.UserId(), id, r, Request.Language(), ct);
}

[ApiController, Route("api/membership"), Authorize]
public sealed class MembershipController(MembershipService membership, AiUsageService usage) : ControllerBase
{
    /// <summary>Plan, AI usage (free interactions left, Premium fair use), entitlements and whether to show ads.</summary>
    [HttpGet]
    public async Task<MembershipOverview> Get(CancellationToken ct) =>
        await membership.OverviewAsync(User.UserId(), await usage.QuotaAsync(User.UserId(), ct), ct);

    /// <summary>The account's AI interactions, newest first (the usage ledger, without request contents).</summary>
    [HttpGet("ai-usage/history")]
    public Task<IReadOnlyList<AiInteractionResponse>> AiHistory([FromQuery] int limit = 50, CancellationToken ct = default) =>
        usage.HistoryAsync(User.UserId(), limit, ct);

    /// <summary>
    /// Development/Testing only, for allowlisted test accounts (Membership:AllowTestActivation + Membership:TestAccounts):
    /// simulate Premium for N days (max 31), 0 to end it. 404 for everyone else.
    /// </summary>
    [HttpPost("test-activate")]
    public async Task<IActionResult> TestActivate([FromQuery] int days = 7, CancellationToken ct = default)
    {
        await membership.TestActivateAsync(User.UserId(), days, ct);
        return NoContent();
    }
}

/// <summary>RevenueCat calls this when a subscription changes. Authenticated by a shared Authorization header.</summary>
[ApiController, Route("api/webhooks/revenuecat"), AllowAnonymous]
public sealed class RevenueCatWebhookController(MembershipService membership) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive([FromBody] System.Text.Json.JsonElement body, CancellationToken ct)
    {
        if (!membership.IsAuthorized(Request.Headers.Authorization.FirstOrDefault())) return Unauthorized();
        await membership.HandleRevenueCatAsync(body, ct);
        return Ok();
    }
}

[ApiController, Route("api/me"), Authorize]
public sealed class PrivacyController(PrivacyService privacy, AuthService auth) : ControllerBase
{
    [HttpGet("export")]
    public Task<object> Export(CancellationToken ct) => privacy.ExportAsync(User.UserId(), ct);

    /// <summary>Deletes the account and all its data. Body: <c>{ "password": "…" }</c>.</summary>
    [HttpDelete, EnableRateLimiting("auth")]
    public async Task<IActionResult> Delete([FromBody] DeleteAccountRequest r, CancellationToken ct)
    {
        await auth.VerifyPasswordAsync(User.UserId(), r.Password, ct);
        await privacy.DeleteAsync(User.UserId(), ct);
        return NoContent();
    }
}

public sealed record HealthyWeightRangeRequest(DateOnly DateOfBirth, double? HeightCm, double? HeightFeet, double? HeightInches);

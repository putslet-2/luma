using Luma.Nutrition;
using Luma.Nutrition.FoodLogging;
using Luma.Nutrition.Fasting;
using Luma.Nutrition.Membership;

namespace Luma.Infrastructure.Data;

public interface IAuditable
{
    DateTimeOffset CreatedAt { get; set; }
    DateTimeOffset UpdatedAt { get; set; }
}

public abstract class Entity : IAuditable
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Account data (schema "account"). Holds no health information.</summary>
public sealed class UserAccount : Entity
{
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public string PreferredLanguage { get; set; } = "en";
    public MeasurementSystem MeasurementSystem { get; set; } = MeasurementSystem.Metric;

    /// <summary>Sign-in tokens issued before this moment are no longer accepted (set when the password is reset).</summary>
    public DateTimeOffset? PasswordChangedAt { get; set; }
}

/// <summary>One-time password reset link. Only a SHA-256 hash of the token is stored.</summary>
public sealed class PasswordResetToken : Entity
{
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

public enum ConsentType
{
    /// <summary>Explicit consent to process health data (GDPR Art. 9(2)(a)).</summary>
    HealthDataProcessing,

    /// <summary>Consent to send minimised context to the AI provider for the coach.</summary>
    AiCoach,
}

/// <summary>Append-only consent log; the latest record per type is the current state.</summary>
public sealed class ConsentRecord : Entity
{
    public Guid UserId { get; set; }
    public ConsentType Type { get; set; }
    public bool Granted { get; set; }
    public required string PolicyVersion { get; set; }
}

/// <summary>Health profile (schema "health"), stored apart from account data.</summary>
/// <summary>How familiar the person is with nutrition. Changes only how the app explains things, never the numbers.</summary>
public enum ExperienceLevel
{
    Beginner,
    Intermediate,
    Advanced,
}

public sealed class UserProfile : Entity
{
    public Guid UserId { get; set; }

    /// <summary>Optional, only for the greeting ("Good morning, Ana").</summary>
    public string? FirstName { get; set; }

    /// <summary>Presentation only: the app's wording and level of detail. Calculations and safety rules ignore it.</summary>
    public ExperienceLevel ExperienceLevel { get; set; } = ExperienceLevel.Intermediate;

    public DateOnly? DateOfBirth { get; set; }
    public double? HeightCm { get; set; }
    public double? CurrentWeightKg { get; set; }
    public PhysiologicalCalculationProfile? PhysiologicalProfile { get; set; }
    public ActivityLevel? ActivityLevel { get; set; }
    public PrimaryGoal? PrimaryGoal { get; set; }
    public double? TargetWeightKg { get; set; }

    /// <summary>Optional protein reference weight (validated by the engine).</summary>
    public double? ReferenceWeightKg { get; set; }
    public ExerciseType? ExerciseType { get; set; }
    public int? ExerciseSessionsPerWeek { get; set; }
    public MacroPreference MacroPreference { get; set; } = MacroPreference.Balanced;
    public DietaryPattern DietaryPattern { get; set; } = DietaryPattern.Omnivore;
    public bool SafetyQuestionnaireCompleted { get; set; }

    /// <summary>Encrypted at rest (see LumaDbContext).</summary>
    public List<SafetyFlag> SafetyFlags { get; set; } = [];

    public List<DietaryPreference> DietaryPreferences { get; set; } = [];
    public List<Allergy> Allergies { get; set; } = [];
}

public sealed class DietaryPreference : Entity
{
    public Guid UserProfileId { get; set; }
    public required string Code { get; set; } // e.g. "halal", "lactose_free", "no_pork"
}

public sealed class Allergy : Entity
{
    public Guid UserProfileId { get; set; }
    public required string Allergen { get; set; } // e.g. "peanut", "gluten"
}

public enum CalculationTrigger
{
    ProfileUpdated,
    ManualRecalculation,
    WeeklyReviewAccepted,

    /// <summary>Premium started or ended, so the macro strategy in use changed (e.g. back to Balanced).</summary>
    MembershipChanged,
}

/// <summary>Immutable record of every calculation: date, formula and rule versions, and the exact inputs.</summary>
public sealed class NutritionCalculationHistory : Entity
{
    public Guid UserId { get; set; }
    public DateTimeOffset CalculatedAt { get; set; }
    public CalculationTrigger Trigger { get; set; }
    public required string CalculationMethod { get; set; }
    public required string CalculationVersion { get; set; }
    public required string RuleSetVersion { get; set; }
    public bool RuleSetClinicallyReviewed { get; set; }
    public SafetyStatus SafetyStatus { get; set; }

    /// <summary>Serialized <see cref="NutritionCalculationRequest"/>; encrypted at rest.</summary>
    public required string InputsJson { get; set; }

    /// <summary>Serialized result (targets, estimates, explanation codes); encrypted at rest.</summary>
    public required string ResultJson { get; set; }
}

public sealed class NutritionTarget : Entity
{
    public Guid UserId { get; set; }
    public Guid CalculationId { get; set; }
    public bool IsCurrent { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public SafetyStatus SafetyStatus { get; set; }
    public int AcceptedReviewAdjustmentKcal { get; set; }
    public int? DailyCalories { get; set; }
    public int? MinimumCaloriesInRange { get; set; }
    public int? MaximumCaloriesInRange { get; set; }
    public int? ProteinGrams { get; set; }
    public int? CarbohydrateGrams { get; set; }
    public int? FatGrams { get; set; }
    public int? FibreGrams { get; set; }
}

/// <summary>Where nutrition values come from. Only verified sources are presented as verified values.</summary>
public sealed class FoodSource : Entity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Url { get; set; }
    public bool IsVerified { get; set; }
    public string? Attribution { get; set; }

    /// <summary>For imported datasets: the version currently loaded (e.g. "2025-11-03").</summary>
    public string? DatasetVersion { get; set; }
}

public static class FoodSources
{
    public const string UsdaCode = "usda-fdc";
    public const string UserCode = "user";
    public const string CiqualCode = "ciqual";
    public const string TacoCode = "taco";
    public const string OpenFoodFactsCode = "openfoodfacts";
    public static readonly Guid UsdaId = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    public static readonly Guid UserId = Guid.Parse("0193a000-0000-7000-8000-000000000002");
    public static readonly Guid CiqualId = Guid.Parse("0193a000-0000-7000-8000-000000000003");
    public static readonly Guid TacoId = Guid.Parse("0193a000-0000-7000-8000-000000000004");
    public static readonly Guid OpenFoodFactsId = Guid.Parse("0193a000-0000-7000-8000-000000000005");
    public const string UsdaName = "USDA FoodData Central";
    public const string UserName = "User-entered";
    public const string CiqualName = "Ciqual (ANSES, France)";
    public const string TacoName = "TACO (NEPA/UNICAMP, Brasil)";
    public const string OpenFoodFactsName = "Open Food Facts";

    public static Guid IdFor(string code) => code switch
    {
        UsdaCode => UsdaId, UserCode => UserId, CiqualCode => CiqualId, TacoCode => TacoId, OpenFoodFactsCode => OpenFoodFactsId,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown food source."),
    };
}

public sealed class Food : Entity
{
    public Guid FoodSourceId { get; set; }
    public FoodSource? Source { get; set; }
    public required string SourceFoodId { get; set; }
    public string? SourceDataType { get; set; }
    public required string Name { get; set; }

    /// <summary>The name in the source's other language (Ciqual: French; Open Food Facts: local product name).</summary>
    public string? AlternateName { get; set; }
    public string? Brand { get; set; }

    /// <summary>Nutrient amounts are per 100 of this unit (g, or ml for drinks labelled per 100 ml).</summary>
    public BaseUnit BaseUnit { get; set; } = BaseUnit.Gram;

    public string? Barcode { get; set; }
    public double? ServingSizeGrams { get; set; }
    public string? ServingDescription { get; set; }

    /// <summary>Set for user-entered foods; these are never shown as verified database values.</summary>
    public Guid? CreatedByUserId { get; set; }

    public DateTimeOffset RetrievedAt { get; set; }
    public DateTimeOffset? PortionsRetrievedAt { get; set; }
    public List<FoodNutrient> Nutrients { get; set; } = [];
    public List<FoodPortion> Portions { get; set; } = [];
}

public enum NutrientKind
{
    EnergyKcal,
    Protein,
    Carbohydrate,
    Fat,
    Fibre,
}

public sealed class FoodNutrient : Entity
{
    public Guid FoodId { get; set; }
    public NutrientKind Nutrient { get; set; }
    public double AmountPer100g { get; set; }
}

/// <summary>A standard portion from the database ("1 cup", "1 slice"), in the food's base unit.</summary>
public sealed class FoodPortion : Entity
{
    public Guid FoodId { get; set; }
    public required string Description { get; set; }
    public double AmountInBaseUnit { get; set; }
}

public enum MealType
{
    Breakfast,
    Lunch,
    Dinner,
    Snack,
}

public sealed class Meal : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public MealType Type { get; set; }
    public List<MealItem> Items { get; set; } = [];
}

/// <summary>A logged portion. Nutrient values are a snapshot for this portion so later database
/// updates never rewrite history; users can correct them (IsUserCorrected).</summary>
public sealed class MealItem : Entity
{
    public Guid MealId { get; set; }
    public Guid? FoodId { get; set; }
    public required string FoodName { get; set; }

    /// <summary>Source name snapshot for attribution, e.g. "USDA FoodData Central".</summary>
    public required string Source { get; set; }
    public bool IsVerifiedSource { get; set; }

    /// <summary>What the user entered: amount + unit (+ portion), and the resulting base amount.</summary>
    public double Quantity { get; set; }
    public QuantityUnit QuantityUnit { get; set; } = QuantityUnit.Gram;
    public string? PortionDescription { get; set; }

    /// <summary>Amount in the food's base unit (g or ml). Kept as "Grams" for compatibility.</summary>
    public double Grams { get; set; }
    public BaseUnit BaseUnit { get; set; } = BaseUnit.Gram;

    public EntryMethod EntryMethod { get; set; } = EntryMethod.Search;
    public CookingMethod CookingMethod { get; set; } = CookingMethod.Unknown;

    /// <summary>True when the portion came from a photo estimate the user accepted without changing.</summary>
    public bool PortionIsEstimate { get; set; }
    public double Calories { get; set; }
    public double ProteinGrams { get; set; }
    public double CarbohydrateGrams { get; set; }
    public double FatGrams { get; set; }
    public double FibreGrams { get; set; }
    public bool IsUserCorrected { get; set; }
}

/// <summary>
/// An uploaded meal photo. The image is encrypted on disk, used only to suggest items, and deleted as
/// soon as the meal is confirmed or when it expires. The row remains (without the image) for history.
/// </summary>
public sealed class MealPhoto : Entity
{
    public Guid UserId { get; set; }
    public Guid? MealId { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }

    /// <summary>Random storage key; contains no user information. Null once the image is deleted.</summary>
    public string? StorageKey { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ImageDeletedAt { get; set; }

    /// <summary>Serialized AI suggestion; encrypted at rest.</summary>
    public string? AnalysisJson { get; set; }
}

/// <summary>One confirmed save, keyed by a client-generated idempotency key, so retries can't duplicate a meal.</summary>
/// <summary>A meal the user saved to log again in one tap ("My usual breakfast"). Items are snapshots.</summary>
public sealed class FavouriteMeal : Entity
{
    public Guid UserId { get; set; }
    public required string Name { get; set; }
    public List<FavouriteMealItem> Items { get; set; } = [];
}

public sealed class FavouriteMealItem : Entity
{
    public Guid FavouriteMealId { get; set; }
    public int Position { get; set; }
    public Guid? FoodId { get; set; }
    public required string FoodName { get; set; }
    public required string Source { get; set; }
    public bool IsVerifiedSource { get; set; }
    public double Quantity { get; set; }
    public QuantityUnit QuantityUnit { get; set; } = QuantityUnit.Gram;
    public string? PortionDescription { get; set; }
    public double Grams { get; set; }
    public BaseUnit BaseUnit { get; set; } = BaseUnit.Gram;
    public CookingMethod CookingMethod { get; set; } = CookingMethod.Unknown;
    public bool PortionIsEstimate { get; set; }
    public double Calories { get; set; }
    public double ProteinGrams { get; set; }
    public double CarbohydrateGrams { get; set; }
    public double FatGrams { get; set; }
    public double FibreGrams { get; set; }
    public bool IsUserCorrected { get; set; }
}

public sealed class MealSubmission : Entity
{
    public Guid UserId { get; set; }
    public required string IdempotencyKey { get; set; }
    public Guid MealId { get; set; }
    public required string ResponseJson { get; set; }
}

/// <summary>The user's chosen time-restricted eating schedule. Optional; never changes calorie targets.</summary>
public sealed class FastingPlan : Entity
{
    public Guid UserId { get; set; }
    public FastingProtocol Protocol { get; set; }

    /// <summary>When the eating window usually opens, in the user's local time (e.g. 12:00).</summary>
    public TimeOnly EatingWindowStart { get; set; } = new(12, 0);
    public bool Active { get; set; } = true;
    public required string RulesVersion { get; set; }
}

public enum FastEndReason
{
    Completed,
    EndedEarly,
    AutoStopped,
    SafetyStopped,
}

public sealed class FastingSession : Entity
{
    public Guid UserId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public int TargetHours { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public FastEndReason? EndReason { get; set; }
}

/// <summary>Premium access, kept in sync from RevenueCat webhooks. Premium while ExpiresAt is in the future.</summary>
public sealed class Membership : Entity
{
    public Guid UserId { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public string? ProductId { get; set; }
    public string? Store { get; set; }
    public string? Environment { get; set; }

    /// <summary>"RevenueCat" or "Test" (development only).</summary>
    public required string Source { get; set; }

    /// <summary>Timestamp of the newest event applied; older events arriving late are ignored.</summary>
    public DateTimeOffset? LastEventAt { get; set; }
}

/// <summary>RevenueCat webhook events already processed (delivery is at-least-once).</summary>
public sealed class MembershipEvent
{
    public required string EventId { get; set; }
    public Guid? UserId { get; set; }
    public required string Type { get; set; }
    public string? Environment { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>
/// One AI interaction in the usage ledger. A row is reserved before the AI is called and completed, failed or declined
/// afterwards; only <see cref="AiInteractionStatus.Completed"/> rows consume quota (plus fresh reservations while the
/// call runs). Rows are never deleted while the account exists, so usage is auditable.
/// </summary>
public sealed class AiInteraction
{
    /// <summary>The interaction id.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public AiFeature Feature { get; set; }

    /// <summary>Idempotency key: the client's <c>Idempotency-Key</c> header, or one generated by the server. Unique per user.</summary>
    public required string RequestId { get; set; }

    /// <summary>SHA-256 of the feature and request payload, so a reused key with a different request is rejected.</summary>
    public required string Fingerprint { get; set; }

    public AiInteractionStatus Status { get; set; }

    /// <summary>The plan the interaction was charged to. Only Free-plan rows draw on the lifetime free pool.</summary>
    public MembershipPlan Plan { get; set; }

    /// <summary>Keyed hash of the client network (never the raw IP), for the per-network free cap.</summary>
    public string? NetworkHash { get; set; }

    /// <summary>Why the interaction did not complete (e.g. <c>ai_unavailable</c>), for audit.</summary>
    public string? FailureCode { get; set; }

    /// <summary>How many times this request was attempted (retries after a failure reuse the row).</summary>
    public int Attempts { get; set; } = 1;

    /// <summary>The returned result (encrypted), replayed for retries with the same key; cleared after the replay window.</summary>
    public string? ResponseJson { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the latest attempt reserved quota.</summary>
    public DateTimeOffset ReservedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class DiaryDayStatus : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public bool MarkedComplete { get; set; }
}

/// <summary>
/// Luma Academy progress (schema "learning"): which lessons a person finished and their quiz scores. Lesson content is
/// not stored here; it ships with the API.
/// </summary>
public sealed class LessonProgress : Entity
{
    public Guid UserId { get; set; }
    public required string LessonId { get; set; }
    public DateTimeOffset CompletedAt { get; set; }

    /// <summary>Null for lessons without a quiz.</summary>
    public int? BestScore { get; set; }
    public int? LastScore { get; set; }
    public int? QuizTotal { get; set; }
    public int Attempts { get; set; }
}

public sealed class WeightEntry : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public double WeightKg { get; set; }
}

public sealed class ActivityEntry : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public required string ActivityType { get; set; }
    public int Minutes { get; set; }
}

public sealed class WellbeingEntry : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public int Energy { get; set; }
    public int Hunger { get; set; }
    public int Mood { get; set; }
}

/// <summary>Body measurements for one day, stored in centimetres. Every field is optional: people record what they want.</summary>
public sealed class BodyMeasurement : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public double? WaistCm { get; set; }
    public double? HipsCm { get; set; }
    public double? NeckCm { get; set; }
    public double? ChestCm { get; set; }
    public double? ThighCm { get; set; }
    public double? ArmCm { get; set; }
}

/// <summary>Optional daily habits entered by hand. Null means "not recorded", never zero.</summary>
public sealed class HabitEntry : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public int? WaterMl { get; set; }
    public int? SleepMinutes { get; set; }
    public int? Steps { get; set; }
}

public enum ReviewDecision
{
    NoActionNeeded,
    Pending,
    Accepted,
    Rejected,
    Superseded,
}

public sealed class WeeklyProgressReview : Entity
{
    public Guid UserId { get; set; }
    public Guid TargetId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public WeeklyReviewStatus Status { get; set; }
    public ReviewDecision Decision { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public int? ProposedDeltaKcal { get; set; }
    public int? ProposedAdjustmentKcal { get; set; }
    public int? ProposedDailyCalories { get; set; }
    public required string ReviewVersion { get; set; }
    public required string RuleSetVersion { get; set; }

    /// <summary>Serialized review result; encrypted at rest.</summary>
    public required string ResultJson { get; set; }
}

/// <summary>Who did what to health data, and when. Contains no health values.</summary>
public sealed class AuditEvent
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public required string Action { get; set; }
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public DateTimeOffset At { get; set; }
}

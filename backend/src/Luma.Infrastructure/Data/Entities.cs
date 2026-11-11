using Luma.Nutrition;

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
public sealed class UserProfile : Entity
{
    public Guid UserId { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public double? HeightCm { get; set; }
    public double? CurrentWeightKg { get; set; }
    public PhysiologicalCalculationProfile? PhysiologicalProfile { get; set; }
    public ActivityLevel? ActivityLevel { get; set; }
    public PrimaryGoal? PrimaryGoal { get; set; }
    public double? TargetWeightKg { get; set; }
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

public static class FoodSources
{
    public const string Usda = "USDA FoodData Central";
    public const string User = "User-entered";
}

public sealed class Food : Entity
{
    public required string Source { get; set; }
    public required string SourceFoodId { get; set; }
    public string? SourceDataType { get; set; }
    public required string Name { get; set; }
    public string? Brand { get; set; }
    public double? ServingSizeGrams { get; set; }
    public string? ServingDescription { get; set; }

    /// <summary>Set for user-entered foods; these are never shown as verified database values.</summary>
    public Guid? CreatedByUserId { get; set; }

    public DateTimeOffset RetrievedAt { get; set; }
    public List<FoodNutrient> Nutrients { get; set; } = [];

    public bool IsVerifiedSource => Source == FoodSources.Usda;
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
    public required string Source { get; set; }
    public double Grams { get; set; }
    public double Calories { get; set; }
    public double ProteinGrams { get; set; }
    public double CarbohydrateGrams { get; set; }
    public double FatGrams { get; set; }
    public double FibreGrams { get; set; }
    public bool IsUserCorrected { get; set; }
}

public sealed class DiaryDayStatus : Entity
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public bool MarkedComplete { get; set; }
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

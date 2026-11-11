namespace Luma.Nutrition;

/// <summary>
/// The canonical (metric) profile the engine calculates from. Every physiological field is
/// nullable: a missing value is reported as missing, never replaced with an assumed one.
/// </summary>
public sealed record NutritionProfile
{
    public DateOnly? DateOfBirth { get; init; }
    public double? HeightCm { get; init; }
    public double? WeightKg { get; init; }
    public PhysiologicalCalculationProfile? PhysiologicalProfile { get; init; }
    public ActivityLevel? ActivityLevel { get; init; }
    public PrimaryGoal? PrimaryGoal { get; init; }
    public double? TargetWeightKg { get; init; }
    public MacroPreference MacroPreference { get; init; } = MacroPreference.Balanced;
    public DietaryPattern DietaryPattern { get; init; } = DietaryPattern.Omnivore;

    /// <summary>True only once the user has answered the safety questionnaire. An empty flag list
    /// without a completed questionnaire means "unknown", not "no risks".</summary>
    public bool SafetyQuestionnaireCompleted { get; init; }

    public IReadOnlyCollection<SafetyFlag> SafetyFlags { get; init; } = [];
}

public sealed record NutritionCalculationRequest
{
    public required NutritionProfile Profile { get; init; }

    /// <summary>Net change in kcal from weekly reviews the user has accepted. Still bounded by the
    /// rule set and by every safety floor.</summary>
    public int AcceptedReviewAdjustmentKcal { get; init; }
}

public sealed record ValidationError(string Field, string Code);

public sealed record NutritionTargetValues
{
    public required int DailyCalories { get; init; }
    public required int MinimumCaloriesInRange { get; init; }
    public required int MaximumCaloriesInRange { get; init; }
    public required int ProteinGrams { get; init; }
    public required int CarbohydrateGrams { get; init; }
    public required int FatGrams { get; init; }
    public required int FibreGrams { get; init; }
}

public sealed record EnergyEstimates(int BmrKcal, int TdeeKcal, double ActivityFactor);

public sealed record NutritionCalculationResult
{
    public required SafetyStatus SafetyStatus { get; init; }
    public NutritionTargetValues? Target { get; init; }

    /// <summary>Estimates used to derive the target. BMR is an estimate of resting needs and is
    /// never itself an intake recommendation.</summary>
    public EnergyEstimates? Estimates { get; init; }

    public required string CalculationMethod { get; init; }
    public required string CalculationVersion { get; init; }
    public required string RuleSetVersion { get; init; }
    public required bool RuleSetClinicallyReviewed { get; init; }
    public required DateTimeOffset CalculatedAt { get; init; }
    public required IReadOnlyList<ExplanationItem> Explanation { get; init; }
    public IReadOnlyList<ValidationError> ValidationErrors { get; init; } = [];
    public IReadOnlyList<string> MissingFields { get; init; } = [];

    /// <summary>The exact inputs used, stored for auditability.</summary>
    public required NutritionCalculationRequest Inputs { get; init; }
}

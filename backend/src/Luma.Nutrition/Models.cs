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

    /// <summary>Optional reference weight for protein (e.g. agreed with a professional). Validated; when absent the
    /// engine derives one (current weight, or adjusted body weight above the obesity BMI threshold).</summary>
    public double? ReferenceWeightKg { get; init; }

    /// <summary>Optional. Personalises protein within the validated range; never changes energy.</summary>
    public ExerciseType? ExerciseType { get; init; }

    /// <summary>Planned exercise sessions per week (0-14). Optional.</summary>
    public int? ExerciseSessionsPerWeek { get; init; }

    /// <summary>A preference chooses a starting point inside validated ranges. It never changes energy,
    /// floors or safety rules.</summary>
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

    /// <summary>The validated macro result: basis, percentages, reference status and flags. Null when no target
    /// was produced (and in results stored before calculation version 1.1.0).</summary>
    public MacroCalculationResult? Macros { get; init; }

    /// <summary>The exact inputs used, stored for auditability.</summary>
    public required NutritionCalculationRequest Inputs { get; init; }
}

/// <summary>What protein was based on. Stored so every protein target can be audited.</summary>
public sealed record ProteinBasis
{
    public required double ReferenceWeightKg { get; init; }
    public required ReferenceWeightMethod Method { get; init; }

    /// <summary>g/kg from the chosen preference.</summary>
    public required double BaseGramsPerKg { get; init; }

    /// <summary>g/kg after age and exercise personalisation, before the validated maximum.</summary>
    public required double PersonalisedGramsPerKg { get; init; }

    /// <summary>g/kg actually used (protein grams / reference weight, 2 dp).</summary>
    public required double AppliedGramsPerKg { get; init; }

    /// <summary>Explanation codes describing why this weight and factor were used.</summary>
    public required IReadOnlyList<string> Rationale { get; init; }
}

/// <summary>Protein above the standard validated maximum is never applied automatically; it is offered as a
/// review item for active users.</summary>
public sealed record ProteinReview(double SuggestedGramsPerKg, int SuggestedProteinGrams, string ReasonCode);

public sealed record PercentRange(double Minimum, double Maximum, string Source);

/// <summary>
/// The validated macro result. It is the only macro data the AI Coach and the clients use; nothing downstream
/// may change it. Percentages are of the daily calorie target.
/// </summary>
public sealed record MacroCalculationResult
{
    public required MacroPreference Strategy { get; init; }
    public required int EnergyKcal { get; init; }
    public required int ProteinGrams { get; init; }
    public required int FatGrams { get; init; }
    public required int CarbohydrateGrams { get; init; }

    /// <summary>Tracked separately from the three energy macros (fixed daily amount).</summary>
    public required int FibreGrams { get; init; }

    /// <summary>4 x protein + 4 x carbohydrate + 9 x fat.</summary>
    public required int MacroEnergyKcal { get; init; }
    public required double ProteinPercentOfEnergy { get; init; }
    public required double FatPercentOfEnergy { get; init; }
    public required double CarbohydratePercentOfEnergy { get; init; }
    public required ProteinBasis ProteinBasis { get; init; }
    public required double ConfiguredFatPercentOfEnergy { get; init; }
    public required PercentRange CarbohydrateReferencePercent { get; init; }
    public required MacroReferenceStatus ReferenceStatus { get; init; }

    /// <summary>False when the distribution is outside the reference and no validated alternative fits. Clients
    /// and the coach must then present the grams as references, not targets.</summary>
    public required bool IsPrescriptive { get; init; }
    public required bool ProfessionalReviewRecommended { get; init; }
    public required IReadOnlyList<string> Flags { get; init; }
    public required IReadOnlyList<string> AlternativesApplied { get; init; }
    public ProteinReview? ProteinReview { get; init; }
}

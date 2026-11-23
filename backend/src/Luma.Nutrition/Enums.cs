namespace Luma.Nutrition;

public enum MeasurementSystem
{
    Metric,
    Imperial,
}

/// <summary>
/// The physiological input used only to select the Mifflin-St Jeor equation constant.
/// It is optional; without it no calorie estimate is produced (we never guess or average).
/// </summary>
public enum PhysiologicalCalculationProfile
{
    Male,
    Female,
}

public enum ActivityLevel
{
    Sedentary,
    LightlyActive,
    ModeratelyActive,
    VeryActive,
    ExtraActive,
}

public enum PrimaryGoal
{
    LoseWeight,
    MaintainWeight,
    GainWeight,
    ImproveEatingHabits,

    /// <summary>Lose fat while keeping or building muscle: a small deficit, protein at the top of the validated
    /// range, and strength training. Weight changes slowly by design.</summary>
    BodyRecomposition,
}

public enum MacroPreference
{
    Balanced,
    HigherProtein,
    LowerCarbohydrate,
    HigherCarbohydrate,
}

/// <summary>Main type of planned exercise. Used only to personalise protein within the validated range.</summary>
public enum ExerciseType
{
    None,
    Endurance,
    Strength,
    Mixed,
}

/// <summary>Which weight protein was based on (stored with every calculation).</summary>
public enum ReferenceWeightMethod
{
    /// <summary>Current weight; used only when BMI is at or below the obesity threshold.</summary>
    CurrentWeight,

    /// <summary>Adjusted body weight; used when BMI is above the obesity threshold.</summary>
    AdjustedBodyWeight,

    /// <summary>A validated reference weight entered on the profile (e.g. agreed with a professional).</summary>
    Provided,
}

/// <summary>How the carbohydrate share compares with the EFSA reference intake range (reference only).</summary>
public enum MacroReferenceStatus
{
    /// <summary>The configured distribution falls inside the reference range.</summary>
    WithinReference,

    /// <summary>A validated alternative (fat and/or protein inside their own ranges) was applied and is explained.</summary>
    AdjustedWithinRules,

    /// <summary>No validated alternative fits. Values are shown as non-prescriptive references and
    /// professional review is recommended.</summary>
    OutsideReference,
}

public enum DietaryPattern
{
    Omnivore,
    Pescatarian,
    Vegetarian,
    Vegan,
}

/// <summary>Self-reported safety flags collected by the onboarding safety questionnaire.</summary>
public enum SafetyFlag
{
    Pregnant,
    Breastfeeding,
    EatingDisorderHistory,
    DiabetesOnGlucoseLoweringMedication,
    ChronicKidneyDisease,
    RecentBariatricSurgery,
    OtherConditionRequiringIndividualCare,
}

public enum SafetyStatus
{
    /// <summary>A target was generated.</summary>
    Approved,

    /// <summary>No automated calorie target; professional guidance recommended.</summary>
    ReferralRecommended,

    /// <summary>Required information is missing; no values were invented.</summary>
    InsufficientData,

    /// <summary>The input failed validation.</summary>
    InvalidInput,
}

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
}

public enum MacroPreference
{
    Balanced,
    HigherProtein,
    LowerCarbohydrate,
    HigherCarbohydrate,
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

namespace Luma.Nutrition;

/// <summary>
/// Every threshold the engine uses. Loaded from configuration ("NutritionRules") so values can be
/// changed and versioned without code changes. Each calculation stores <see cref="Version"/>.
///
/// IMPORTANT: the default values are an engineering starting point drawn from widely published
/// guidance. They have NOT been clinically reviewed. <see cref="ClinicallyReviewed"/> must stay
/// false until a registered dietitian or clinician has approved this rule set; the API exposes the
/// flag so clients can show that targets are provisional.
/// See docs/nutrition-calculation-assumptions.md for the source of each value.
/// </summary>
public sealed class NutritionRuleSet
{
    public string Version { get; set; } = "2026.11.0-draft";
    public bool ClinicallyReviewed { get; set; }
    public string? ReviewedBy { get; set; }
    public DateOnly? ReviewedOn { get; set; }

    // --- Eligibility ---------------------------------------------------------------
    /// <summary>Below this age no automated calorie target is produced (adult equations do not apply).</summary>
    public int MinimumAgeYears { get; set; } = 18;

    /// <summary>Above this age automated weight-loss deficits are not produced.</summary>
    public int MaximumAgeForAutomatedWeightLossYears { get; set; } = 80;

    public int MaximumPlausibleAgeYears { get; set; } = 120;

    /// <summary>Any of these flags blocks automated calorie targets and triggers a referral message.</summary>
    public List<SafetyFlag> ReferralFlags { get; set; } =
    [
        SafetyFlag.Pregnant,
        SafetyFlag.Breastfeeding,
        SafetyFlag.EatingDisorderHistory,
        SafetyFlag.DiabetesOnGlucoseLoweringMedication,
        SafetyFlag.ChronicKidneyDisease,
        SafetyFlag.RecentBariatricSurgery,
        SafetyFlag.OtherConditionRequiringIndividualCare,
    ];

    /// <summary>A current BMI below this blocks weight loss; a target weight below it is not accepted.</summary>
    public double MinimumBmiForWeightLoss { get; set; } = 18.5;

    // --- Plausibility limits for input validation ---------------------------------
    public double MinimumHeightCm { get; set; } = 120;
    public double MaximumHeightCm { get; set; } = 230;
    public double MinimumWeightKg { get; set; } = 30;
    public double MaximumWeightKg { get; set; } = 300;

    // --- Energy -------------------------------------------------------------------
    public Dictionary<ActivityLevel, double> ActivityFactors { get; set; } = new()
    {
        [ActivityLevel.Sedentary] = 1.2,
        [ActivityLevel.LightlyActive] = 1.375,
        [ActivityLevel.ModeratelyActive] = 1.55,
        [ActivityLevel.VeryActive] = 1.725,
        [ActivityLevel.ExtraActive] = 1.9,
    };

    /// <summary>Weight-loss deficit as a fraction of TDEE, capped by <see cref="MaximumWeightLossDeficitKcal"/>.</summary>
    public double WeightLossDeficitFraction { get; set; } = 0.15;
    public int MaximumWeightLossDeficitKcal { get; set; } = 500;

    public double WeightGainSurplusFraction { get; set; } = 0.10;
    public int MaximumWeightGainSurplusKcal { get; set; } = 300;

    /// <summary>Absolute floor for any automated target, per calculation profile.</summary>
    public Dictionary<PhysiologicalCalculationProfile, int> MinimumDailyCalories { get; set; } = new()
    {
        [PhysiologicalCalculationProfile.Female] = 1200,
        [PhysiologicalCalculationProfile.Male] = 1500,
    };

    /// <summary>When true, a target is never set below the estimated BMR.</summary>
    public bool NeverBelowEstimatedBmr { get; set; } = true;

    /// <summary>Total accepted weekly-review adjustment allowed, in either direction.</summary>
    public int MaximumCumulativeReviewAdjustmentKcal { get; set; } = 300;

    public int CalorieRoundingKcal { get; set; } = 10;

    // --- Flexible range -----------------------------------------------------------
    public double RangeFractionBelowTarget { get; set; } = 0.05;
    public double RangeFractionAboveTarget { get; set; } = 0.05;

    /// <summary>For weight loss the upper end of the range never exceeds estimated maintenance.</summary>
    public bool CapRangeAtMaintenanceForWeightLoss { get; set; } = true;

    // --- Macronutrients -----------------------------------------------------------
    public Dictionary<MacroPreference, MacroDistributionRule> MacroDistributions { get; set; } = new()
    {
        [MacroPreference.Balanced] = new() { ProteinGramsPerKg = 1.2, FatFractionOfEnergy = 0.30 },
        [MacroPreference.HigherProtein] = new() { ProteinGramsPerKg = 1.6, FatFractionOfEnergy = 0.30 },
        [MacroPreference.LowerCarbohydrate] = new() { ProteinGramsPerKg = 1.4, FatFractionOfEnergy = 0.40, MinimumCarbohydrateGrams = 100 },
        [MacroPreference.HigherCarbohydrate] = new() { ProteinGramsPerKg = 1.0, FatFractionOfEnergy = 0.25 },
    };

    /// <summary>Above this BMI, protein is based on an adjusted reference weight (see assumptions doc).</summary>
    public double ProteinAdjustedWeightBmiThreshold { get; set; } = 30;

    public double FibreGramsPer1000Kcal { get; set; } = 14;

    public const double KcalPerGramProtein = 4;
    public const double KcalPerGramCarbohydrate = 4; // includes fibre, US label convention
    public const double KcalPerGramFat = 9;
}

public sealed class MacroDistributionRule
{
    public double ProteinGramsPerKg { get; set; }
    public double MaximumProteinFractionOfEnergy { get; set; } = 0.35;
    public double FatFractionOfEnergy { get; set; }
    public double MinimumFatFractionOfEnergy { get; set; } = 0.20;
    public int MinimumCarbohydrateGrams { get; set; } = 130;
}

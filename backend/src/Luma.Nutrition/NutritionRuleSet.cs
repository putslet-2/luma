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
    public string Version { get; set; } = "2026.11.4-draft";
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

    // --- Healthy goal-weight range (guidance only; never blocks or changes a target) -----
    /// <summary>Adults: the WHO "normal weight" BMI band (18.5–24.9).</summary>
    public double HealthyBmiAdultMinimum { get; set; } = 18.5;
    public double HealthyBmiAdultMaximum { get; set; } = 24.9;

    /// <summary>From this age the older-adult band applies (Lipschitz 1994, used by Brazil's Ministry of Health /
    /// SISVAN for people aged 60 and over).</summary>
    public int OlderAdultFromAgeYears { get; set; } = 60;
    public double HealthyBmiOlderAdultMinimum { get; set; } = 22;
    public double HealthyBmiOlderAdultMaximum { get; set; } = 27;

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
    /// <summary>2026.11.4: 20 % (was 15 %), still capped at 500 kcal and never below the floors.</summary>
    public double WeightLossDeficitFraction { get; set; } = 0.20;
    public int MaximumWeightLossDeficitKcal { get; set; } = 500;

    /// <summary>Body recomposition: a smaller deficit than weight loss (fraction of TDEE, capped), so training can
    /// be supported while fat is lost slowly. All weight-loss safety rules apply to it too. 2026.11.3: 10 % (the
    /// common "slow weight loss" setting), capped at 300 kcal.</summary>
    public double RecompositionDeficitFraction { get; set; } = 0.10;
    public int MaximumRecompositionDeficitKcal { get; set; } = 300;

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

    // --- Macronutrients (Balanced Macro Personalization Engine, spec v1.1) ---------------
    /// <summary>Starting point per preference. Every value must sit inside the validated ranges below;
    /// a configuration outside them is rejected as an unsupported combination, never calculated.</summary>
    public Dictionary<MacroPreference, MacroDistributionRule> MacroDistributions { get; set; } = new()
    {
        // 2026.11.4: protein 2.2 g/kg (about 1 g/lb) of reference weight for everyone, decided by the product owner.
        // When calories are too low to fit it with minimum fat and the carbohydrate reference, validated alternatives
        // lower it (never below the minimum) and say so.
        [MacroPreference.Balanced] = new() { ProteinGramsPerKg = 2.2, FatFractionOfEnergy = 0.30 },
        [MacroPreference.HigherProtein] = new() { ProteinGramsPerKg = 2.2, FatFractionOfEnergy = 0.30 },
        [MacroPreference.LowerCarbohydrate] = new() { ProteinGramsPerKg = 2.2, FatFractionOfEnergy = 0.35 },
        [MacroPreference.HigherCarbohydrate] = new() { ProteinGramsPerKg = 2.2, FatFractionOfEnergy = 0.25 },
    };

    /// <summary>Validated protein range for adults pursuing weight management (g per kg reference weight).</summary>
    public double ProteinGramsPerKgMinimum { get; set; } = 1.2;
    public double ProteinGramsPerKgMaximum { get; set; } = 2.2; // 1.6 until 2026.11.3

    /// <summary>Body recomposition starts protein here (g/kg reference weight). It must sit inside the validated range
    /// above; anything else is an unsupported combination.</summary>
    public double RecompositionProteinGramsPerKg { get; set; } = 2.2;

    /// <summary>Above the standard maximum, active users get a review item up to this value; it is never
    /// applied automatically.</summary>
    public double ProteinGramsPerKgMaximumWithReview { get; set; } = 2.2; // equal to the maximum: no review path above it

    /// <summary>Personalisation: added to the preference's g/kg from this age (older adults).</summary>
    public int OlderAdultAgeYears { get; set; } = 65;
    public double OlderAdultProteinIncrementGramsPerKg { get; set; } = 0.2;

    /// <summary>Personalisation: added to the preference's g/kg for regular exercise of each type.</summary>
    public Dictionary<ExerciseType, double> ExerciseProteinIncrementGramsPerKg { get; set; } = new()
    {
        [ExerciseType.None] = 0,
        [ExerciseType.Endurance] = 0.1,
        [ExerciseType.Mixed] = 0.2,
        [ExerciseType.Strength] = 0.3,
    };

    /// <summary>Exercise only personalises protein at this frequency or more.</summary>
    public int MinimumExerciseSessionsPerWeekForProtein { get; set; } = 2;
    public int MaximumExerciseSessionsPerWeek { get; set; } = 14;

    /// <summary>Obesity threshold: above this BMI, current weight is never used for protein.</summary>
    public double ProteinAdjustedWeightBmiThreshold { get; set; } = 30;

    /// <summary>Adjusted body weight = weight at this BMI + factor x (current - that weight).</summary>
    public double AdjustedWeightReferenceBmi { get; set; } = 25;
    public double AdjustedWeightExcessFactor { get; set; } = 0.25;

    /// <summary>A provided reference weight must give a BMI in this range for the user's height.</summary>
    public double ReferenceWeightMinimumBmi { get; set; } = 18.5;
    public double ReferenceWeightMaximumBmi { get; set; } = 30;

    /// <summary>Validated fat range (fraction of energy). Default per preference above; Balanced = 30 %.</summary>
    public double FatFractionOfEnergyMinimum { get; set; } = 0.20;

    /// <summary>2026.11.3: fat is never below this many grams per kg of reference weight (about 0.25 g/lb), whatever
    /// the share of energy. 0 turns the check off.</summary>
    public double FatMinimumGramsPerKg { get; set; } = 0.5;
    public double FatFractionOfEnergyMaximum { get; set; } = 0.35;

    /// <summary>EFSA reference intake range for carbohydrate (fraction of energy). Used as a reference only.</summary>
    public double CarbohydrateReferenceMinimumFraction { get; set; } = 0.45;
    public double CarbohydrateReferenceMaximumFraction { get; set; } = 0.60;
    public string CarbohydrateReferenceSource { get; set; } = "EFSA Dietary Reference Values (2010), RI 45-60 % energy";

    /// <summary>When true, a carbohydrate share outside the reference may be corrected by moving fat, then protein,
    /// only within their validated ranges. Every step is explained. When false (or no step fits), the macros are
    /// shown as non-prescriptive references and professional review is recommended.</summary>
    public bool AllowValidatedAlternativeDistribution { get; set; } = true;

    /// <summary>Daily fibre target (EFSA adequate intake for adults), independent of energy and macros.</summary>
    public int FibreGramsPerDay { get; set; } = 25;

    public const double KcalPerGramProtein = 4;
    public const double KcalPerGramCarbohydrate = 4; // total carbohydrate incl. fibre, US label convention
    public const double KcalPerGramFat = 9;
}

public sealed class MacroDistributionRule
{
    /// <summary>Starting protein factor (g/kg reference weight); must be within the validated protein range.</summary>
    public double ProteinGramsPerKg { get; set; }

    /// <summary>Starting fat share of energy; must be within the validated fat range.</summary>
    public double FatFractionOfEnergy { get; set; }
}

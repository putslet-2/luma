using System.Globalization;

namespace Luma.Nutrition;

public interface INutritionCalculationService
{
    NutritionCalculationResult Calculate(NutritionCalculationRequest request);
}

/// <summary>
/// Pure calculation service: no I/O, no persistence. The API stores the result it returns.
/// </summary>
public sealed class NutritionCalculationService(NutritionRuleSet rules, TimeProvider clock) : INutritionCalculationService
{
    public const string CalculationMethod = "MifflinStJeor1990 x ActivityFactor";
    public const string CalculationVersion = "1.4.0"; // 1.1.0: Balanced Macro Personalization Engine (spec v1.1); 1.2.0: body recomposition goal; 1.3.0: fat minimum per kg; 1.4.0: no review item when it can't suggest more

    public NutritionCalculationResult Calculate(NutritionCalculationRequest request)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var p = request.Profile;
        var explanation = new List<ExplanationItem>();

        NutritionCalculationResult Result(SafetyStatus status, NutritionTargetValues? target = null, EnergyEstimates? estimates = null,
            IReadOnlyList<ValidationError>? errors = null, IReadOnlyList<string>? missing = null, MacroCalculationResult? macros = null) => new()
        {
            SafetyStatus = status,
            Target = target,
            Estimates = estimates,
            Macros = macros,
            CalculationMethod = CalculationMethod,
            CalculationVersion = CalculationVersion,
            RuleSetVersion = rules.Version,
            RuleSetClinicallyReviewed = rules.ClinicallyReviewed,
            CalculatedAt = now,
            Explanation = explanation,
            ValidationErrors = errors ?? [],
            MissingFields = missing ?? [],
            Inputs = request,
        };

        // 1. Validate what was provided.
        var errors = Validate(p, today);
        if (errors.Count > 0)
        {
            explanation.Add(new("input_invalid"));
            return Result(SafetyStatus.InvalidInput, errors: errors);
        }

        // 2. Safety screening must be answered before anything else. Unknown is not "safe".
        if (!p.SafetyQuestionnaireCompleted)
        {
            explanation.Add(new("safety_questionnaire_required"));
            return Result(SafetyStatus.InsufficientData, missing: ["safetyQuestionnaire"]);
        }

        // 3. Safety rules that block any automated calorie target.
        int? age = p.DateOfBirth is { } dob ? AgeOn(dob, today) : null;
        if (age is { } a && a < rules.MinimumAgeYears)
        {
            explanation.Add(new("referral_under_minimum_age", ("minimumAge", rules.MinimumAgeYears)));
            return Result(SafetyStatus.ReferralRecommended);
        }

        var blockingFlags = p.SafetyFlags.Where(rules.ReferralFlags.Contains).Distinct().ToList();
        if (blockingFlags.Count > 0)
        {
            foreach (var flag in blockingFlags)
            {
                explanation.Add(new("referral_flag_" + ToSnake(flag.ToString())));
            }

            explanation.Add(new("referral_general_guidance"));
            return Result(SafetyStatus.ReferralRecommended);
        }

        // 4. Required information for an energy estimate. Nothing is assumed.
        var missingFields = new List<string>();
        if (p.DateOfBirth is null) missingFields.Add("dateOfBirth");
        if (p.HeightCm is null) missingFields.Add("height");
        if (p.WeightKg is null) missingFields.Add("currentWeight");
        if (p.PhysiologicalProfile is null) missingFields.Add("physiologicalCalculationProfile");
        if (p.ActivityLevel is null) missingFields.Add("activityLevel");
        if (p.PrimaryGoal is null) missingFields.Add("primaryGoal");
        if (missingFields.Count > 0)
        {
            // The calculation profile is optional ("prefer not to say"), so it isn't listed as something the person forgot;
            // the next sentence explains it instead. Field codes stay in MissingFields for the app.
            var toAsk = missingFields.Where(f => f != "physiologicalCalculationProfile").ToList();
            if (toAsk.Count > 0)
            {
                explanation.Add(new("insufficient_data_for_energy_estimate", ("fields", string.Join(",", toAsk))));
            }

            if (p.PhysiologicalProfile is null)
            {
                explanation.Add(new("physiological_profile_needed_for_equation"));
            }

            explanation.Add(new("non_calorie_guidance"));
            return Result(SafetyStatus.InsufficientData, missing: missingFields);
        }

        var heightCm = p.HeightCm!.Value;
        var weightKg = p.WeightKg!.Value;
        var profile = p.PhysiologicalProfile!.Value;
        var goal = p.PrimaryGoal!.Value;
        var ageYears = age!.Value;
        var bmi = Bmi(weightKg, heightCm);

        // 5. Goal-specific safety rules. Body recomposition is a (smaller) deficit, so the same rules apply.
        if (IsDeficitGoal(goal))
        {
            if (bmi < rules.MinimumBmiForWeightLoss)
            {
                explanation.Add(new("referral_low_bmi_weight_loss"));
                explanation.Add(new("referral_general_guidance"));
                return Result(SafetyStatus.ReferralRecommended);
            }

            if (p.TargetWeightKg is { } target && Bmi(target, heightCm) < rules.MinimumBmiForWeightLoss)
            {
                explanation.Add(new("referral_target_weight_below_healthy_range"));
                explanation.Add(new("referral_general_guidance"));
                return Result(SafetyStatus.ReferralRecommended);
            }

            if (ageYears > rules.MaximumAgeForAutomatedWeightLossYears)
            {
                explanation.Add(new("referral_age_weight_loss", ("maximumAge", rules.MaximumAgeForAutomatedWeightLossYears)));
                explanation.Add(new("referral_general_guidance"));
                return Result(SafetyStatus.ReferralRecommended);
            }
        }

        // 6. Energy estimates.
        var bmr = EnergyEquations.MifflinStJeorBmr(weightKg, heightCm, ageYears, profile);
        var factor = rules.ActivityFactors[p.ActivityLevel!.Value];
        var tdee = bmr * factor;
        var estimates = new EnergyEstimates((int)Math.Round(bmr), (int)Math.Round(tdee), factor);
        explanation.Add(new("bmr_estimate", ("bmr", estimates.BmrKcal)));
        explanation.Add(new("tdee_estimate", ("tdee", estimates.TdeeKcal), ("factor", factor.ToString("0.###", CultureInfo.InvariantCulture))));

        // 7. Goal adjustment.
        double goalAdjustment = goal switch
        {
            PrimaryGoal.LoseWeight => -Math.Min(tdee * rules.WeightLossDeficitFraction, rules.MaximumWeightLossDeficitKcal),
            PrimaryGoal.BodyRecomposition => -Math.Min(tdee * rules.RecompositionDeficitFraction, rules.MaximumRecompositionDeficitKcal),
            PrimaryGoal.GainWeight => Math.Min(tdee * rules.WeightGainSurplusFraction, rules.MaximumWeightGainSurplusKcal),
            _ => 0,
        };
        explanation.Add(goal switch
        {
            PrimaryGoal.LoseWeight => new ExplanationItem("goal_gradual_deficit", ("deficit", (int)Math.Round(-goalAdjustment))),
            PrimaryGoal.BodyRecomposition => new ExplanationItem("goal_recomposition", ("deficit", (int)Math.Round(-goalAdjustment))),
            PrimaryGoal.GainWeight => new ExplanationItem("goal_gradual_surplus", ("surplus", (int)Math.Round(goalAdjustment))),
            PrimaryGoal.ImproveEatingHabits => new ExplanationItem("goal_habits_maintenance"),
            _ => new ExplanationItem("goal_maintenance"),
        });

        if (goal == PrimaryGoal.BodyRecomposition)
        {
            explanation.Add(new("recomposition_strength_training"));
        }

        var reviewAdjustment = Math.Clamp(request.AcceptedReviewAdjustmentKcal,
            -rules.MaximumCumulativeReviewAdjustmentKcal, rules.MaximumCumulativeReviewAdjustmentKcal);
        if (reviewAdjustment != 0)
        {
            explanation.Add(new("review_adjustment_applied", ("adjustment", reviewAdjustment)));
        }

        var rawTarget = tdee + goalAdjustment + reviewAdjustment;

        // 8. Safety floor.
        var floor = (double)rules.MinimumDailyCalories[profile];
        if (rules.NeverBelowEstimatedBmr)
        {
            floor = Math.Max(floor, bmr);
        }

        if (IsDeficitGoal(goal) && tdee <= floor)
        {
            // No safe room for a deficit: offer maintenance and suggest individual guidance.
            rawTarget = tdee;
            explanation.Add(new("no_safe_deficit_available"));
        }
        else if (rawTarget < floor)
        {
            rawTarget = floor;
            explanation.Add(new("safety_floor_applied", ("floor", RoundTo(floor, rules.CalorieRoundingKcal))));
        }

        var dailyCalories = RoundTo(rawTarget, rules.CalorieRoundingKcal);

        // 9. Flexible range.
        var min = RoundTo(dailyCalories * (1 - rules.RangeFractionBelowTarget), rules.CalorieRoundingKcal);
        var max = RoundTo(dailyCalories * (1 + rules.RangeFractionAboveTarget), rules.CalorieRoundingKcal);
        var floorRounded = RoundTo(floor, rules.CalorieRoundingKcal);
        if (min < floorRounded && dailyCalories >= floorRounded) min = floorRounded;
        if (IsDeficitGoal(goal) && rules.CapRangeAtMaintenanceForWeightLoss)
        {
            max = Math.Min(max, RoundTo(tdee, rules.CalorieRoundingKcal));
        }

        min = Math.Min(min, dailyCalories);
        max = Math.Max(max, dailyCalories);
        explanation.Add(new("range_is_flexibility_not_goal", ("min", min), ("max", max)));

        // 10. Macronutrients and fibre.
        // Preferences only choose a starting point inside validated ranges; energy above is preference-independent.
        var macros = MacroCalculator.Calculate(new MacroInputs(dailyCalories, weightKg, heightCm, ageYears, p.MacroPreference,
            p.ReferenceWeightKg, p.ExerciseType, p.ExerciseSessionsPerWeek, Recomposition: goal == PrimaryGoal.BodyRecomposition), rules, explanation);

        explanation.Add(new("estimates_disclaimer"));
        if (!rules.ClinicallyReviewed)
        {
            explanation.Add(new("rules_pending_clinical_review"));
        }

        var targetValues = new NutritionTargetValues
        {
            DailyCalories = dailyCalories,
            MinimumCaloriesInRange = min,
            MaximumCaloriesInRange = max,
            ProteinGrams = macros.ProteinGrams,
            CarbohydrateGrams = macros.CarbohydrateGrams,
            FatGrams = macros.FatGrams,
            FibreGrams = macros.FibreGrams,
        };
        return Result(SafetyStatus.Approved, targetValues, estimates, macros: macros);
    }

    private List<ValidationError> Validate(NutritionProfile p, DateOnly today)
    {
        var errors = new List<ValidationError>();
        if (p.DateOfBirth is { } dob)
        {
            if (dob > today) errors.Add(new("dateOfBirth", "in_future"));
            else if (AgeOn(dob, today) > rules.MaximumPlausibleAgeYears) errors.Add(new("dateOfBirth", "implausible_age"));
        }

        if (p.HeightCm is { } h && (h < rules.MinimumHeightCm || h > rules.MaximumHeightCm))
            errors.Add(new("height", "out_of_range"));
        if (p.WeightKg is { } w && (w < rules.MinimumWeightKg || w > rules.MaximumWeightKg))
            errors.Add(new("currentWeight", "out_of_range"));
        if (p.TargetWeightKg is { } t && (t < rules.MinimumWeightKg || t > rules.MaximumWeightKg))
            errors.Add(new("targetWeight", "out_of_range"));

        if (p.TargetWeightKg is { } tw && p.WeightKg is { } cw && p.PrimaryGoal is { } g)
        {
            if (g == PrimaryGoal.LoseWeight && tw >= cw) errors.Add(new("targetWeight", "not_below_current_for_weight_loss"));
            if (g == PrimaryGoal.GainWeight && tw <= cw) errors.Add(new("targetWeight", "not_above_current_for_weight_gain"));
        }

        if (p.PrimaryGoal == PrimaryGoal.BodyRecomposition &&
            (rules.RecompositionProteinGramsPerKg < rules.ProteinGramsPerKgMinimum || rules.RecompositionProteinGramsPerKg > rules.ProteinGramsPerKgMaximum ||
             rules.RecompositionDeficitFraction <= 0 || rules.MaximumRecompositionDeficitKcal <= 0 ||
             rules.RecompositionDeficitFraction > rules.WeightLossDeficitFraction || rules.MaximumRecompositionDeficitKcal > rules.MaximumWeightLossDeficitKcal))
            errors.Add(new("primaryGoal", "recomposition_rules_outside_validated_range")); // unsupported combination

        if (p.ActivityLevel is { } al && !rules.ActivityFactors.ContainsKey(al))
            errors.Add(new("activityLevel", "no_factor_configured"));
        if (!rules.MacroDistributions.TryGetValue(p.MacroPreference, out var distribution))
            errors.Add(new("macroPreference", "no_distribution_configured"));
        else if (!WithinValidatedRanges(distribution))
            errors.Add(new("macroPreference", "distribution_outside_validated_range")); // unsupported combination

        // Reference weight (optional; when given it must be plausible and, with obesity, not the current weight).
        if (p.ReferenceWeightKg is { } rw)
        {
            if (double.IsNaN(rw) || rw < rules.MinimumWeightKg || rw > rules.MaximumWeightKg)
            {
                errors.Add(new("referenceWeight", "out_of_range"));
            }
            else if (p.HeightCm is { } rh && rh >= rules.MinimumHeightCm && rh <= rules.MaximumHeightCm)
            {
                var refBmi = Bmi(rw, rh);
                if (refBmi < rules.ReferenceWeightMinimumBmi || refBmi > rules.ReferenceWeightMaximumBmi)
                    errors.Add(new("referenceWeight", "implausible_for_height"));
                else if (p.WeightKg is { } cw2 && Bmi(cw2, rh) > rules.ProteinAdjustedWeightBmiThreshold && rw >= cw2)
                    errors.Add(new("referenceWeight", "must_be_below_current_weight_with_obesity"));
            }
        }

        // Exercise (optional). A frequency without a type, or an implausible frequency, is not accepted.
        if (p.ExerciseSessionsPerWeek is { } sessions)
        {
            if (sessions < 0 || sessions > rules.MaximumExerciseSessionsPerWeek)
                errors.Add(new("exerciseSessionsPerWeek", "out_of_range"));
            else if (sessions > 0 && p.ExerciseType is null or ExerciseType.None)
                errors.Add(new("exerciseType", "required_with_exercise_sessions"));
        }

        if (p.ExerciseType is { } et && !rules.ExerciseProteinIncrementGramsPerKg.ContainsKey(et))
            errors.Add(new("exerciseType", "no_rule_configured"));
        if (p.PhysiologicalProfile is { } pp && !rules.MinimumDailyCalories.ContainsKey(pp))
            errors.Add(new("physiologicalCalculationProfile", "no_floor_configured"));

        return errors;
    }

    /// <summary>A preference's starting point must sit inside the validated protein and fat ranges, and the ranges
    /// themselves must be coherent. Anything else is an unsupported combination.</summary>
    private bool WithinValidatedRanges(MacroDistributionRule d) =>
        rules.ProteinGramsPerKgMinimum > 0 && rules.ProteinGramsPerKgMinimum <= rules.ProteinGramsPerKgMaximum &&
        rules.ProteinGramsPerKgMaximum <= rules.ProteinGramsPerKgMaximumWithReview &&
        rules.FatFractionOfEnergyMinimum > 0 && rules.FatFractionOfEnergyMinimum <= rules.FatFractionOfEnergyMaximum &&
        rules.CarbohydrateReferenceMinimumFraction <= rules.CarbohydrateReferenceMaximumFraction &&
        d.ProteinGramsPerKg >= rules.ProteinGramsPerKgMinimum && d.ProteinGramsPerKg <= rules.ProteinGramsPerKgMaximum &&
        d.FatFractionOfEnergy >= rules.FatFractionOfEnergyMinimum && d.FatFractionOfEnergy <= rules.FatFractionOfEnergyMaximum;

    /// <summary>Goals that ask for fewer calories than estimated use; weight-loss safety rules apply to all of them.</summary>
    public static bool IsDeficitGoal(PrimaryGoal goal) => goal is PrimaryGoal.LoseWeight or PrimaryGoal.BodyRecomposition;

    public static int AgeOn(DateOnly dateOfBirth, DateOnly on)
    {
        // Compare month/day directly so a 29 February birthday counts from 1 March in
        // non-leap years (the conservative choice for the minimum-age rule).
        var age = on.Year - dateOfBirth.Year;
        if (on.Month < dateOfBirth.Month || (on.Month == dateOfBirth.Month && on.Day < dateOfBirth.Day)) age--;
        return age;
    }

    public static double Bmi(double weightKg, double heightCm) => weightKg / Math.Pow(heightCm / 100, 2);

    internal static int RoundTo(double value, int step) =>
        step <= 1 ? (int)Math.Round(value, MidpointRounding.AwayFromZero)
                  : (int)(Math.Round(value / step, MidpointRounding.AwayFromZero) * step);

    private static string ToSnake(string pascal) =>
        string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

public static class EnergyEquations
{
    /// <summary>
    /// Mifflin MD, St Jeor ST, et al. "A new predictive equation for resting energy expenditure in
    /// healthy individuals." Am J Clin Nutr. 1990;51(2):241-247.
    /// BMR = 10 x weight(kg) + 6.25 x height(cm) - 5 x age(y) + s, with s = +5 (male) or -161 (female).
    /// </summary>
    public static double MifflinStJeorBmr(double weightKg, double heightCm, int ageYears, PhysiologicalCalculationProfile profile) =>
        (10 * weightKg) + (6.25 * heightCm) - (5 * ageYears) + (profile == PhysiologicalCalculationProfile.Male ? 5 : -161);
}

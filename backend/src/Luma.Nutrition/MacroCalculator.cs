using System.Globalization;

namespace Luma.Nutrition;

/// <summary>Everything the macro calculation needs, already validated by <see cref="NutritionCalculationService"/>.</summary>
public sealed record MacroInputs(
    int DailyCalories,
    double WeightKg,
    double HeightCm,
    int AgeYears,
    MacroPreference Preference,
    double? ProvidedReferenceWeightKg = null,
    ExerciseType? ExerciseType = null,
    int? ExerciseSessionsPerWeek = null,
    bool Recomposition = false);

/// <summary>
/// Balanced Macro Personalization Engine (spec v1.1). Order of operations, no fixed macro percentages:
/// <list type="number">
/// <item>Protein = g/kg x reference weight. The factor starts from the preference, is personalised (age,
/// exercise) and stays inside the validated range (1.2-1.6 g/kg). Above that range active users get a review item;
/// it is never applied automatically. With obesity (BMI above the threshold) the reference weight is never the
/// current weight.</item>
/// <item>Fat = kcal x share / 9 (default 30 %, validated 20-35 %).</item>
/// <item>Carbohydrate = (kcal - protein kcal - fat kcal) / 4, computed last from the rounded grams so
/// 4P + 4C + 9F stays within 2 kcal of the target.</item>
/// <item>The carbohydrate share is compared with the EFSA reference (45-60 %) as a reference only. Outside it the
/// result is flagged; a validated alternative (fat, then protein, inside their own ranges) is tried only when the
/// rule set allows it, and each step is explained. Otherwise the macros are non-prescriptive and professional
/// review is recommended. Values are never silently forced.</item>
/// <item>Fibre is a fixed daily amount, tracked separately from the three macros.</item>
/// </list>
/// Rounding: grams use midpoint-away-from-zero, except where a bound must hold (floor/ceiling, documented).
/// </summary>
public static class MacroCalculator
{
    public static MacroCalculationResult Calculate(MacroInputs input, NutritionRuleSet rules, List<ExplanationItem> explanation)
    {
        var kcal = input.DailyCalories;
        var rule = rules.MacroDistributions[input.Preference];
        var rationale = new List<string>();
        var flags = new List<string>();
        var alternatives = new List<string>();

        // --- 1. Protein ------------------------------------------------------------------
        var (referenceWeight, method) = ReferenceWeight(input, rules);
        referenceWeight = Math.Round(referenceWeight, 1, MidpointRounding.AwayFromZero);
        var methodCode = method switch
        {
            ReferenceWeightMethod.AdjustedBodyWeight => "protein_reference_weight_adjusted",
            ReferenceWeightMethod.Provided => "protein_reference_weight_provided",
            _ => "protein_reference_weight_current",
        };
        rationale.Add(methodCode);
        explanation.Add(new(methodCode, ("weight", Format(referenceWeight))));

        var personalised = rule.ProteinGramsPerKg;
        if (input.Recomposition && rules.RecompositionProteinGramsPerKg > personalised)
        {
            // The goal (not a preference) sets protein: keeping muscle while losing fat needs the top of the range.
            personalised = rules.RecompositionProteinGramsPerKg;
            rationale.Add("protein_recomposition");
            explanation.Add(new("protein_recomposition", ("perKg", Format(personalised))));
        }

        if (input.AgeYears >= rules.OlderAdultAgeYears && rules.OlderAdultProteinIncrementGramsPerKg > 0)
        {
            personalised += rules.OlderAdultProteinIncrementGramsPerKg;
            rationale.Add("protein_older_adult");
            explanation.Add(new("protein_older_adult", ("age", rules.OlderAdultAgeYears)));
        }

        var exerciseIncrement = 0.0;
        if (input.ExerciseType is { } type and not ExerciseType.None)
        {
            if (input.ExerciseSessionsPerWeek is not { } sessions)
            {
                rationale.Add("protein_exercise_frequency_missing");
                explanation.Add(new("protein_exercise_frequency_missing"));
            }
            else if (sessions >= rules.MinimumExerciseSessionsPerWeekForProtein &&
                     rules.ExerciseProteinIncrementGramsPerKg.TryGetValue(type, out var inc) && inc > 0)
            {
                exerciseIncrement = inc;
                personalised += inc;
                rationale.Add("protein_exercise");
                explanation.Add(new("protein_exercise", ("type", type.ToString()), ("sessions", sessions)));
            }
        }

        personalised = Math.Round(personalised, 2, MidpointRounding.AwayFromZero);
        var factor = Math.Clamp(personalised, rules.ProteinGramsPerKgMinimum, rules.ProteinGramsPerKgMaximum);
        ProteinReview? review = null;
        if (personalised > rules.ProteinGramsPerKgMaximum)
        {
            rationale.Add("protein_limited_to_validated_maximum");
            if (exerciseIncrement > 0 && rules.ProteinGramsPerKgMaximumWithReview > factor)
            {
                // Review path for active users: suggested, never applied without professional review.
                var suggested = Math.Min(personalised, rules.ProteinGramsPerKgMaximumWithReview);
                review = new ProteinReview(suggested, RoundGrams(referenceWeight * suggested), "protein_review_active_user");
                flags.Add("protein_review_available");
                explanation.Add(new("protein_review_active_user", ("suggested", Format(suggested)), ("applied", Format(factor))));
            }
            else
            {
                explanation.Add(new("protein_limited_to_validated_maximum", ("applied", Format(factor))));
            }
        }

        var protein = RoundGrams(referenceWeight * factor);

        // --- 2. Fat ---------------------------------------------------------------------
        var fat = RoundGrams(kcal * rule.FatFractionOfEnergy / NutritionRuleSet.KcalPerGramFat);
        var fatPerKgMinGrams = (int)Math.Ceiling(referenceWeight * rules.FatMinimumGramsPerKg);
        if (fat < fatPerKgMinGrams)
        {
            // Enough fat for hormones and fat-soluble vitamins, even when calories are low.
            fat = fatPerKgMinGrams;
            flags.Add("fat_minimum_applied");
            explanation.Add(new("fat_minimum_per_kg", ("fat", fat), ("perKg", Format(rules.FatMinimumGramsPerKg))));
        }

        // --- 3. Carbohydrate (remainder) -------------------------------------------------
        var carb = Remainder(kcal, protein, fat);

        // --- 4. Reference check and validated alternatives ----------------------------------
        var carbMinGrams = (int)Math.Ceiling(kcal * rules.CarbohydrateReferenceMinimumFraction / NutritionRuleSet.KcalPerGramCarbohydrate);
        var carbMaxGrams = (int)Math.Floor(kcal * rules.CarbohydrateReferenceMaximumFraction / NutritionRuleSet.KcalPerGramCarbohydrate);
        var status = MacroReferenceStatus.WithinReference;

        if (carb < carbMinGrams || carb > carbMaxGrams)
        {
            var below = carb < carbMinGrams;
            flags.Add(below ? "carbohydrate_below_reference" : "carbohydrate_above_reference");
            explanation.Add(new(below ? "carbohydrate_below_reference" : "carbohydrate_above_reference",
                ("percent", Percent(carb * NutritionRuleSet.KcalPerGramCarbohydrate, kcal)),
                ("min", Percent(rules.CarbohydrateReferenceMinimumFraction)), ("max", Percent(rules.CarbohydrateReferenceMaximumFraction))));

            if (rules.AllowValidatedAlternativeDistribution)
            {
                var fatMinGrams = Math.Max((int)Math.Ceiling(kcal * rules.FatFractionOfEnergyMinimum / NutritionRuleSet.KcalPerGramFat), fatPerKgMinGrams);
                var fatMaxGrams = (int)Math.Floor(kcal * rules.FatFractionOfEnergyMaximum / NutritionRuleSet.KcalPerGramFat);
                var proteinMinGrams = (int)Math.Ceiling(referenceWeight * rules.ProteinGramsPerKgMinimum);
                var proteinMaxGrams = (int)Math.Floor(referenceWeight * rules.ProteinGramsPerKgMaximum);

                // Step a: move fat inside its validated range.
                var fatBefore = fat;
                fat = below
                    ? MoveDown(fat, (int)Math.Floor((kcal - (4.0 * protein) - (4.0 * carbMinGrams)) / 9), fatMinGrams)
                    : MoveUp(fat, (int)Math.Ceiling((kcal - (4.0 * protein) - (4.0 * carbMaxGrams)) / 9), fatMaxGrams);
                if (fat != fatBefore)
                {
                    alternatives.Add("fat_share_changed");
                    explanation.Add(new("macro_alternative_fat", ("from", Percent(fatBefore * 9.0, kcal)), ("to", Percent(fat * 9.0, kcal))));
                }

                carb = Remainder(kcal, protein, fat);

                // Step b: move protein inside its validated range.
                if (carb < carbMinGrams || carb > carbMaxGrams)
                {
                    var proteinBefore = protein;
                    protein = below
                        ? MoveDown(protein, (int)Math.Floor((kcal - (9.0 * fat) - (4.0 * carbMinGrams)) / 4), proteinMinGrams)
                        : MoveUp(protein, (int)Math.Ceiling((kcal - (9.0 * fat) - (4.0 * carbMaxGrams)) / 4), proteinMaxGrams);
                    if (protein != proteinBefore)
                    {
                        alternatives.Add("protein_factor_changed");
                        explanation.Add(new("macro_alternative_protein",
                            ("from", Format(Math.Round(proteinBefore / referenceWeight, 2))), ("to", Format(Math.Round(protein / referenceWeight, 2)))));
                    }

                    carb = Remainder(kcal, protein, fat);
                }

                status = carb >= carbMinGrams && carb <= carbMaxGrams ? MacroReferenceStatus.AdjustedWithinRules : MacroReferenceStatus.OutsideReference;
            }
            else
            {
                status = MacroReferenceStatus.OutsideReference;
            }
        }

        // The remainder can't be negative energy; if it would be, the split is not usable as a target.
        var remainderKcal = kcal - (4.0 * protein) - (9.0 * fat);
        if (remainderKcal < 0)
        {
            status = MacroReferenceStatus.OutsideReference;
            flags.Add("macro_energy_exceeds_target");
        }

        var prescriptive = status != MacroReferenceStatus.OutsideReference;
        if (!prescriptive)
        {
            flags.Add("professional_review_recommended");
            explanation.Add(new("macros_non_prescriptive"));
        }

        // --- 5. Fibre (separate) ----------------------------------------------------------
        var fibre = rules.FibreGramsPerDay;
        explanation.Add(new("fibre_target", ("fibre", fibre)));

        var macroEnergy = (int)MacroEnergyKcal(protein, carb, fat);
        var result = new MacroCalculationResult
        {
            Strategy = input.Preference,
            EnergyKcal = kcal,
            ProteinGrams = protein,
            FatGrams = fat,
            CarbohydrateGrams = carb,
            FibreGrams = fibre,
            MacroEnergyKcal = macroEnergy,
            ProteinPercentOfEnergy = Share(protein * NutritionRuleSet.KcalPerGramProtein, kcal),
            FatPercentOfEnergy = Share(fat * NutritionRuleSet.KcalPerGramFat, kcal),
            CarbohydratePercentOfEnergy = Share(carb * NutritionRuleSet.KcalPerGramCarbohydrate, kcal),
            ProteinBasis = new ProteinBasis
            {
                ReferenceWeightKg = referenceWeight,
                Method = method,
                BaseGramsPerKg = rule.ProteinGramsPerKg,
                PersonalisedGramsPerKg = personalised,
                AppliedGramsPerKg = Math.Round(protein / referenceWeight, 2, MidpointRounding.AwayFromZero),
                Rationale = rationale,
            },
            ConfiguredFatPercentOfEnergy = Math.Round(rule.FatFractionOfEnergy * 100, 1),
            CarbohydrateReferencePercent = new PercentRange(rules.CarbohydrateReferenceMinimumFraction * 100,
                rules.CarbohydrateReferenceMaximumFraction * 100, rules.CarbohydrateReferenceSource),
            ReferenceStatus = status,
            IsPrescriptive = prescriptive,
            ProfessionalReviewRecommended = !prescriptive,
            Flags = flags,
            AlternativesApplied = alternatives,
            ProteinReview = review,
        };

        explanation.Add(new("balanced_macro_split",
            ("preference", input.Preference.ToString()),
            ("protein", protein), ("proteinPerKg", Format(result.ProteinBasis.AppliedGramsPerKg)), ("referenceWeight", Format(referenceWeight)),
            ("fat", fat), ("fatPercent", Format(result.FatPercentOfEnergy)),
            ("carbohydrate", carb), ("carbohydratePercent", Format(result.CarbohydratePercentOfEnergy))));
        return result;
    }

    public static double MacroEnergyKcal(int protein, int carbohydrate, int fat) =>
        (protein * NutritionRuleSet.KcalPerGramProtein) + (carbohydrate * NutritionRuleSet.KcalPerGramCarbohydrate) + (fat * NutritionRuleSet.KcalPerGramFat);

    /// <summary>Weight at the reference BMI + factor x (current - that weight). Used above the obesity threshold.</summary>
    public static double AdjustedBodyWeight(double weightKg, double heightCm, NutritionRuleSet rules)
    {
        var weightAtReferenceBmi = rules.AdjustedWeightReferenceBmi * Math.Pow(heightCm / 100, 2);
        return weightAtReferenceBmi + (rules.AdjustedWeightExcessFactor * (weightKg - weightAtReferenceBmi));
    }

    private static (double Kg, ReferenceWeightMethod Method) ReferenceWeight(MacroInputs input, NutritionRuleSet rules)
    {
        if (input.ProvidedReferenceWeightKg is { } provided)
        {
            return (provided, ReferenceWeightMethod.Provided); // validated by the calculation service
        }

        return NutritionCalculationService.Bmi(input.WeightKg, input.HeightCm) > rules.ProteinAdjustedWeightBmiThreshold
            ? (AdjustedBodyWeight(input.WeightKg, input.HeightCm, rules), ReferenceWeightMethod.AdjustedBodyWeight)
            : (input.WeightKg, ReferenceWeightMethod.CurrentWeight);
    }

    private static int Remainder(int kcal, int protein, int fat)
    {
        var remaining = kcal - (protein * NutritionRuleSet.KcalPerGramProtein) - (fat * NutritionRuleSet.KcalPerGramFat);
        return Math.Max(0, RoundGrams(remaining / NutritionRuleSet.KcalPerGramCarbohydrate));
    }

    /// <summary>Lowers <paramref name="current"/> towards <paramref name="wanted"/>, never below <paramref name="floor"/> and never up.</summary>
    private static int MoveDown(int current, int wanted, int floor) => Math.Min(current, Math.Max(floor, wanted));

    /// <summary>Raises <paramref name="current"/> towards <paramref name="wanted"/>, never above <paramref name="ceiling"/> and never down.</summary>
    private static int MoveUp(int current, int wanted, int ceiling) => Math.Max(current, Math.Min(ceiling, wanted));

    public static int RoundGrams(double grams) => (int)Math.Round(grams, MidpointRounding.AwayFromZero);

    private static double Share(double kcalPart, int kcal) => Math.Round(kcalPart / kcal * 100, 1, MidpointRounding.AwayFromZero);

    private static string Percent(double kcalPart, int kcal) => Format(Share(kcalPart, kcal));

    private static string Percent(double fraction) => Format(Math.Round(fraction * 100, 1));

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}

namespace Luma.Nutrition;

public sealed record MacroTargets(int ProteinGrams, int CarbohydrateGrams, int FatGrams, int FibreGrams);

/// <summary>
/// Splits a calorie target into protein, fat and carbohydrate grams.
/// Order: protein (g/kg of reference weight, capped by share of energy) -> fat (share of energy)
/// -> carbohydrate takes the remaining energy. Carbohydrate is computed last from the rounded
/// protein and fat grams, so 4P + 4C + 9F stays within 2 kcal of the target.
/// Fibre is part of carbohydrate (4 kcal/g, US label convention) and is not counted twice.
/// </summary>
public static class MacroCalculator
{
    public static MacroTargets Calculate(int dailyCalories, double weightKg, double heightCm, MacroPreference preference,
        NutritionRuleSet rules, List<ExplanationItem> explanation)
    {
        var rule = rules.MacroDistributions[preference];
        var referenceWeight = ProteinReferenceWeight(weightKg, heightCm, rules, explanation);

        var proteinGrams = Math.Round(referenceWeight * rule.ProteinGramsPerKg);
        var maxProteinGrams = Math.Floor(dailyCalories * rule.MaximumProteinFractionOfEnergy / NutritionRuleSet.KcalPerGramProtein);
        if (proteinGrams > maxProteinGrams)
        {
            proteinGrams = maxProteinGrams;
            explanation.Add(new("protein_capped_by_energy_share"));
        }

        var fatFraction = rule.FatFractionOfEnergy;
        var fatGrams = Math.Round(dailyCalories * fatFraction / NutritionRuleSet.KcalPerGramFat);
        var carbGrams = CarbsFromRemainder(dailyCalories, proteinGrams, fatGrams);

        if (carbGrams < rule.MinimumCarbohydrateGrams && fatFraction > rule.MinimumFatFractionOfEnergy)
        {
            // Move energy from fat to carbohydrate, but never below the minimum fat share.
            var neededKcal = (rule.MinimumCarbohydrateGrams - carbGrams) * NutritionRuleSet.KcalPerGramCarbohydrate;
            var minFatGrams = Math.Ceiling(dailyCalories * rule.MinimumFatFractionOfEnergy / NutritionRuleSet.KcalPerGramFat);
            var reducibleFatGrams = fatGrams - minFatGrams;
            var fatGramsToMove = Math.Min(reducibleFatGrams, Math.Ceiling(neededKcal / NutritionRuleSet.KcalPerGramFat));
            if (fatGramsToMove > 0)
            {
                fatGrams -= fatGramsToMove;
                carbGrams = CarbsFromRemainder(dailyCalories, proteinGrams, fatGrams);
                explanation.Add(new("fat_reduced_for_minimum_carbohydrate"));
            }
        }

        if (carbGrams < rule.MinimumCarbohydrateGrams)
        {
            explanation.Add(new("carbohydrate_below_reference_minimum", ("minimum", rule.MinimumCarbohydrateGrams)));
        }

        var fibreGrams = (int)Math.Round(dailyCalories / 1000.0 * rules.FibreGramsPer1000Kcal);
        fibreGrams = Math.Min(fibreGrams, (int)carbGrams);

        explanation.Add(new("macro_split",
            ("protein", (int)proteinGrams), ("proteinPerKg", rule.ProteinGramsPerKg),
            ("fatPercent", (int)Math.Round(fatGrams * NutritionRuleSet.KcalPerGramFat / dailyCalories * 100)),
            ("carbohydrate", (int)carbGrams), ("fibre", fibreGrams), ("preference", preference.ToString())));

        return new MacroTargets((int)proteinGrams, (int)carbGrams, (int)fatGrams, fibreGrams);
    }

    public static double MacroEnergyKcal(int protein, int carbohydrate, int fat) =>
        (protein * NutritionRuleSet.KcalPerGramProtein) + (carbohydrate * NutritionRuleSet.KcalPerGramCarbohydrate) + (fat * NutritionRuleSet.KcalPerGramFat);

    private static double CarbsFromRemainder(int dailyCalories, double proteinGrams, double fatGrams)
    {
        var remaining = dailyCalories - (proteinGrams * NutritionRuleSet.KcalPerGramProtein) - (fatGrams * NutritionRuleSet.KcalPerGramFat);
        return Math.Max(0, Math.Round(remaining / NutritionRuleSet.KcalPerGramCarbohydrate));
    }

    /// <summary>
    /// For BMI above the threshold, protein uses an adjusted weight:
    /// weight at BMI 25 + 0.25 x (actual - weight at BMI 25). This avoids scaling protein with
    /// total body mass for people with higher body fat.
    /// </summary>
    private static double ProteinReferenceWeight(double weightKg, double heightCm, NutritionRuleSet rules, List<ExplanationItem> explanation)
    {
        var bmi = NutritionCalculationService.Bmi(weightKg, heightCm);
        if (bmi <= rules.ProteinAdjustedWeightBmiThreshold)
        {
            return weightKg;
        }

        var weightAtBmi25 = 25 * Math.Pow(heightCm / 100, 2);
        explanation.Add(new("protein_uses_adjusted_weight"));
        return weightAtBmi25 + (0.25 * (weightKg - weightAtBmi25));
    }
}

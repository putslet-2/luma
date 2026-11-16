namespace Luma.Nutrition;

/// <summary>A healthy weight range for a person's height and age, in kg and lb, and which BMI band it comes from.</summary>
public sealed record HealthyWeightRange(
    double MinimumKg, double MaximumKg, double MinimumLb, double MaximumLb, double MinimumBmi, double MaximumBmi, bool OlderAdult);

/// <summary>
/// Turns height and age into the healthy weight range used to guide a goal weight. Guidance only: it never blocks a
/// profile or changes a target (the engine's own safety rules do that). Adult ranges don't apply under the minimum age,
/// so no range is given there.
/// </summary>
public static class HealthyWeightRanges
{
    public static HealthyWeightRange? For(double heightCm, DateOnly dateOfBirth, DateOnly today, NutritionRuleSet rules)
    {
        if (heightCm < rules.MinimumHeightCm || heightCm > rules.MaximumHeightCm) return null;
        var age = NutritionCalculationService.AgeOn(dateOfBirth, today);
        if (age < rules.MinimumAgeYears || age > rules.MaximumPlausibleAgeYears) return null;

        var older = age >= rules.OlderAdultFromAgeYears;
        var minBmi = older ? rules.HealthyBmiOlderAdultMinimum : rules.HealthyBmiAdultMinimum;
        var maxBmi = older ? rules.HealthyBmiOlderAdultMaximum : rules.HealthyBmiAdultMaximum;
        var m2 = Math.Pow(heightCm / 100, 2);
        // Rounded inwards to whole units, so the range never reaches outside the BMI band.
        var minKg = Math.Ceiling(minBmi * m2);
        var maxKg = Math.Floor(maxBmi * m2);
        var minLb = Math.Ceiling(UnitConversion.KgToPounds(minBmi * m2));
        var maxLb = Math.Floor(UnitConversion.KgToPounds(maxBmi * m2));
        return new HealthyWeightRange(minKg, maxKg, minLb, maxLb, minBmi, maxBmi, older);
    }
}

namespace Luma.Nutrition;

/// <summary>Exact conversion factors (international yard and pound agreement, 1959).</summary>
public static class UnitConversion
{
    public const double KgPerPound = 0.45359237;
    public const double CmPerInch = 2.54;

    public static double PoundsToKg(double pounds) => pounds * KgPerPound;
    public static double KgToPounds(double kg) => kg / KgPerPound;
    public static double InchesToCm(double inches) => inches * CmPerInch;
    public static double CmToInches(double cm) => cm / CmPerInch;
    public static double FeetAndInchesToCm(double feet, double inches) => InchesToCm((feet * 12) + inches);
}

/// <summary>Body measurements as the user typed them, in either unit system.</summary>
public sealed record BodyMeasurementInput
{
    public MeasurementSystem System { get; init; }

    // Metric
    public double? HeightCm { get; init; }
    public double? WeightKg { get; init; }
    public double? TargetWeightKg { get; init; }
    public double? ReferenceWeightKg { get; init; }

    // Imperial
    public double? HeightFeet { get; init; }
    public double? HeightInches { get; init; }
    public double? WeightLb { get; init; }
    public double? TargetWeightLb { get; init; }
    public double? ReferenceWeightLb { get; init; }
}

public sealed record NormalizedMeasurements(double? HeightCm, double? WeightKg, double? TargetWeightKg, double? ReferenceWeightKg = null);

public static class MeasurementNormalizer
{
    /// <summary>
    /// Converts the user's input to metric. Fields from the other unit system are rejected
    /// rather than silently ignored, so a mixed-up form cannot produce a wrong calculation.
    /// </summary>
    public static (NormalizedMeasurements Value, IReadOnlyList<ValidationError> Errors) Normalize(BodyMeasurementInput input)
    {
        var errors = new List<ValidationError>();

        if (input.System == MeasurementSystem.Metric)
        {
            if (input.HeightFeet is not null || input.HeightInches is not null || input.WeightLb is not null || input.TargetWeightLb is not null ||
                input.ReferenceWeightLb is not null)
            {
                errors.Add(new ValidationError("measurements", "mixed_unit_systems"));
            }

            CheckFinite(input.HeightCm, "heightCm", errors);
            CheckFinite(input.WeightKg, "weightKg", errors);
            CheckFinite(input.TargetWeightKg, "targetWeightKg", errors);
            CheckFinite(input.ReferenceWeightKg, "referenceWeightKg", errors);
            return (new NormalizedMeasurements(input.HeightCm, input.WeightKg, input.TargetWeightKg, input.ReferenceWeightKg), errors);
        }

        if (input.HeightCm is not null || input.WeightKg is not null || input.TargetWeightKg is not null || input.ReferenceWeightKg is not null)
        {
            errors.Add(new ValidationError("measurements", "mixed_unit_systems"));
        }

        CheckFinite(input.HeightFeet, "heightFeet", errors);
        CheckFinite(input.HeightInches, "heightInches", errors);
        CheckFinite(input.WeightLb, "weightLb", errors);
        CheckFinite(input.TargetWeightLb, "targetWeightLb", errors);
        CheckFinite(input.ReferenceWeightLb, "referenceWeightLb", errors);

        if (input.HeightInches is < 0 or >= 12 && input.HeightFeet is not null)
        {
            errors.Add(new ValidationError("heightInches", "inches_must_be_0_to_11"));
        }

        double? heightCm = null;
        if (input.HeightFeet is not null || input.HeightInches is not null)
        {
            heightCm = UnitConversion.FeetAndInchesToCm(input.HeightFeet ?? 0, input.HeightInches ?? 0);
        }

        var weightKg = input.WeightLb is { } lb ? UnitConversion.PoundsToKg(lb) : (double?)null;
        var targetKg = input.TargetWeightLb is { } tlb ? UnitConversion.PoundsToKg(tlb) : (double?)null;
        var referenceKg = input.ReferenceWeightLb is { } rlb ? UnitConversion.PoundsToKg(rlb) : (double?)null;
        return (new NormalizedMeasurements(heightCm, weightKg, targetKg, referenceKg), errors);
    }

    private static void CheckFinite(double? value, string field, List<ValidationError> errors)
    {
        if (value is { } v && (double.IsNaN(v) || double.IsInfinity(v)))
        {
            errors.Add(new ValidationError(field, "not_a_number"));
        }
    }
}

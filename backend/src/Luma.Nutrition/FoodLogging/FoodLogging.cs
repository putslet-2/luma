using System.Text.RegularExpressions;

namespace Luma.Nutrition.FoodLogging;

/// <summary>The unit a food's per-100 nutrient values refer to.</summary>
public enum BaseUnit
{
    Gram,
    Millilitre,
}

public enum QuantityUnit
{
    Gram,
    Millilitre,
    Portion,
}

public enum CookingMethod
{
    Unknown,
    Raw,
    Boiled,
    Steamed,
    Grilled,
    Baked,
    Roasted,
    Fried,
    Other,
}

public enum Confidence
{
    Low,
    Medium,
    High,
}

public enum EntryMethod
{
    Search,
    Text,
    Photo,
    Custom,
}

/// <summary>
/// One item as understood by the AI. Deliberately contains NO nutrition values: the AI identifies
/// foods and quantities; nutrition always comes from the food database.
/// </summary>
public sealed record ParsedMealItem
{
    public required string Name { get; init; }
    public string? Brand { get; init; }
    public required double Quantity { get; init; }

    /// <summary>Raw unit text from the AI, normalised by <see cref="ParsedMealValidator"/>.</summary>
    public required string Unit { get; init; }

    /// <summary>For portions, what one portion is ("slice", "cup", "medium").</summary>
    public string? PortionDescription { get; init; }
    public string CookingMethod { get; init; } = "unknown";
    public string Confidence { get; init; } = "medium";

    /// <summary>Photo estimates only: plausible range for the quantity, in the same unit.</summary>
    public double? QuantityMin { get; init; }
    public double? QuantityMax { get; init; }
}

public sealed record ParsedMeal
{
    public string? MealType { get; init; }
    public IReadOnlyList<ParsedMealItem> Items { get; init; } = [];

    /// <summary>Anything the AI could not interpret, for the user to review.</summary>
    public IReadOnlyList<string> Unrecognised { get; init; } = [];
}

public sealed record ValidatedItem(
    string Name, string? Brand, double Quantity, QuantityUnit Unit, string? PortionDescription,
    CookingMethod CookingMethod, Confidence Confidence, double? QuantityMin, double? QuantityMax);

public sealed record ValidatedMeal(string? MealType, IReadOnlyList<ValidatedItem> Items, IReadOnlyList<string> Issues, IReadOnlyList<string> Unrecognised);

public sealed class FoodLoggingRules
{
    public int MaximumItems { get; set; } = 20;
    public int MaximumNameLength { get; set; } = 120;
    public double MaximumGramsOrMillilitres { get; set; } = 3000;
    public double MaximumPortions { get; set; } = 20;
    public int MaximumTextLength { get; set; } = 1000;
}

/// <summary>
/// Validates and normalises AI output. Anything that fails validation is dropped and reported as an
/// issue, never silently "fixed" with an invented value.
/// </summary>
public static partial class ParsedMealValidator
{
    private static readonly Dictionary<string, QuantityUnit> UnitSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["g"] = QuantityUnit.Gram, ["gram"] = QuantityUnit.Gram, ["grams"] = QuantityUnit.Gram, ["gr"] = QuantityUnit.Gram, ["grama"] = QuantityUnit.Gram, ["gramas"] = QuantityUnit.Gram,
        ["ml"] = QuantityUnit.Millilitre, ["millilitre"] = QuantityUnit.Millilitre, ["milliliter"] = QuantityUnit.Millilitre,
        ["millilitres"] = QuantityUnit.Millilitre, ["milliliters"] = QuantityUnit.Millilitre, ["mililitro"] = QuantityUnit.Millilitre, ["mililitros"] = QuantityUnit.Millilitre,
        ["portion"] = QuantityUnit.Portion, ["portions"] = QuantityUnit.Portion, ["piece"] = QuantityUnit.Portion, ["pieces"] = QuantityUnit.Portion,
        ["serving"] = QuantityUnit.Portion, ["servings"] = QuantityUnit.Portion, ["unit"] = QuantityUnit.Portion, ["units"] = QuantityUnit.Portion,
        ["porção"] = QuantityUnit.Portion, ["porções"] = QuantityUnit.Portion, ["unidade"] = QuantityUnit.Portion, ["unidades"] = QuantityUnit.Portion,
    };

    private static readonly Dictionary<string, double> ConvertibleToGrams = new(StringComparer.OrdinalIgnoreCase)
    {
        ["kg"] = 1000, ["kilogram"] = 1000, ["kilograms"] = 1000, ["oz"] = 28.349523125, ["ounce"] = 28.349523125, ["ounces"] = 28.349523125,
        ["lb"] = 453.59237, ["pound"] = 453.59237, ["pounds"] = 453.59237,
    };

    private static readonly Dictionary<string, double> ConvertibleToMillilitres = new(StringComparer.OrdinalIgnoreCase)
    {
        ["l"] = 1000, ["litre"] = 1000, ["liter"] = 1000, ["litres"] = 1000, ["liters"] = 1000, ["litro"] = 1000, ["litros"] = 1000,
        ["dl"] = 100, ["cl"] = 10, ["fl oz"] = 29.5735295625,
    };

    public static ValidatedMeal Validate(ParsedMeal meal, FoodLoggingRules rules)
    {
        var issues = new List<string>();
        var items = new List<ValidatedItem>();

        if (meal.Items.Count > rules.MaximumItems)
        {
            issues.Add("too_many_items");
        }

        foreach (var (original, index) in meal.Items.Take(rules.MaximumItems).Select((x, i) => (x, i)))
        {
            var raw = original;
            var name = Clean(raw.Name);
            if (name.Length == 0 || name.Length > rules.MaximumNameLength)
            {
                issues.Add($"item_{index}_invalid_name");
                continue;
            }

            if (double.IsNaN(raw.Quantity) || double.IsInfinity(raw.Quantity) || raw.Quantity <= 0)
            {
                issues.Add($"item_{index}_invalid_quantity");
                continue;
            }

            var unitText = Clean(raw.Unit);
            double quantity = raw.Quantity, factor = 1;
            QuantityUnit unit;
            // Separate out-variables: a failed TryGetValue writes 0, which must never become the multiplier.
            if (UnitSynonyms.TryGetValue(unitText, out var u)) unit = u;
            else if (ConvertibleToGrams.TryGetValue(unitText, out var toGrams)) (unit, factor) = (QuantityUnit.Gram, toGrams);
            else if (ConvertibleToMillilitres.TryGetValue(unitText, out var toMl)) (unit, factor) = (QuantityUnit.Millilitre, toMl);
            else
            {
                // Household measures (cup, slice, spoon...) are portions; the database supplies their weight.
                unit = QuantityUnit.Portion;
                if (unitText.Length > 0 && raw.PortionDescription is null) raw = raw with { PortionDescription = unitText };
            }

            quantity *= factor;
            var max = unit == QuantityUnit.Portion ? rules.MaximumPortions : rules.MaximumGramsOrMillilitres;
            if (quantity > max)
            {
                issues.Add($"item_{index}_quantity_too_large");
                continue;
            }

            double? min = raw.QuantityMin is { } a ? a * factor : null;
            double? maxRange = raw.QuantityMax is { } b ? b * factor : null;
            if (min is { } lo && maxRange is { } hi && !(lo > 0 && lo <= quantity && quantity <= hi && hi <= max))
            {
                issues.Add($"item_{index}_inconsistent_range");
                (min, maxRange) = (null, null);
            }

            items.Add(new ValidatedItem(
                name, string.IsNullOrWhiteSpace(raw.Brand) ? null : Clean(raw.Brand!), Math.Round(quantity, 1), unit,
                string.IsNullOrWhiteSpace(raw.PortionDescription) ? null : Clean(raw.PortionDescription!),
                Enum.TryParse<CookingMethod>(raw.CookingMethod, true, out var cm) ? cm : CookingMethod.Unknown,
                Enum.TryParse<Confidence>(raw.Confidence, true, out var cf) ? cf : Confidence.Low,
                min is { } m1 ? Math.Round(m1, 1) : null, maxRange is { } m2 ? Math.Round(m2, 1) : null));
        }

        var mealType = meal.MealType is { } mt && new[] { "Breakfast", "Lunch", "Dinner", "Snack" }.FirstOrDefault(x => x.Equals(mt, StringComparison.OrdinalIgnoreCase)) is { } valid
            ? valid : null;
        return new ValidatedMeal(mealType, items, issues, meal.Unrecognised.Select(Clean).Where(s => s.Length is > 0 and <= 200).Take(10).ToList());
    }

    private static string Clean(string s) => Whitespace().Replace(s.Trim(), " ");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

public sealed record PortionOption(Guid Id, string Description, double AmountInBaseUnit);

public sealed record PortionResult(double? BaseAmount, string? Error);

public static class PortionCalculator
{
    /// <summary>
    /// Converts a requested quantity to the food's base unit. Grams and millilitres are never converted
    /// into each other (that needs a density we don't have); portions use the database's portion weight.
    /// </summary>
    public static PortionResult ToBaseAmount(BaseUnit baseUnit, double quantity, QuantityUnit unit, PortionOption? portion)
    {
        if (quantity <= 0 || double.IsNaN(quantity) || double.IsInfinity(quantity)) return new(null, "invalid_quantity");
        return unit switch
        {
            QuantityUnit.Gram when baseUnit == BaseUnit.Gram => new(quantity, null),
            QuantityUnit.Millilitre when baseUnit == BaseUnit.Millilitre => new(quantity, null),
            QuantityUnit.Gram or QuantityUnit.Millilitre => new(null, "unit_mismatch"),
            QuantityUnit.Portion when portion is { AmountInBaseUnit: > 0 } p => new(quantity * p.AmountInBaseUnit, null),
            _ => new(null, "portion_required"),
        };
    }

    /// <summary>Scales a per-100 (g or ml) value to the portion.</summary>
    public static double Scale(double? per100, double baseAmount) => Math.Round((per100 ?? 0) * baseAmount / 100, 2);

    /// <summary>Picks the database portion whose description best matches the AI's words ("slice", "cup").</summary>
    public static PortionOption? MatchPortion(IReadOnlyList<PortionOption> portions, string? description)
    {
        if (portions.Count == 0) return null;
        if (string.IsNullOrWhiteSpace(description)) return portions.Count == 1 ? portions[0] : null;
        var words = description.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimEnd('s')).ToArray();
        return portions
            .Select(p => (p, score: words.Count(w => p.Description.Contains(w, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.p.Description.Length)
            .Select(x => x.p).FirstOrDefault();
    }
}

/// <summary>Scores how well a database food matches a name from the AI (0..1, plus small bonuses).</summary>
public static class FoodMatcher
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase) { "of", "with", "and", "the", "a", "de", "com", "e" };

    /// <summary>Words USDA FNDDS uses to mark generic entries ("NS as to fat", "NFS"); not counted as extra detail.</summary>
    private static readonly HashSet<string> GenericMarkers = new(StringComparer.OrdinalIgnoreCase)
        { "n", "ns", "nfs", "as", "to", "not", "further", "specified", "no", "added", "fat" };

    /// <summary>
    /// Ranks a database food for an AI-identified item. Token match first; then, when no brand was named,
    /// a preference for USDA FNDDS (built for recording foods as eaten), with its generic "NS"/"NFS"
    /// entries preferred over specific variants; then fewer extra descriptive words. Branded foods rank
    /// first only when the user named a brand.
    /// </summary>
    public static double Rank(string query, string foodName, string? brand, string? dataType, bool brandRequested)
    {
        var score = Score(query, foodName, brand);
        if (score == 0) return 0;
        var queryTokens = Tokens(query);
        var extra = Tokens(foodName).Count(t => !GenericMarkers.Contains(t) && !queryTokens.Contains(t));
        var generic = foodName.Contains(" NS as to ", StringComparison.OrdinalIgnoreCase) || foodName.EndsWith(" NFS", StringComparison.OrdinalIgnoreCase)
            || foodName.Contains(", NFS", StringComparison.OrdinalIgnoreCase);
        var typeBonus = brandRequested
            ? (brand is not null ? 0.1 : 0)
            : dataType switch { "Survey (FNDDS)" => 0.1, "Foundation" => 0.08, "SR Legacy" => 0.06, _ => brand is null ? 0.03 : 0 };
        return score + typeBonus + (generic && !brandRequested ? 0.05 : 0) - (0.01 * extra);
    }

    public static IReadOnlyList<string> SearchTerms(string query) => Tokens(query);

    public static double Score(string query, string foodName, string? brand = null)
    {
        var q = Tokens(query);
        if (q.Count == 0) return 0;
        var target = Tokens(foodName + " " + (brand ?? ""));
        var matched = q.Count(t => target.Any(x => x == t || x.StartsWith(t, StringComparison.Ordinal) || t.StartsWith(x, StringComparison.Ordinal)));
        return (double)matched / q.Count;
    }

    private static List<string> Tokens(string s) =>
        s.ToLowerInvariant().Split([' ', ',', '(', ')', '-', '/', '.', ';', ':', '\'', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Length > 3 && t.EndsWith('s') ? t[..^1] : t)
            .Where(t => !StopWords.Contains(t)).Distinct().ToList();
}

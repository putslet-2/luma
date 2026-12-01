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

    /// <summary>Added again from a recent item, yesterday's meal or a favourite (values copied as logged).</summary>
    Repeat,

    /// <summary>A suggested meal (Brazilian meals built from TACO foods).</summary>
    Suggestion,
}

/// <summary>
/// One item as understood by the AI. Deliberately contains NO nutrition values: the AI identifies
/// foods and quantities; nutrition always comes from the food database.
/// </summary>
public sealed record ParsedMealItem
{
    public required string Name { get; init; }

    /// <summary>The same food named in the user's language when that isn't English (e.g. Portuguese).</summary>
    public string? LocalName { get; init; }
    public string? Brand { get; init; }
    public required double Quantity { get; init; }

    /// <summary>Raw unit text from the AI, normalised by <see cref="ParsedMealValidator"/>.</summary>
    public required string Unit { get; init; }

    /// <summary>For portions, what one portion is ("slice", "cup", "medium").</summary>
    public string? PortionDescription { get; init; }
    public string CookingMethod { get; init; } = "unknown";
    public string Confidence { get; init; } = "medium";

    /// <summary>For household measures ("2 slices"): the AI's estimate of the total weight in grams (or ml).
    /// Used only when the database has no matching standard portion, and always shown as an estimate.</summary>
    public double? EstimatedGrams { get; init; }

    /// <summary>Photo only: the food is on a separate plate/bowl or in the background, so it may not be the user's.</summary>
    public bool SeparateDish { get; init; }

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
    string Name, string? LocalName, string? Brand, double Quantity, QuantityUnit Unit, string? PortionDescription,
    CookingMethod CookingMethod, Confidence Confidence, double? QuantityMin, double? QuantityMax, double? EstimatedGrams = null,
    bool SeparateDish = false);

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

            var localName = string.IsNullOrWhiteSpace(raw.LocalName) ? null : Clean(raw.LocalName!);
            if (localName is { Length: > 120 } || string.Equals(localName, name, StringComparison.OrdinalIgnoreCase)) localName = null;
            items.Add(new ValidatedItem(
                name, localName, string.IsNullOrWhiteSpace(raw.Brand) ? null : Clean(raw.Brand!), Math.Round(quantity, 1), unit,
                string.IsNullOrWhiteSpace(raw.PortionDescription) ? null : Clean(raw.PortionDescription!),
                Enum.TryParse<CookingMethod>(raw.CookingMethod, true, out var cm) ? cm : CookingMethod.Unknown,
                Enum.TryParse<Confidence>(raw.Confidence, true, out var cf) ? cf : Confidence.Low,
                min is { } m1 ? Math.Round(m1, 1) : null, maxRange is { } m2 ? Math.Round(m2, 1) : null,
                unit == QuantityUnit.Portion && raw.EstimatedGrams is { } eg && eg > 0 && eg <= rules.MaximumGramsOrMillilitres ? Math.Round(eg, 1) : null,
                raw.SeparateDish));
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
        // Ignore numbers and short words ("1", "de", "of"), which would match any portion ("colher de sopa").
        var words = description.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 2 && !w.All(char.IsDigit)).Select(w => w.TrimEnd('s')).ToArray();
        return portions
            .Select(p => (p, score: words.Count(w => p.Description.Contains(w, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.p.Description.Length)
            .Select(x => x.p).FirstOrDefault();
    }
}

/// <summary>
/// Matches AI-identified items against database food names in English, Portuguese and French.
/// Words are split into FOOD words (must match: "chicken", "feijão", "carotte") and MODIFIER words
/// (preparation/state: "raw", "grilled", "cozido", "râpé", "smoked", "white" — only a bonus). Generic nouns
/// such as "carne"/"meat"/"viande" never count as a match. Accents, plurals and Portuguese gender endings
/// are normalised on both sides ("cozida" = "cozido", "feijão" = "feijao").
/// </summary>
public static class FoodMatcher
{
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "of", "with", "and", "the", "a", "an", "in", "on", "de", "do", "da", "dos", "das", "com", "e", "em", "ao",
        "du", "des", "le", "la", "les", "et", "au", "aux", "en", "a",
    };

    /// <summary>Category words that say nothing about which food it is.</summary>
    private static readonly HashSet<string> GenericNouns = new HashSet<string>(StringComparer.Ordinal)
        { "meat", "carne", "viande", "food", "alimento", "aliment" }.Select(Normalise).ToHashSet(StringComparer.Ordinal);

    /// <summary>Preparation, state and colour words (normalised). Present = small bonus; absent = no penalty.</summary>
    private static readonly HashSet<string> Modifiers = new HashSet<string>(StringComparer.Ordinal)
    {
        "raw", "cru", "crue", "fresh", "fresc", "frai", "fraiche", "cooked", "cozid", "cuit", "cuite", "boiled", "bouilli",
        "grilled", "grelhad", "grille", "fried", "frit", "roasted", "assad", "roti", "baked", "four", "steamed", "vapeur",
        "stewed", "ensopad", "braise", "sauteed", "refogad", "saute", "toasted", "torrad", "grated", "ralad", "rape",
        "sliced", "fatiad", "tranche", "chopped", "picad", "hache", "diced", "mixed", "cut", "smoked", "defumad", "fume",
        "dried", "sec", "seca", "seco", "white", "branc", "blanc", "whole", "inteir", "entier", "plain", "natural", "nature",
        "salted", "salgad", "sale", "cured", "breaded", "empanad", "milanesa", "pane", "puree", "pure", "mashed",
    }.Select(Normalise).ToHashSet(StringComparer.Ordinal);

    /// <summary>Preparation groups. A food prepared in a different group than requested ranks lower
    /// ("grilled" chicken vs "à milanesa"; raw tomato vs "purê").</summary>
    private static readonly Dictionary<string, string> Preparation = new Dictionary<string, string[]>
    {
        ["raw"] = ["raw", "cru", "crue", "crua", "fresh", "fresco", "frais"],
        ["moist"] = ["boiled", "cooked", "cozido", "cozida", "cuit", "cuite", "bouilli", "steamed", "vapeur", "stewed", "ensopado", "braise"],
        ["dry"] = ["grilled", "grelhado", "grelhada", "grille", "roasted", "assado", "assada", "roti", "baked", "four", "toasted", "torrado"],
        ["fried"] = ["fried", "frito", "frita", "frit", "frite", "sauteed", "refogado", "refogada", "saute"],
        ["breaded"] = ["breaded", "empanado", "empanada", "milanesa", "pane"],
        ["pureed"] = ["puree", "pure", "mashed"],
    }.SelectMany(g => g.Value.Select(w => (w: Normalise(w), g.Key))).GroupBy(x => x.w).ToDictionary(x => x.Key, x => x.First().Key, StringComparer.Ordinal);

    /// <summary>Words USDA FNDDS uses to mark generic entries ("NS as to fat", "NFS"); not counted as extra detail.</summary>
    private static readonly HashSet<string> GenericMarkers = new HashSet<string>(StringComparer.Ordinal)
        { "n", "ns", "nfs", "as", "to", "not", "further", "specified", "no", "added", "fat" }.Select(Normalise).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Ranks a database food for an AI-identified item. Food-word match first; then, when no brand was named,
    /// a preference for the official tables (Ciqual/TACO), then USDA FNDDS generic entries; foods named after
    /// the item ("Butter, …") over foods that merely contain it ("Cocoa butter"); matching preparation/state
    /// words; fewer extra descriptive words. Branded foods rank first only when the user named a brand.
    /// </summary>
    public static double Rank(string query, string foodName, string? brand, string? dataType, bool brandRequested)
    {
        var score = Score(query, foodName, brand);
        if (score == 0) return 0;
        var queryTokens = Tokens(query);
        var extra = Tokens(foodName).Count(t => !GenericMarkers.Contains(t) && !Modifiers.Contains(t) && !queryTokens.Contains(t));
        var generic = foodName.Contains(" NS as to ", StringComparison.OrdinalIgnoreCase) || foodName.EndsWith(" NFS", StringComparison.OrdinalIgnoreCase)
            || foodName.Contains(", NFS", StringComparison.OrdinalIgnoreCase);
        var typeBonus = brandRequested
            ? (brand is not null ? 0.1 : 0)
            : dataType switch
            {
                "Ciqual" or "TACO" => 0.12,           // official European / Brazilian reference tables
                "Survey (FNDDS)" => 0.1, "Foundation" => 0.08, "SR Legacy" => 0.06,
                "Open Food Facts" => -0.02,            // unverified packaged product when no brand was asked for
                _ => brand is null ? 0.03 : 0,
            };
        return score + typeBonus + (generic && !brandRequested ? 0.05 : 0) + HeadBonus(query, foodName)
               + ModifierBonus(query, foodName) - PreparationPenalty(query, foodName) - (0.01 * extra);
    }

    /// <summary>-0.15 when the item names a preparation and the food is prepared in a different way only.</summary>
    private static double PreparationPenalty(string query, string foodName)
    {
        var wanted = Tokens(query).Select(t => Preparation.GetValueOrDefault(t)).OfType<string>().ToHashSet();
        if (wanted.Count == 0) return 0;
        var has = Tokens(foodName).Select(t => Preparation.GetValueOrDefault(t)).OfType<string>().ToHashSet();
        if (has.Count == 0 || has.Overlaps(wanted)) return 0;
        // "cooked" is compatible with any cooked method; a raw request conflicts with any cooking and vice versa.
        if (has.Contains("moist") && !wanted.Contains("raw")) return 0;
        return 0.15;
    }

    /// <summary>Raw lower-case search terms for database LIKE queries (no normalisation, so accents still match).</summary>
    public static IReadOnlyList<string> SearchTerms(string query) =>
        Split(query).Where(t => !StopWords.Contains(t) && !GenericNouns.Contains(Normalise(t))).Distinct().ToList() is { Count: > 0 } terms
            ? terms
            : Split(query).Distinct().ToList();

    /// <summary>Share of the item's food words found in the food's name (or brand), 0–1.</summary>
    public static double Score(string query, string foodName, string? brand = null)
    {
        var q = Tokens(query);
        var core = q.Where(t => !Modifiers.Contains(t)).ToList();
        if (core.Count == 0) core = q; // e.g. "carne seca cozida": only modifiers left, so use them
        if (core.Count == 0) return 0;
        var target = Tokens(foodName + " " + (brand ?? ""));
        return (double)core.Count(t => target.Any(x => Same(t, x))) / core.Count;
    }

    private static bool Same(string a, string b) =>
        a == b || (a.Length >= 4 && b.Length >= 4 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)));

    /// <summary>+0.04 per matching preparation/state word ("raw", "grelhado", "râpé"), at most +0.08.</summary>
    private static double ModifierBonus(string query, string foodName)
    {
        var target = Tokens(foodName);
        var hits = Tokens(query).Count(t => Modifiers.Contains(t) && target.Contains(t));
        return Math.Min(2, hits) * 0.04;
    }

    /// <summary>
    /// Composition tables name foods "Noun, details" ("Butter, unsalted"; "Banana, pulp, raw"). A food whose
    /// first segment is exactly the item's main food word gets a bonus over foods that merely contain the word
    /// ("Cocoa butter", "Banana nectar", "Sandwich, …, wholemeal bread"). Generic nouns ("Carne, …") get none.
    /// </summary>
    private static double HeadBonus(string query, string foodName)
    {
        static string Head(string s) => string.Join(' ', Tokens(s.Split(',')[0]).Where(t => !Modifiers.Contains(t)));
        var q = Head(query);
        var f = Head(foodName);
        if (q.Length == 0 || f.Length == 0) return 0;
        if (q == f) return 0.15;
        return f.Split(' ')[0] == q.Split(' ')[0] && f.Split(' ').Length == 1 ? 0.08 : 0;
    }

    /// <summary>Lower-case without accents ("Feijão" → "feijao"), as the database's search text is stored.</summary>
    public static string Fold(string s)
    {
        var decomposed = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    /// <summary>
    /// Database LIKE patterns for a search: one per food word, accent-free and stemmed so gender and plural
    /// forms match ("moída" finds "moído", "feijao" finds "Feijão").
    /// </summary>
    public static IReadOnlyList<string> SearchPatterns(string query) =>
        SearchTerms(query).Select(Normalise).Where(t => t.Length > 0).Distinct()
            .Select(t => "%" + t.Replace("%", "").Replace("_", "").Replace("\\", "") + "%").Where(p => p.Length > 2).ToList();

    /// <summary>Everyday names that the reference tables word differently ("arroz branco" is TACO's "Arroz, tipo 1").</summary>
    private static readonly (string[] When, string Add)[] Aliases =
    [
        (["arroz", "branc"], "tipo 1"),
        (["pao", "sal"], "trigo frances"),
        (["cafe", "preto"], "infusao"),
        (["frango", "file"], "peito"),
    ];

    /// <summary>One-word searches mean the everyday version ("arroz" is white rice, "leite" is cow's milk).</summary>
    private static readonly Dictionary<string, string> SingleWordAliases = new(StringComparer.Ordinal)
    {
        ["arroz"] = "tipo 1", ["frango"] = "peito sem pele", ["leite"] = "vaca integral", ["cafe"] = "infusao",
        ["feijao"] = "carioca", ["pao"] = "trigo frances", ["carne"] = "bovina", ["queijo"] = "minas frescal",
    };

    /// <summary>The query with alias words added, used for ranking only.</summary>
    public static string ExpandAliases(string query)
    {
        var tokens = Tokens(query);
        var extra = Aliases.Where(a => a.When.All(w => tokens.Contains(w))).Select(a => a.Add).ToList();
        var words = Split(query).Select(Fold).Where(w => !StopWords.Contains(w)).ToList();
        if (words.Count == 1 && SingleWordAliases.TryGetValue(words[0], out var single)) extra.Add(single);
        return extra.Count == 0 ? query : query + " " + string.Join(' ', extra);
    }

    /// <summary>The food's name without preparation words or numbers ("Arroz, tipo 1, cozido" → "arroz tipo"),
    /// to find the raw and cooked versions of the same food.</summary>
    public static string BaseName(string foodName) =>
        string.Join(' ', Tokens(foodName).Where(t => !Preparation.ContainsKey(t) && !t.Any(char.IsDigit)));

    /// <summary>"raw", "moist", "dry", "fried"… for the preparation words in a name (empty when none).</summary>
    public static IReadOnlySet<string> PreparationOf(string text) =>
        Tokens(text).Select(t => Preparation.GetValueOrDefault(t)).OfType<string>().ToHashSet();

    /// <summary>
    /// Replaces misspelt food words with the closest word from the candidate names ("frnago" → "frango",
    /// "bananna" → "banana"). A word is only replaced when it matches no candidate as typed and a candidate
    /// word with the same first letter is at most 1 edit away (2 for words of 6+ letters). Returns the query
    /// unchanged otherwise.
    /// </summary>
    public static string CorrectTypos(string query, IEnumerable<string> candidateNames)
    {
        var vocabulary = candidateNames.SelectMany(n => Split(n)).Select(Fold).Where(w => w.Length >= 3 && !w.Any(char.IsDigit))
            .ToHashSet(StringComparer.Ordinal);
        if (vocabulary.Count == 0) return query;
        var stems = vocabulary.Select(Normalise).ToHashSet(StringComparer.Ordinal);
        var changed = false;
        var words = Split(query).Select(w =>
        {
            var folded = Fold(w);
            // Leave words that are spelt like a candidate word, or that start one (still being typed: "bana").
            if (folded.Length < 4 || StopWords.Contains(folded) || stems.Contains(Normalise(folded))
                || vocabulary.Any(v => v.StartsWith(folded, StringComparison.Ordinal))) return w;
            var limit = folded.Length >= 6 ? 2 : 1;
            // Typos rarely change the first letter; requiring it keeps brands such as "danone" from becoming "anone".
            var best = vocabulary.Where(v => v[0] == folded[0]).Select(v => (v, d: EditDistance(folded, v, limit))).Where(x => x.d <= limit)
                .OrderBy(x => x.d).ThenBy(x => Math.Abs(x.v.Length - folded.Length)).Select(x => x.v).FirstOrDefault();
            if (best is null) return w;
            changed = true;
            return best;
        }).ToList();
        return changed ? string.Join(' ', words) : query;
    }

    /// <summary>Optimal string alignment distance (insertions, deletions, substitutions, adjacent swaps),
    /// stopping early once it exceeds <paramref name="limit"/>.</summary>
    public static int EditDistance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                rowMin = Math.Min(rowMin, v);
            }

            if (rowMin > limit) return limit + 1;
        }

        return d[a.Length, b.Length];
    }

    /// <summary>
    /// True when the food is named after the query's words: every food word of its first segment appears in the
    /// query ("Arroz, tipo 1" for "arroz branco"; "Frango, peito" for "peito de frango"), unlike foods that only
    /// mention them later ("Beverages, THE COCA-COLA COMPANY" for "coca cola").
    /// </summary>
    public static bool NamedAfter(string query, string foodName)
    {
        var head = Tokens(foodName.Split(',')[0]).Where(t => !Modifiers.Contains(t)).ToList();
        var q = Tokens(query);
        return head.Count > 0 && head.All(h => q.Any(t => Same(t, h)));
    }

    /// <summary>True when the query names any word of this brand ("coca cola" and "Coca-Cola").</summary>
    public static bool NamesBrand(string query, string? brand) =>
        brand is not null && Tokens(brand).Intersect(Tokens(query)).Any();

    private static IEnumerable<string> Split(string s) =>
        s.ToLowerInvariant().Split([' ', ',', '(', ')', '-', '/', '.', ';', ':', '\'', '"', '%'], StringSplitOptions.RemoveEmptyEntries);

    private static List<string> Tokens(string s) =>
        Split(s).Where(t => !StopWords.Contains(t)).Select(Normalise).Where(t => t.Length > 0 && !GenericNouns.Contains(t)).Distinct().ToList();

    /// <summary>Lower-case, no accents, singular, and Portuguese/French gender endings removed.</summary>
    public static string Normalise(string token)
    {
        var t = Fold(token);
        if (t.Length > 3 && (t.EndsWith('s') || t.EndsWith('x'))) t = t[..^1];
        if (t.Length > 4 && (t.EndsWith('a') || t.EndsWith('o') || t.EndsWith('e'))) t = t[..^1];
        return t;
    }
}

using System.Globalization;

namespace Luma.Nutrition.FoodLogging;

public enum CompareNutrient
{
    Energy,
    Protein,
    Carbohydrate,
    Fat,
    Fibre,
}

/// <summary>One side of a comparison: the food's name, values per 100 of its base unit (null = not in the source).</summary>
public sealed record CompareInput(
    string Name, BaseUnit Unit, bool IsUserEntered,
    double? EnergyKcal, double? Protein, double? Carbohydrate, double? Fat, double? Fibre);

/// <summary>Values for the chosen amount. Null means the source has no value, never zero.</summary>
public sealed record CompareValues(int? EnergyKcal, double? Protein, double? Carbohydrate, double? Fat, double? Fibre);

public sealed record CompareSentence(string Code, string Text);

public sealed record CompareResult(double Amount, CompareValues A, CompareValues B, bool SameUnit, IReadOnlyList<CompareSentence> Sentences);

/// <summary>
/// Compares two foods at the same amount. The wording is neutral on purpose: it says which food has more of something,
/// never which is "better", and small differences are called similar rather than reported as if they mattered.
/// Values come straight from the food sources; nothing is estimated here.
/// </summary>
public static class FoodComparison
{
    public const double MinAmount = 1, MaxAmount = 2000;

    /// <summary>Energy differences within this many kcal, or within 10 %, are "similar".</summary>
    public const double SimilarKcal = 10;

    /// <summary>Gram differences under this are "similar".</summary>
    public const double SimilarGrams = 1;

    public static CompareResult Compare(CompareInput a, CompareInput b, double amount, string language)
    {
        if (amount is < MinAmount or > MaxAmount) throw new ArgumentOutOfRangeException(nameof(amount));
        var pt = ExplanationText.IsPortuguese(language);
        var culture = CultureInfo.GetCultureInfo(pt ? "pt-BR" : "en-GB");
        var va = Scale(a, amount);
        var vb = Scale(b, amount);
        var sameUnit = a.Unit == b.Unit;
        var sentences = new List<CompareSentence>();
        void Say(string code, string en, string ptText) => sentences.Add(new(code, pt ? ptText : en));

        var amountText = $"{amount.ToString("0.#", culture)} {(sameUnit ? UnitName(a.Unit) : pt ? "g ou ml" : "g or ml")}";
        if (!sameUnit)
            Say("compare_units", $"{Name(a)} is measured in {UnitName(a.Unit)} and {Name(b)} in {UnitName(b.Unit)}, so both are compared at {amount.ToString("0.#", culture)} of their own unit.",
                $"{Name(a)} é medido em {UnitName(a.Unit)} e {Name(b)} em {UnitName(b.Unit)}, então os dois são comparados em {amount.ToString("0.#", culture)} da própria unidade.");

        // Energy
        if (va.EnergyKcal is { } ea && vb.EnergyKcal is { } eb)
        {
            var diff = Math.Abs(ea - eb);
            if (diff <= Math.Max(SimilarKcal, 0.1 * Math.Max(ea, eb)))
                Say("compare_energy_similar", $"Both have similar energy in {amountText}.", $"Os dois têm energia parecida em {amountText}.");
            else
            {
                var (more, less) = ea > eb ? (a, b) : (b, a);
                Say("compare_energy_more", $"{Name(more)} has about {diff.ToString("N0", culture)} kcal more than {Name(less)} in {amountText}.",
                    $"{Name(more)} tem cerca de {diff.ToString("N0", culture)} kcal a mais que {Name(less)} em {amountText}.");
            }
        }

        foreach (var (n, en, ptName, x, y) in new[]
                 {
                     (CompareNutrient.Protein, "protein", "proteína", va.Protein, vb.Protein),
                     (CompareNutrient.Fibre, "fibre", "fibras", va.Fibre, vb.Fibre),
                     (CompareNutrient.Carbohydrate, "carbohydrate", "carboidrato", va.Carbohydrate, vb.Carbohydrate),
                     (CompareNutrient.Fat, "fat", "gordura", va.Fat, vb.Fat),
                 })
        {
            if (x is not { } gx || y is not { } gy) continue;
            var code = n.ToString().ToLowerInvariant();
            var diff = Math.Abs(gx - gy);
            if (diff < SimilarGrams)
                Say($"compare_{code}_similar", $"Similar {en}.", $"Quantidade de {ptName} parecida.");
            else
            {
                var more = gx > gy ? a : b;
                var g = Grams(diff, culture);
                Say($"compare_{code}_more", $"{Name(more)} has {g} g more {en}.",
                    $"{Name(more)} tem {g} g a mais de {ptName}.");
            }
        }

        foreach (var (side, v) in new[] { (a, va), (b, vb) })
        {
            var missing = new List<string>();
            if (v.EnergyKcal is null) missing.Add(pt ? "energia" : "energy");
            if (v.Protein is null) missing.Add(pt ? "proteína" : "protein");
            if (v.Carbohydrate is null) missing.Add(pt ? "carboidrato" : "carbohydrate");
            if (v.Fat is null) missing.Add(pt ? "gordura" : "fat");
            if (v.Fibre is null) missing.Add(pt ? "fibras" : "fibre");
            if (missing.Count > 0)
                Say("compare_missing", $"{Name(side)} has no {List(missing, "or")} value in its source, so that isn't compared.",
                    $"{Name(side)} não tem valor de {List(missing, "ou")} na fonte, então isso não é comparado.");
            if (side.IsUserEntered)
                Say("compare_user_food", $"{Name(side)} was entered by you, so its values aren't from a verified database.",
                    $"{Name(side)} foi cadastrado por você, então os valores não vêm de uma base verificada.");
        }

        Say("compare_context", "No food is good or bad on its own. What matters is how it fits into your day.",
            "Nenhum alimento é bom ou ruim sozinho. O que importa é como ele entra no seu dia.");
        return new CompareResult(amount, va, vb, sameUnit, sentences);
    }

    private static CompareValues Scale(CompareInput f, double amount)
    {
        var k = amount / 100.0;
        return new CompareValues(
            f.EnergyKcal is { } e ? (int)Math.Round(e * k, MidpointRounding.AwayFromZero) : null,
            OneDecimal(f.Protein, k), OneDecimal(f.Carbohydrate, k), OneDecimal(f.Fat, k), OneDecimal(f.Fibre, k));
    }

    private static double? OneDecimal(double? per100, double k) => per100 is { } v ? Math.Round(v * k, 1, MidpointRounding.AwayFromZero) : null;

    private static string Grams(double g, CultureInfo c) => g >= 10 ? Math.Round(g, MidpointRounding.AwayFromZero).ToString("N0", c) : g.ToString("0.#", c);

    /// <summary>"fat", "carbohydrate or fat", "energy, protein or fat".</summary>
    private static string List(List<string> items, string or) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items[..^1])} {or} {items[^1]}";

    private static string UnitName(BaseUnit u) => u == BaseUnit.Millilitre ? "ml" : "g";

    private static string Name(CompareInput f) => f.Name.Trim();
}

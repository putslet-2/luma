using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Luma.Nutrition.FoodLogging;

/// <summary>Kitchen measures people use instead of a scale.</summary>
public enum Measure
{
    Teaspoon,
    Tablespoon,
    ServingSpoon,
    Skimmer,
    Ladle,
    Cup,
    Glass,
    Pot,
    Slice,
    Piece,
    Unit,
    Leaf,
    Fillet,
    Steak,
    Handful,
}

/// <summary>A household measure of one food: how many grams (or ml) one level-to-heaped spoon, ladle, unit… usually holds.</summary>
public sealed record HouseholdMeasure(Measure Measure, double Amount, bool IsDefault);

/// <summary>
/// Household measures for common foods, so people without a kitchen scale can log "1 concha de feijão" or "2 colheres de
/// sopa de arroz". Weights are typical values for Brazilian home measures (medium-sized, normally filled) and are
/// approximate by nature: the app always shows them as "≈" with the grams, and people can switch to grams at any time.
/// Foods are recognised from their name in Portuguese or English; foods with no rule get no household measures
/// (rather than a guessed one), except liquids, whose spoon and glass volumes are standard.
/// </summary>
public static class HouseholdMeasures
{
    /// <summary>
    /// A food is recognised when all words of any one alternative appear in its name (in any order) and none of the
    /// excluded words do. The first measure is the default.
    /// </summary>
    private sealed record Rule(string[][] Alternatives, string[] NoneOf, (Measure Measure, double Amount)[] Measures)
    {
        public bool Matches(HashSet<string> words) => Alternatives.Any(a => a.All(words.Contains)) && !NoneOf.Any(words.Contains);
    }

    // Rules are tried in order and the first match wins, so prepared dishes and specific foods come before ingredients.
    private static readonly Rule[] Rules = Build();

    private static Rule[] Build()
    {
        var list = new List<Rule>();
        void Add(string alternatives, string noneOf, params (Measure, double)[] measures) => list.Add(new Rule(
            alternatives.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split(' ')).ToArray(),
            noneOf.Split('|', StringSplitOptions.RemoveEmptyEntries),
            measures));

        const Measure Tsp = Measure.Teaspoon, Tbsp = Measure.Tablespoon, Serving = Measure.ServingSpoon, Skimmer = Measure.Skimmer,
            Ladle = Measure.Ladle, Cup = Measure.Cup, Glass = Measure.Glass, Pot = Measure.Pot, Slice = Measure.Slice, Piece = Measure.Piece,
            Unit = Measure.Unit, Leaf = Measure.Leaf, Fillet = Measure.Fillet, Steak = Measure.Steak, Handful = Measure.Handful;

        Add("bolo, cake", "", (Slice, 60));
        Add("tapioca", "farinha|flour", (Unit, 70), (Tbsp, 15));
        Add("cuscuz, couscous", "", (Piece, 100), (Tbsp, 30));
        Add("omelete, omelette", "", (Unit, 120));
        Add("pao de queijo, cheese bread", "", (Unit, 30));
        Add("pao frances, french roll, bread roll", "", (Unit, 50));
        Add("pao, bread, torrada, toast", "", (Slice, 25));
        Add("arroz cozido, rice cooked, rice boiled", "", (Skimmer, 85), (Serving, 45), (Tbsp, 25));
        Add("feijao cozido, beans cooked, bean cooked, beans boiled, bean boiled", "broto|sprout|sprouts", (Ladle, 100), (Tbsp, 20));
        Add("macarrao cozido, pasta cooked, spaghetti cooked, pasta boiled", "", (Skimmer, 110), (Cup, 140));
        Add("farofa, farinha mandioca, cassava flour", "", (Tbsp, 15));
        Add("aveia, oat, oats", "", (Tbsp, 15), (Cup, 80));
        Add("granola", "", (Tbsp, 10), (Cup, 110));
        Add("acucar, sugar", "", (Tsp, 4), (Tbsp, 12));
        Add("mel, honey", "", (Tsp, 7), (Tbsp, 20));
        Add("azeite, oleo, olive oil, vegetable oil, oil", "", (Tbsp, 13), (Tsp, 4));
        Add("manteiga, margarina, butter, margarine", "amendoim|peanut", (Tsp, 5), (Tbsp, 14));
        Add("requeijao, cream cheese", "", (Tbsp, 30));
        Add("pasta amendoim, peanut butter", "", (Tbsp, 15));
        Add("iogurte, yogurt, yoghurt", "", (Pot, 170), (Tbsp, 20));
        Add("leite, milk", "po|powder|coco|coconut", (Glass, 200), (Cup, 240), (Tbsp, 15));
        Add("cafe infusao, coffee brewed, brewed coffee, cafe coado", "", (Cup, 150));
        Add("suco, juice", "concentrado|concentrate", (Glass, 200));
        Add("ovo, egg", "codorna|quail|po|powder|clara|gema|white|yolk|plant", (Unit, 50));
        Add("parmesao, parmesan", "", (Tbsp, 6));
        Add("mozarela, mussarela, mozzarella, queijo prato", "", (Slice, 15));
        Add("queijo, cheese, ricota, ricotta", "", (Slice, 30));
        Add("tofu", "", (Piece, 50));

        // Fruit
        Add("banana", "", (Unit, 65));
        Add("maca, apple", "", (Unit, 130));
        Add("laranja, orange", "suco|juice", (Unit, 140));
        Add("tangerina, mexerica, tangerine, mandarin", "suco|juice", (Unit, 100));
        Add("goiabada, guava paste, goiaba doce", "", (Slice, 30));
        Add("goiaba, guava", "", (Unit, 170));
        Add("mamao, papaya", "doce|calda", (Slice, 150));
        Add("melancia, watermelon", "", (Slice, 200));
        Add("melao, melon", "", (Slice, 100));
        Add("abacaxi, pineapple", "", (Slice, 75));
        Add("manga, mango", "", (Unit, 200));
        Add("morango, strawberry", "", (Cup, 150), (Unit, 12));
        Add("abacate, avocado", "", (Tbsp, 30));
        Add("acai", "", (Cup, 200));

        // Vegetables
        Add("alface, lettuce", "", (Leaf, 10));
        Add("tomate, tomato", "molho|sauce|extrato|paste", (Slice, 15), (Unit, 100));
        Add("pepino, cucumber", "", (Slice, 10));
        Add("couve, kale, collard", "flor", (Tbsp, 20));
        Add("batata, potato, mandioca, aipim, macaxeira, cassava, inhame, cara, yam", "chips|frita|fried|farinha|flour|farofa", (Piece, 60), (Tbsp, 30));
        Add("cenoura, carrot, chuchu, chayote, abobrinha, zucchini, courgette, abobora, pumpkin, squash, beterraba, beetroot, beet, brocolis, broccoli, " +
            "couve flor, cauliflower, vagem, green beans, berinjela, eggplant, aubergine, quiabo, okra", "doce|cake|bolo|soup|sopa|juice|suco", (Tbsp, 25), (Serving, 50));

        // Meat and fish
        Add("frango peito, chicken breast", "", (Fillet, 100));
        Add("sobrecoxa, chicken thigh", "", (Unit, 90));
        Add("frango coxa, drumstick", "", (Unit, 60));
        Add("moido, moida, ground beef, minced beef, mince", "", (Serving, 50), (Tbsp, 25));
        Add("bife, steak, patinho, alcatra, contrafile, file mignon, picanha", "", (Steak, 100));
        Add("peixe, fish, salmao, salmon, tilapia, pescada, merluza, hake, cod, bacalhau", "", (Fillet, 120));

        // Nuts
        Add("castanha, nut, nuts, amendoa, almond, noz, walnut", "", (Handful, 20), (Unit, 4));
        Add("amendoim, peanut", "", (Handful, 20), (Tbsp, 15));
        return [.. list];
    }

    /// <summary>Household measures for a food, default first. Empty when the food isn't recognised (and isn't a liquid).</summary>
    public static IReadOnlyList<HouseholdMeasure> For(string name, string? alternateName, BaseUnit baseUnit)
    {
        foreach (var text in new[] { name, alternateName }.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            var words = Normalise(text!).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            if (Rules.FirstOrDefault(r => r.Matches(words)) is { } rule)
                return rule.Measures.Select((m, i) => new HouseholdMeasure(m.Measure, m.Amount, i == 0)).ToList();
        }

        return baseUnit == BaseUnit.Millilitre
            ? [new(Measure.Glass, 200, true), new(Measure.Cup, 240, false), new(Measure.Tablespoon, 15, false), new(Measure.Teaspoon, 5, false)]
            : [];
    }

    /// <summary>"colher de sopa" / "tablespoon".</summary>
    public static string Name(Measure m, string language)
    {
        var pt = language.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
        return m switch
        {
            Measure.Teaspoon => pt ? "colher de chá" : "teaspoon",
            Measure.Tablespoon => pt ? "colher de sopa" : "tablespoon",
            Measure.ServingSpoon => pt ? "colher de servir" : "serving spoon",
            Measure.Skimmer => pt ? "escumadeira" : "slotted serving spoon",
            Measure.Ladle => pt ? "concha" : "ladle",
            Measure.Cup => pt ? "xícara" : "cup",
            Measure.Glass => pt ? "copo" : "glass",
            Measure.Pot => pt ? "pote" : "pot",
            Measure.Slice => pt ? "fatia" : "slice",
            Measure.Piece => pt ? "pedaço" : "piece",
            Measure.Unit => pt ? "unidade" : "unit",
            Measure.Leaf => pt ? "folha" : "leaf",
            Measure.Fillet => pt ? "filé" : "fillet",
            Measure.Steak => pt ? "bife" : "steak",
            Measure.Handful => pt ? "punhado" : "handful",
            _ => m.ToString(),
        };
    }

    /// <summary>A stable id for a food's household measure, so it can be chosen like a stored portion.</summary>
    public static Guid Id(Guid foodId, Measure m)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes($"household:{foodId:N}:{m}"));
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x30); // version 3 (name-based)
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    /// <summary>Lower case, no accents, punctuation as spaces: "Feijão, carioca, cozido" → "feijao carioca cozido".</summary>
    public static string Normalise(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

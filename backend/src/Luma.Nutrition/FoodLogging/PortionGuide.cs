using Luma.Nutrition.Learning;

namespace Luma.Nutrition.FoodLogging;

/// <summary>One hand-size rule of thumb ("a palm of chicken").</summary>
public sealed record HandGuide(string Id, LocalText Name, LocalText FoodGroup, LocalText Roughly, LocalText Examples);

/// <summary>A common food and the household measures people use for it. Weights come from <see cref="HouseholdMeasures"/>.</summary>
public sealed record PortionExample(string Id, LocalText Food, BaseUnit Unit, IReadOnlyList<HouseholdMeasure> Measures);

public sealed record PortionGroup(string Id, LocalText Title, IReadOnlyList<PortionExample> Items);

/// <summary>
/// The visual portion guide: hand-size rules of thumb plus common foods with their spoon, ladle and unit weights.
/// Everything here is approximate by nature and labelled so. The weights are not duplicated: each example is looked up
/// in <see cref="HouseholdMeasures"/>, the same table food logging uses, so the guide and the log never disagree.
/// Not yet reviewed by a registered dietitian (like the Academy lessons).
/// </summary>
public static class PortionGuide
{
    /// <summary>The Academy lesson that explains portions without a scale.</summary>
    public const string LessonId = "meals-portions";

    public const bool Reviewed = false;

    private static LocalText T(string en, string pt) => new(en, pt);

    public static readonly IReadOnlyList<HandGuide> Hands =
    [
        new("palm",
            T("Palm", "Palma da mão"),
            T("Protein foods", "Proteínas"),
            T("The size and thickness of your palm, without fingers: roughly 100–120 g of cooked meat, chicken or fish.",
              "O tamanho e a espessura da palma, sem os dedos: cerca de 100–120 g de carne, frango ou peixe cozidos."),
            T("Chicken breast, a steak, a fish fillet, 2 eggs, tofu", "Peito de frango, um bife, um filé de peixe, 2 ovos, tofu")),
        new("fist",
            T("Fist", "Punho fechado"),
            T("Vegetables", "Legumes e verduras"),
            T("About the size of your fist: roughly 1 cup of vegetables.", "Mais ou menos o tamanho do punho: cerca de 1 xícara de legumes."),
            T("Salad, cooked carrots, broccoli, courgette, tomatoes", "Salada, cenoura cozida, brócolis, abobrinha, tomate")),
        new("cupped-hand",
            T("Cupped hand", "Mão em concha"),
            T("Carbohydrate foods", "Carboidratos"),
            T("What fits in one cupped hand: roughly half a cup, such as 80–100 g of cooked rice or beans.",
              "O que cabe em uma mão em concha: cerca de meia xícara, como 80–100 g de arroz ou feijão cozidos."),
            T("Rice, beans, pasta, potato, cassava, fruit", "Arroz, feijão, macarrão, batata, mandioca, frutas")),
        new("thumb",
            T("Thumb", "Polegar"),
            T("Fats", "Gorduras"),
            T("The length of your whole thumb: roughly 1 tablespoon.", "O comprimento do polegar inteiro: cerca de 1 colher de sopa."),
            T("Olive oil, butter, peanut butter, nuts", "Azeite, manteiga, pasta de amendoim, castanhas")),
    ];

    public static readonly LocalText Note = T(
        "These are rough guides, not rules. Hands differ in size, which helps: bigger people often have bigger hands. Your targets still come from your profile, and weights are typical values, so they're shown with ≈.",
        "São referências aproximadas, não regras. As mãos têm tamanhos diferentes, e isso ajuda: pessoas maiores costumam ter mãos maiores. Suas metas continuam vindo do seu perfil, e os pesos são valores típicos, por isso aparecem com ≈.");

    /// <param name="Lookup">The name looked up in <see cref="HouseholdMeasures"/> (how a food table would name it).</param>
    private sealed record Item(string Id, string En, string Pt, string Lookup, BaseUnit Unit = BaseUnit.Gram);

    private static readonly (string Id, string En, string Pt, Item[] Items)[] Groups =
    [
        ("grains", "Rice, bread and grains", "Arroz, pães e cereais",
        [
            new("rice", "Rice, cooked", "Arroz cozido", "arroz cozido"),
            new("pasta", "Pasta, cooked", "Macarrão cozido", "macarrao cozido"),
            new("bread-roll", "Bread roll", "Pão francês", "pao frances"),
            new("bread-slice", "Sliced bread", "Pão de forma", "pao"),
            new("tapioca", "Tapioca", "Tapioca", "tapioca"),
            new("couscous", "Couscous (cuscuz)", "Cuscuz", "cuscuz"),
            new("oats", "Oats", "Aveia", "aveia"),
        ]),
        ("beans", "Beans", "Feijões", [new("beans", "Beans, cooked", "Feijão cozido", "feijao cozido")]),
        ("protein", "Meat, fish and eggs", "Carnes, peixes e ovos",
        [
            new("chicken", "Chicken breast", "Peito de frango", "frango peito"),
            new("steak", "Beef steak", "Bife", "bife"),
            new("mince", "Minced beef", "Carne moída", "carne moida"),
            new("fish", "Fish fillet", "Filé de peixe", "peixe"),
            new("egg", "Egg", "Ovo", "ovo"),
        ]),
        ("dairy", "Milk, yoghurt and cheese", "Leite, iogurte e queijos",
        [
            new("milk", "Milk", "Leite", "leite", BaseUnit.Millilitre),
            new("yoghurt", "Yoghurt", "Iogurte", "iogurte"),
            new("cheese", "Cheese", "Queijo", "queijo"),
            new("cream-cheese", "Cream cheese (requeijão)", "Requeijão", "requeijao"),
        ]),
        ("fruit", "Fruit", "Frutas",
        [
            new("banana", "Banana", "Banana", "banana"),
            new("apple", "Apple", "Maçã", "maca"),
            new("orange", "Orange", "Laranja", "laranja"),
            new("papaya", "Papaya", "Mamão", "mamao"),
            new("watermelon", "Watermelon", "Melancia", "melancia"),
        ]),
        ("vegetables", "Vegetables and potatoes", "Legumes, verduras e batatas",
        [
            new("lettuce", "Lettuce", "Alface", "alface"),
            new("tomato", "Tomato", "Tomate", "tomate"),
            new("carrot", "Carrot, cooked", "Cenoura cozida", "cenoura"),
            new("potato", "Potato or cassava", "Batata ou mandioca", "batata"),
        ]),
        ("fats", "Oils, spreads and extras", "Óleos, pastas e extras",
        [
            new("olive-oil", "Olive oil", "Azeite", "azeite", BaseUnit.Millilitre),
            new("butter", "Butter", "Manteiga", "manteiga"),
            new("peanut-butter", "Peanut butter", "Pasta de amendoim", "pasta amendoim"),
            new("nuts", "Nuts", "Castanhas", "castanha"),
            new("sugar", "Sugar", "Açúcar", "acucar"),
            new("honey", "Honey", "Mel", "mel"),
        ]),
    ];

    /// <summary>The food groups with their examples. Throws if an example no longer matches a household-measure rule.</summary>
    public static IReadOnlyList<PortionGroup> FoodGroups { get; } = Groups.Select(g => new PortionGroup(g.Id, T(g.En, g.Pt),
        g.Items.Select(i =>
        {
            var measures = HouseholdMeasures.For(i.Lookup, null, BaseUnit.Gram);
            if (measures.Count == 0) throw new InvalidOperationException($"Portion guide example '{i.Id}' has no household measures.");
            return new PortionExample(i.Id, T(i.En, i.Pt), i.Unit, measures);
        }).ToList())).ToList();
}

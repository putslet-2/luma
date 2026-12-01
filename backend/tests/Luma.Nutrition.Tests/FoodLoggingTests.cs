using Luma.Nutrition.FoodLogging;

namespace Luma.Nutrition.Tests;

public class ParsedMealValidatorTests
{
    private static readonly FoodLoggingRules Rules = new();

    private static ParsedMealItem Item(string name = "rice, white, cooked", double qty = 100, string unit = "g",
        double? min = null, double? max = null, string cooking = "boiled", string confidence = "high", string? portion = null) => new()
    {
        Name = name, Quantity = qty, Unit = unit, QuantityMin = min, QuantityMax = max, CookingMethod = cooking, Confidence = confidence,
        PortionDescription = portion,
    };

    private static ValidatedMeal V(params ParsedMealItem[] items) => ParsedMealValidator.Validate(new ParsedMeal { Items = items }, Rules);

    [Fact]
    public void ValidItem_IsNormalised()
    {
        var r = V(Item(name: "  rice,   white  ", unit: "Grams"));
        var i = Assert.Single(r.Items);
        Assert.Equal("rice, white", i.Name);
        Assert.Equal(QuantityUnit.Gram, i.Unit);
        Assert.Equal(CookingMethod.Boiled, i.CookingMethod);
        Assert.Equal(Confidence.High, i.Confidence);
        Assert.Empty(r.Issues);
    }

    [Theory]
    [InlineData("kg", 0.2, 200, QuantityUnit.Gram)]
    [InlineData("oz", 4, 113.4, QuantityUnit.Gram)]
    [InlineData("l", 0.33, 330, QuantityUnit.Millilitre)]
    [InlineData("mL", 250, 250, QuantityUnit.Millilitre)]
    [InlineData("gramas", 50, 50, QuantityUnit.Gram)]
    public void Units_AreConverted(string unit, double qty, double expected, QuantityUnit expectedUnit)
    {
        var i = Assert.Single(V(Item(qty: qty, unit: unit)).Items);
        Assert.Equal(expectedUnit, i.Unit);
        Assert.Equal(expected, i.Quantity, 1);
    }

    [Theory] // regression: a failed unit lookup used to zero the amount
    [InlineData("slice", 2)]
    [InlineData("cups", 1.5)]
    [InlineData("fatias", 2)]
    [InlineData("", 1)]
    public void HouseholdMeasure_BecomesPortion_KeepingTheAmount(string unit, double qty)
    {
        var i = Assert.Single(V(Item(qty: qty, unit: unit)).Items);
        Assert.Equal(QuantityUnit.Portion, i.Unit);
        Assert.Equal(qty, i.Quantity);
        Assert.Equal(unit.Length > 0 ? unit : null, i.PortionDescription);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidQuantity_IsDroppedAndReported(double qty)
    {
        var r = V(Item(qty: qty));
        Assert.Empty(r.Items);
        Assert.Contains("item_0_invalid_quantity", r.Issues);
    }

    [Theory]
    [InlineData(3000, "g", true)]
    [InlineData(3000.1, "g", false)]
    [InlineData(20, "portion", true)]
    [InlineData(21, "portion", false)]
    public void QuantityLimits_Boundaries(double qty, string unit, bool accepted) =>
        Assert.Equal(accepted, V(Item(qty: qty, unit: unit)).Items.Count == 1);

    [Fact]
    public void BlankOrHugeName_IsDropped()
    {
        var r = V(Item(name: "   "), Item(name: new string('x', 121)), Item());
        Assert.Single(r.Items);
        Assert.Contains("item_0_invalid_name", r.Issues);
        Assert.Contains("item_1_invalid_name", r.Issues);
    }

    [Fact]
    public void TooManyItems_IsCappedAndReported()
    {
        var r = V(Enumerable.Range(0, 25).Select(_ => Item()).ToArray());
        Assert.Equal(20, r.Items.Count);
        Assert.Contains("too_many_items", r.Issues);
    }

    [Theory]
    [InlineData("slice", 70.0, 70.0)]     // household measure: estimate kept
    [InlineData("g", 70.0, null)]         // grams given: no estimate needed
    [InlineData("slice", -5.0, null)]     // nonsense estimate dropped
    [InlineData("slice", 5000.0, null)]   // implausible estimate dropped
    public void EstimatedGrams_OnlyForPortions(string unit, double estimate, double? expected)
    {
        var item = new ParsedMealItem { Name = "bread", Quantity = 2, Unit = unit, EstimatedGrams = estimate };
        Assert.Equal(expected, Assert.Single(ParsedMealValidator.Validate(new ParsedMeal { Items = [item] }, Rules).Items).EstimatedGrams);
    }

    [Fact]
    public void PhotoRange_IsKeptWhenConsistent()
    {
        var i = Assert.Single(V(Item(qty: 120, min: 90, max: 160)).Items);
        Assert.Equal(90, i.QuantityMin);
        Assert.Equal(160, i.QuantityMax);
    }

    [Theory]
    [InlineData(130, 160)]   // min above quantity
    [InlineData(90, 110)]    // max below quantity
    [InlineData(0, 160)]     // zero min
    public void InconsistentRange_IsRemovedButItemKept(double min, double max)
    {
        var r = V(Item(qty: 120, min: min, max: max));
        var i = Assert.Single(r.Items);
        Assert.Null(i.QuantityMin);
        Assert.Contains("item_0_inconsistent_range", r.Issues);
    }

    [Fact]
    public void UnknownEnums_FallBackSafely()
    {
        var i = Assert.Single(V(Item(cooking: "sous-vide", confidence: "certain")).Items);
        Assert.Equal(CookingMethod.Unknown, i.CookingMethod);
        Assert.Equal(Confidence.Low, i.Confidence); // never upgrade confidence
    }

    [Theory]
    [InlineData("lunch", "Lunch")]
    [InlineData("SNACK", "Snack")]
    [InlineData("brunch", null)]
    [InlineData(null, null)]
    public void MealType_IsValidated(string? input, string? expected) =>
        Assert.Equal(expected, ParsedMealValidator.Validate(new ParsedMeal { MealType = input, Items = [Item()] }, Rules).MealType);
}

public class PortionCalculatorTests
{
    private static readonly PortionOption Medium = new(Guid.NewGuid(), "1 medium (7\" to 7-7/8\" long)", 118);
    private static readonly PortionOption Cup = new(Guid.NewGuid(), "1 cup, sliced", 150);

    [Theory]
    [InlineData(BaseUnit.Gram, 120, QuantityUnit.Gram, 120.0)]
    [InlineData(BaseUnit.Millilitre, 250, QuantityUnit.Millilitre, 250.0)]
    public void SameUnit_PassesThrough(BaseUnit b, double q, QuantityUnit u, double expected) =>
        Assert.Equal(expected, PortionCalculator.ToBaseAmount(b, q, u, null).BaseAmount);

    [Theory]
    [InlineData(BaseUnit.Gram, QuantityUnit.Millilitre)]
    [InlineData(BaseUnit.Millilitre, QuantityUnit.Gram)]
    public void GramsAndMillilitres_AreNeverMixed(BaseUnit b, QuantityUnit u) =>
        Assert.Equal("unit_mismatch", PortionCalculator.ToBaseAmount(b, 100, u, null).Error);

    [Fact]
    public void Portion_UsesDatabaseWeight() =>
        Assert.Equal(236, PortionCalculator.ToBaseAmount(BaseUnit.Gram, 2, QuantityUnit.Portion, Medium).BaseAmount);

    [Fact]
    public void PortionWithoutDatabasePortion_IsRejected() =>
        Assert.Equal("portion_required", PortionCalculator.ToBaseAmount(BaseUnit.Gram, 1, QuantityUnit.Portion, null).Error);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositive_IsRejected(double q) =>
        Assert.Equal("invalid_quantity", PortionCalculator.ToBaseAmount(BaseUnit.Gram, q, QuantityUnit.Gram, null).Error);

    [Fact]
    public void Scale_IsPer100() => Assert.Equal(106.8, PortionCalculator.Scale(89, 120));

    [Theory]
    [InlineData("medium", "1 medium (7\" to 7-7/8\" long)")]
    [InlineData("cups", "1 cup, sliced")]
    [InlineData("slice", "1 cup, sliced")]
    [InlineData("handful", null)]
    public void MatchPortion_ByDescription(string description, string? expected) =>
        Assert.Equal(expected, PortionCalculator.MatchPortion([Medium, Cup], description)?.Description);

    [Fact]
    public void MatchPortion_SinglePortionWithoutDescription() =>
        Assert.Equal(Cup, PortionCalculator.MatchPortion([Cup], null));
}

public class FoodMatcherTests
{
    [Theory]
    [InlineData("rice, white, cooked", "Rice, white, long-grain, regular, cooked", 1.0)]
    [InlineData("chicken breast, grilled", "Chicken, broilers or fryers, breast, meat only, cooked, grilled", 1.0)]
    [InlineData("bananas", "Bananas, raw", 1.0)]
    [InlineData("rice, white, cooked", "Bananas, raw", 0.0)]
    public void Score(string query, string name, double expected) =>
        Assert.Equal(expected, FoodMatcher.Score(query, name), 2);

    [Fact] // live finding: "cooked rice" used to pick glutinous (sticky) rice
    public void Rank_PrefersGenericEntries_OverSpecificVariants()
    {
        var candidates = new (string Name, string Type)[]
        {
            ("Rice, white, glutinous, unenriched, cooked", "SR Legacy"),
            ("Rice, white, long-grain, regular, enriched, cooked", "SR Legacy"),
            ("Rice, white, cooked, glutinous", "Survey (FNDDS)"),
            ("Rice, white, cooked, made with butter", "Survey (FNDDS)"),
            ("Rice, white, cooked, NS as to fat", "Survey (FNDDS)"),
            ("Rice, white and wild, cooked, no added fat", "Survey (FNDDS)"),
        };
        var best = candidates.OrderByDescending(c => FoodMatcher.Rank("rice, white, cooked", c.Name, null, c.Type, false)).First();
        Assert.Equal("Rice, white, cooked, NS as to fat", best.Name);
    }

    [Theory] // live findings with Ciqual: short wrong names used to win
    [InlineData("butter", "Butter, 82% fat, unsalted", "Cocoa butter")]
    [InlineData("banana", "Banana, pulp, raw", "Banana nectar")]
    [InlineData("bread, wholemeal", "Bread, wholemeal or integral flour", "Sandwich, club, wholemeal bread, ham, prepacked")]
    [InlineData("chicken breast, without skin, grilled", "Chicken, breast, without skin, grilled", "Chicken, heart, grilled")]
    public void Rank_PrefersFoodsNamedAfterTheItem(string query, string right, string wrong) =>
        Assert.True(FoodMatcher.Rank(query, right, null, "Ciqual", false) > FoodMatcher.Rank(query, wrong, null, "Ciqual", false),
            $"{right}: {FoodMatcher.Rank(query, right, null, "Ciqual", false)} vs {wrong}: {FoodMatcher.Rank(query, wrong, null, "Ciqual", false)}");

    // Live photo findings (real meal photos, Claude + Ciqual/TACO): each "wrong" food used to win.
    public static TheoryData<string, string, string, string> PhotoCases => new()
    {
        { "tomate, cru", "Tomate, com semente, cru", "Tomate, purê", "TACO" },
        { "carrot, grated", "Carrot, raw", "Grated carrot salad, with sauce, prepacked", "Ciqual" },
        { "linguiça, defumada, cozida", "Linguiça, porco, grelhada", "Lingüiça, frango, crua", "TACO" },
        { "carne de porco, cozida", "Porco, lombo, assado", "Carne, bovina, seca, cozida", "TACO" },
        { "frango, peito, grelhado", "Frango, peito, sem pele, grelhado", "Frango, filé, à milanesa", "TACO" },
        { "pork, salted, stewed", "Pork, shoulder, cooked", "Salt-cured pork belly with lentils, prepacked", "Ciqual" },
        { "couve, refogada", "Couve, manteiga, refogada", "Couve, manteiga, crua", "TACO" },
    };

    [Theory]
    [MemberData(nameof(PhotoCases))]
    public void Rank_LivePhotoCases(string query, string right, string wrong, string type) =>
        Assert.True(FoodMatcher.Rank(query, right, null, type, false) > FoodMatcher.Rank(query, wrong, null, type, false),
            $"{right}: {FoodMatcher.Rank(query, right, null, type, false):0.###} vs {wrong}: {FoodMatcher.Rank(query, wrong, null, type, false):0.###}");

    [Fact] // the wrong animal must not even count as a match
    public void GenericNouns_DoNotMatch() =>
        Assert.True(FoodMatcher.Score("carne de porco cozida", "Carne, bovina, seca, cozida") < 0.6);

    [Theory]
    [InlineData("carne seca cozida", "Carne, bovina, seca, cozida")]   // still found when the modifier is the identity
    [InlineData("feijão preto cozido", "Feijao, preto, cozida")]        // accents and gender endings
    [InlineData("tomato", "Tomate, cru")]                                 // tomato/tomate
    [InlineData("riz blanc cuit", "Riz blanc, cuit, sans sel ajouté")]
    public void Normalisation_Matches(string query, string food) => Assert.Equal(1.0, FoodMatcher.Score(query, food));

    [Fact]
    public void Rank_BrandedIsLastWithoutBrand()
    {
        var branded = FoodMatcher.Rank("rice, white, cooked", "WHITE RICE COOKED", "ACME", "Branded", false);
        var survey = FoodMatcher.Rank("rice, white, cooked", "Rice, white, cooked, NS as to fat", null, "Survey (FNDDS)", false);
        Assert.True(survey > branded);
    }

    [Fact]
    public void Rank_PrefersBrand_WhenTheUserNamedOne()
    {
        var branded = FoodMatcher.Rank("prairie farms orange juice", "ORANGE JUICE", "PRAIRIE FARMS", "Branded", true);
        var generic = FoodMatcher.Rank("prairie farms orange juice", "Orange juice, raw", null, "SR Legacy", true);
        Assert.True(branded > generic);
    }

    [Fact]
    public void SearchTerms_DropPunctuation_KeepAccents() =>
        Assert.Equal(["feijão", "preto"], FoodMatcher.SearchTerms("feijão, preto."));

    [Fact]
    public void Brand_CountsTowardsMatch() =>
        Assert.Equal(1.0, FoodMatcher.Score("prairie farms orange juice", "ORANGE JUICE", "PRAIRIE FARMS"), 2);
}

public class FoodSearchTextTests
{
    [Theory]
    [InlineData("feijao", "%feija%")]
    [InlineData("Feijão", "%feija%")]
    [InlineData("carne moída", "%moid%")]   // "carne" says nothing about the food
    [InlineData("pão francês", "%pao%")]
    public void Patterns_AreAccentFree_AndStemmed(string query, string firstPattern) =>
        Assert.Equal(firstPattern, FoodMatcher.SearchPatterns(query)[0]);

    [Theory]
    [InlineData("frnago grelhado", "frango grelhado")]
    [InlineData("bananna", "banana")]
    [InlineData("banana", "banana")]   // spelt right: unchanged
    [InlineData("bana", "bana")]       // still typing: unchanged
    [InlineData("xyzzy", "xyzzy")]     // nothing close: unchanged
    [InlineData("danone", "danone")]   // a brand isn't "corrected" by dropping its first letter ("anone")
    public void Typos_AreCorrectedFromCandidateNames(string query, string expected) =>
        Assert.Equal(expected, FoodMatcher.CorrectTypos(query, ["Frango, peito, grelhado", "Banana, prata, crua", "Banha de porco", "Anone, crue"]));

    [Theory]
    [InlineData("frango", "frnago", 1)]   // adjacent swap
    [InlineData("banana", "bananna", 1)]
    [InlineData("arroz", "feijao", 3)]    // stops counting past the limit
    public void EditDistance_CountsSwapsAsOneEdit(string a, string b, int expected) =>
        Assert.Equal(expected, FoodMatcher.EditDistance(a, b, 2));

    [Theory]
    [InlineData("arroz", "arroz tipo 1")]
    [InlineData("arroz branco", "arroz branco tipo 1")]
    [InlineData("arroz integral", "arroz integral")]
    public void EverydayNames_GetTheTableWording(string query, string expected) =>
        Assert.Equal(expected, FoodMatcher.ExpandAliases(query));

    [Fact]
    public void BaseName_IgnoresPreparation() =>
        Assert.Equal(FoodMatcher.BaseName("Arroz, tipo 1, cru"), FoodMatcher.BaseName("Arroz, tipo 1, cozido"));

    [Theory]
    [InlineData("arroz branco", "Arroz, tipo 1, cozido", true)]
    [InlineData("peito de frango", "Frango, peito, sem pele, grelhado", true)]
    [InlineData("coca cola", "Beverages, THE COCA-COLA COMPANY, NOS", false)]
    [InlineData("leite ninho", "Leite, de vaca, integral", true)]
    public void NamedAfter_LooksAtTheFirstSegment(string query, string food, bool expected) =>
        Assert.Equal(expected, FoodMatcher.NamedAfter(query, food));
}

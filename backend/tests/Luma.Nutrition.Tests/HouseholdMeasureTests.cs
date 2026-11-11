using Luma.Nutrition.FoodLogging;

namespace Luma.Nutrition.Tests;

public class HouseholdMeasureTests
{
    private static IReadOnlyList<HouseholdMeasure> For(string name, string? alternate = null, BaseUnit unit = BaseUnit.Gram) =>
        HouseholdMeasures.For(name, alternate, unit);

    private static (Measure, double) Default(string name, string? alternate = null) =>
        For(name, alternate).Where(m => m.IsDefault).Select(m => (m.Measure, m.Amount)).Single();

    [Theory] // TACO names
    [InlineData("Arroz, tipo 1, cozido", Measure.Skimmer, 85)]
    [InlineData("Arroz, integral, cozido", Measure.Skimmer, 85)]
    [InlineData("Feijão, carioca, cozido", Measure.Ladle, 100)]
    [InlineData("Feijão, preto, cozido", Measure.Ladle, 100)]
    [InlineData("Pão, trigo, francês", Measure.Unit, 50)]
    [InlineData("Pão, trigo, forma, integral", Measure.Slice, 25)]
    [InlineData("Pão, de queijo, assado", Measure.Unit, 30)]         // not a slice of bread
    [InlineData("Tapioca, com manteiga", Measure.Unit, 70)]          // not a teaspoon of butter
    [InlineData("Mel, de abelha", Measure.Teaspoon, 7)]
    [InlineData("Melancia, crua", Measure.Slice, 200)]               // "mel" inside a word doesn't count
    [InlineData("Ovo, de galinha, inteiro, cozido/10minutos", Measure.Unit, 50)]
    [InlineData("Aveia, flocos, crua", Measure.Tablespoon, 15)]
    [InlineData("Azeite, de oliva, extra virgem", Measure.Tablespoon, 13)]
    [InlineData("Iogurte, natural", Measure.Pot, 170)]
    [InlineData("Frango, sobrecoxa, sem pele, assada", Measure.Unit, 90)] // not a drumstick
    [InlineData("Carne, bovina, acém, moído, cozido", Measure.ServingSpoon, 50)]
    [InlineData("Castanha-do-Brasil, crua", Measure.Handful, 20)]
    [InlineData("Banana, prata, crua", Measure.Unit, 65)]
    public void CommonBrazilianFoods_HaveAHouseholdMeasure(string name, Measure measure, double grams) =>
        Assert.Equal((measure, grams), Default(name));

    [Theory] // English names (Ciqual, USDA, the user's own foods)
    [InlineData("Rice, white, cooked", Measure.Skimmer)]
    [InlineData("Beans, black, boiled", Measure.Ladle)]
    [InlineData("Olive oil, extra virgin", Measure.Tablespoon)]
    [InlineData("Egg, whole, boiled", Measure.Unit)]
    public void EnglishNames_AreRecognisedToo(string name, Measure measure) => Assert.Equal(measure, Default(name).Item1);

    [Fact]
    public void TheAlternateName_IsUsedWhenTheMainNameIsNotRecognised() =>
        Assert.Equal(Measure.Ladle, Default("Haricot rouge, cuit", "Beans, red, cooked").Item1);

    [Theory]
    [InlineData("Arroz, tipo 1, cru")]      // raw rice is not served by the spoon
    [InlineData("Feijão, broto, cru")]      // bean sprouts are not cooked beans
    [InlineData("Doce, de abóbora, cremoso")] // a sweet, not the vegetable
    [InlineData("Jamelão, cru")]            // unknown: no guess
    [InlineData("Ovo, de codorna, inteiro, cru")]
    public void FoodsWithoutAReliableMeasure_GetNone(string name) => Assert.Empty(For(name));

    [Fact]
    public void UnknownLiquids_GetStandardVolumes()
    {
        var m = For("Some drink", unit: BaseUnit.Millilitre);
        Assert.Equal((Measure.Glass, 200.0), m.Where(x => x.IsDefault).Select(x => (x.Measure, x.Amount)).Single());
        Assert.Contains(m, x => x.Measure == Measure.Tablespoon && x.Amount == 15);
    }

    [Fact]
    public void ExactlyOneDefault_ForEveryRecognisedFood()
    {
        foreach (var name in new[] { "Arroz, tipo 1, cozido", "Morango, cru", "Tomate, com semente, cru", "Leite, de vaca, integral" })
            Assert.Single(For(name), m => m.IsDefault);
    }

    [Theory]
    [InlineData(Measure.Tablespoon, "en", "tablespoon")]
    [InlineData(Measure.Tablespoon, "pt-BR", "colher de sopa")]
    [InlineData(Measure.Ladle, "pt-BR", "concha")]
    [InlineData(Measure.Skimmer, "pt-BR", "escumadeira")]
    public void Names_InTheUsersLanguage(Measure m, string language, string expected) => Assert.Equal(expected, HouseholdMeasures.Name(m, language));

    [Fact]
    public void Ids_AreStablePerFoodAndMeasure()
    {
        var food = Guid.NewGuid();
        Assert.Equal(HouseholdMeasures.Id(food, Measure.Ladle), HouseholdMeasures.Id(food, Measure.Ladle));
        Assert.NotEqual(HouseholdMeasures.Id(food, Measure.Ladle), HouseholdMeasures.Id(food, Measure.Tablespoon));
        Assert.NotEqual(HouseholdMeasures.Id(food, Measure.Ladle), HouseholdMeasures.Id(Guid.NewGuid(), Measure.Ladle));
    }

    private static readonly PortionOption Soup = new(Guid.NewGuid(), "colher de sopa", 25), Tea = new(Guid.NewGuid(), "colher de chá", 5),
        Ladle = new(Guid.NewGuid(), "concha", 100);

    [Theory]
    [InlineData("2 colheres de sopa", "colher de sopa")]
    [InlineData("1 concha", "concha")]
    [InlineData("1 prato", null)] // "de"/"1" must not match "colher de sopa"
    [InlineData("1 prato de arroz", null)]
    public void SpokenMeasures_MatchTheRightPortion(string description, string? expected) =>
        Assert.Equal(expected, PortionCalculator.MatchPortion([Soup, Tea, Ladle], description)?.Description);
}

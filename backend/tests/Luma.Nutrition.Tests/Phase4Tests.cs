using Luma.Nutrition.FoodLogging;
using Luma.Nutrition.Learning;
using Xunit;

namespace Luma.Nutrition.Tests;

public class PortionGuideTests
{
    private static readonly AcademyCatalog Catalog = AcademyCatalog.LoadEmbedded();

    [Fact]
    public void HandGuide_HasPalmFistCuppedHandAndThumb_InBothLanguages()
    {
        Assert.Equal(["palm", "fist", "cupped-hand", "thumb"], PortionGuide.Hands.Select(h => h.Id));
        Assert.All(PortionGuide.Hands, h =>
        {
            foreach (var t in new[] { h.Name, h.FoodGroup, h.Roughly, h.Examples })
            {
                Assert.False(string.IsNullOrWhiteSpace(t.En));
                Assert.False(string.IsNullOrWhiteSpace(t.Pt));
            }
        });
        Assert.Contains("≈", PortionGuide.Note.En);
        Assert.False(PortionGuide.Reviewed);
    }

    [Fact]
    public void EveryExample_UsesTheSameWeightsAsFoodLogging()
    {
        var items = PortionGuide.FoodGroups.SelectMany(g => g.Items).ToList();
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
        Assert.All(items, i =>
        {
            Assert.NotEmpty(i.Measures);
            Assert.Single(i.Measures, m => m.IsDefault);
            Assert.True(i.Measures[0].IsDefault);
        });
        Measure Default(string id) => items.Single(i => i.Id == id).Measures[0].Measure;
        double Grams(string id) => items.Single(i => i.Id == id).Measures[0].Amount;
        Assert.Equal((Measure.Ladle, 100), (Default("beans"), Grams("beans")));
        Assert.Equal((Measure.Skimmer, 85), (Default("rice"), Grams("rice")));
        Assert.Equal((Measure.Unit, 50), (Default("egg"), Grams("egg")));
        Assert.Equal((Measure.Fillet, 100), (Default("chicken"), Grams("chicken")));
        Assert.Equal((Measure.ServingSpoon, 50), (Default("mince"), Grams("mince")));
        Assert.Equal((Measure.Glass, 200), (Default("milk"), Grams("milk")));
        Assert.Equal((Measure.Tablespoon, 13), (Default("olive-oil"), Grams("olive-oil")));
        Assert.Equal((Measure.Handful, 20), (Default("nuts"), Grams("nuts")));
    }

    [Fact]
    public void Guide_LinksToARealLesson()
    {
        Assert.NotNull(Catalog.Find(PortionGuide.LessonId));
    }
}

public class FoodComparisonTests
{
    private static CompareInput Rice => new("Rice, cooked", BaseUnit.Gram, false, 128, 2.5, 28.1, 0.2, 1.6);
    private static CompareInput Beans => new("Beans, cooked", BaseUnit.Gram, false, 76, 4.8, 13.6, 0.5, 8.5);

    [Fact]
    public void ScalesBothFoods_ToTheSameAmount()
    {
        var r = FoodComparison.Compare(Rice, Beans, 150, "en");
        Assert.Equal(150, r.Amount);
        Assert.Equal(new CompareValues(192, 3.8, 42.2, 0.3, 2.4), r.A);
        Assert.Equal(new CompareValues(114, 7.2, 20.4, 0.8, 12.8), r.B);
        Assert.True(r.SameUnit);
    }

    [Fact]
    public void Sentences_SayWhichHasMore_NeverWhichIsBetter()
    {
        var r = FoodComparison.Compare(Rice, Beans, 100, "en");
        var text = r.Sentences.Select(s => s.Text).ToList();
        Assert.Contains("Rice, cooked has about 52 kcal more than Beans, cooked in 100 g.", text);
        Assert.Contains("Beans, cooked has 2.3 g more protein.", text);
        Assert.Contains("Beans, cooked has 6.9 g more fibre.", text);
        Assert.Contains("Rice, cooked has 15 g more carbohydrate.", text);
        Assert.Contains("Similar fat.", text);
        Assert.Equal("compare_context", r.Sentences[^1].Code);
        foreach (var word in new[] { "better", "worse", "healthier", "unhealthy", "bad choice", "good choice" })
            Assert.DoesNotContain(text, t => t.Contains(word, StringComparison.OrdinalIgnoreCase) && !t.StartsWith("No food is good or bad"));
    }

    [Fact]
    public void SmallEnergyDifferences_AreCalledSimilar()
    {
        var a = Rice with { EnergyKcal = 128 };
        var b = Beans with { EnergyKcal = 120 }; // 8 kcal apart
        Assert.Contains(FoodComparison.Compare(a, b, 100, "en").Sentences, s => s.Code == "compare_energy_similar");
        b = Beans with { EnergyKcal = 400 };
        a = Rice with { EnergyKcal = 370 }; // 30 kcal, but under 10 %
        Assert.Contains(FoodComparison.Compare(a, b, 100, "en").Sentences, s => s.Code == "compare_energy_similar");
    }

    [Fact]
    public void MissingValues_StayNull_AndAreExplained()
    {
        var r = FoodComparison.Compare(Rice with { Fibre = null }, Beans, 100, "en");
        Assert.Null(r.A.Fibre);
        Assert.DoesNotContain(r.Sentences, s => s.Code.StartsWith("compare_fibre"));
        Assert.Contains(r.Sentences, s => s.Code == "compare_missing" && s.Text == "Rice, cooked has no fibre value in its source, so that isn't compared.");

        var two = FoodComparison.Compare(Rice, Beans with { Carbohydrate = null, Fat = null }, 100, "en");
        Assert.Contains(two.Sentences, s => s.Text == "Beans, cooked has no carbohydrate or fat value in its source, so that isn't compared.");
        var pt = FoodComparison.Compare(Rice, Beans with { Carbohydrate = null, Fat = null }, 100, "pt-BR");
        Assert.Contains(pt.Sentences, s => s.Text == "Beans, cooked não tem valor de carboidrato ou gordura na fonte, então isso não é comparado.");
    }

    [Fact]
    public void UserFoods_AndDifferentUnits_AreFlagged()
    {
        var juice = new CompareInput("Orange juice", BaseUnit.Millilitre, true, 45, 0.7, 10.4, 0.2, 0.2);
        var r = FoodComparison.Compare(juice, Rice, 200, "en");
        Assert.False(r.SameUnit);
        Assert.Contains(r.Sentences, s => s.Code == "compare_units" && s.Text.Contains("measured in ml") && s.Text.Contains("200"));
        Assert.Contains(r.Sentences, s => s.Code == "compare_user_food" && s.Text.StartsWith("Orange juice"));
    }

    [Fact]
    public void Portuguese_UsesPortugueseWordsAndDecimalCommas()
    {
        var text = FoodComparison.Compare(Rice, Beans, 100, "pt-BR").Sentences.Select(s => s.Text).ToList();
        Assert.Contains("Beans, cooked tem 2,3 g a mais de proteína.", text);
        Assert.Contains("Rice, cooked tem cerca de 52 kcal a mais que Beans, cooked em 100 g.", text);
        Assert.Equal("Nenhum alimento é bom ou ruim sozinho. O que importa é como ele entra no seu dia.", text[^1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(2001)]
    public void AmountOutsideTheRange_Throws(double amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FoodComparison.Compare(Rice, Beans, amount, "en"));
}

public class CoachLessonLinkTests
{
    private static readonly AcademyCatalog Catalog = AcademyCatalog.LoadEmbedded();

    [Fact]
    public void TheMarkerLine_IsRemoved_AndOnlyRealLessonsAreKept()
    {
        var (text, ids) = CoachLessonLinks.Extract("Add beans to lunch.\n\nLESSONS: nutrients-protein, made-up-lesson, nutrients-fibre", Catalog);
        Assert.Equal("Add beans to lunch.", text);
        Assert.Equal(["nutrients-protein", "nutrients-fibre"], ids);
    }

    [Theory]
    [InlineData("Hi\nLessons: meals-plate", "meals-plate")]
    [InlineData("Hi\n**LESSONS:** `meals-plate`.", "meals-plate")]
    [InlineData("Hi\nLESSON: MEALS-PLATE", "meals-plate")]
    public void SmallFormattingVariations_StillWork(string reply, string expected)
    {
        var (text, ids) = CoachLessonLinks.Extract(reply, Catalog);
        Assert.Equal("Hi", text);
        Assert.Equal([expected], ids);
    }

    [Fact]
    public void AtMostTwoLessons_NoDuplicates_AndNoMarkerMeansNoLessons()
    {
        var (_, ids) = CoachLessonLinks.Extract("x\nLESSONS: meals-plate, meals-plate, nutrients-fat, nutrients-fibre", Catalog);
        Assert.Equal(["meals-plate", "nutrients-fat"], ids);

        var (text, none) = CoachLessonLinks.Extract("Protein keeps you full.\nTry eggs.", Catalog);
        Assert.Equal("Protein keeps you full.\nTry eggs.", text);
        Assert.Empty(none);
    }

    [Fact]
    public void PromptList_HasEveryLesson_InTheReadersLanguage()
    {
        var en = CoachLessonLinks.PromptList(Catalog, "en").Split('\n');
        var pt = CoachLessonLinks.PromptList(Catalog, "pt-BR").Split('\n');
        Assert.Equal(30, en.Length);
        Assert.Contains("nutrients-protein: Protein", en);
        Assert.Contains(pt, l => l.StartsWith("nutrients-protein: Proteína"));
    }
}

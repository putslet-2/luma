using System.Net.Http.Json;
using System.Text.Json;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Foods;
using Microsoft.Extensions.DependencyInjection;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

/// <summary>Parsers against the real official files committed in backend/data/food-datasets.</summary>
public class DatasetParserTests
{
    private static string DataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "food-datasets"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("data/food-datasets"), "data", "food-datasets");
    }

    private static readonly Lazy<List<DatasetFood>> Ciqual = new(() =>
        CiqualParser.Parse(Path.Combine(DataDir(), "ciqual_2025_11_03.xlsx"), Path.Combine(DataDir(), "ciqual_alim_2025_11_03.xml")).ToList());

    private static readonly Lazy<List<DatasetFood>> Taco = new(() => TacoParser.Parse(Path.Combine(DataDir(), "taco_4a_edicao.xlsx")).ToList());

    [Fact]
    public void Ciqual_HasThousandsOfFoods_WithEnglishAndFrenchNames()
    {
        Assert.True(Ciqual.Value.Count > 3000, $"{Ciqual.Value.Count}");
        Assert.All(Ciqual.Value, f => Assert.True(f.NutrientsPer100.ContainsKey(NutrientKind.EnergyKcal)));
        Assert.Equal(Ciqual.Value.Count, Ciqual.Value.Select(f => f.SourceFoodId).Distinct().Count());
        Assert.Contains(Ciqual.Value, f => f.Name == "Gin" && f.AlternateName == "Gin");
        Assert.Contains(Ciqual.Value, f => f.AlternateName == "Pastis" && f.Name.StartsWith("Pastis"));
    }

    [Fact]
    public void Ciqual_CarbohydrateIncludesFibre()
    {
        // Ciqual's own first data row ("Dessert (aliment moyen)", code 24999): glucides 32.9 + fibres 1.7.
        var dessert = Ciqual.Value.Single(f => f.SourceFoodId == "24999");
        Assert.Equal(255, dessert.NutrientsPer100[NutrientKind.EnergyKcal]);
        Assert.Equal(34.6, dessert.NutrientsPer100[NutrientKind.Carbohydrate], 3);
        Assert.Equal(1.7, dessert.NutrientsPer100[NutrientKind.Fibre], 3);
    }

    [Fact]
    public void Taco_HasPortugueseNames_AndPublishedValues()
    {
        Assert.True(Taco.Value.Count > 550, $"{Taco.Value.Count}");
        var rice = Taco.Value.Single(f => f.Name == "Arroz, tipo 1, cozido");
        Assert.Equal(128.26, rice.NutrientsPer100[NutrientKind.EnergyKcal], 2);
        Assert.Equal(2.521, rice.NutrientsPer100[NutrientKind.Protein], 3);
        Assert.Equal(28.06, rice.NutrientsPer100[NutrientKind.Carbohydrate], 2);
        Assert.Equal(1.561, rice.NutrientsPer100[NutrientKind.Fibre], 3);
    }

    [Theory]
    [InlineData("0,75", 0.75, false)]
    [InlineData("12.5", 12.5, false)]
    [InlineData("traces", 0.0, true)]
    [InlineData("Tr", 0.0, true)]
    [InlineData("< 0,2", 0.0, true)]
    [InlineData("-", null, false)]
    [InlineData("NA", null, false)]
    [InlineData("*", null, false)]
    [InlineData("", null, false)]
    public void CellValues(string raw, double? value, bool trace)
    {
        var v = DatasetParsing.Parse(raw);
        Assert.Equal(value, v.Value);
        Assert.Equal(trace, v.Trace);
    }
}

public class OpenFoodFactsMappingTests
{
    private static ExternalFood? Map(string json) => OpenFoodFactsClient.Map(JsonDocument.Parse(json).RootElement);

    [Fact]
    public void EuropeanProduct_AddsFibreToCarbohydrate_AndIsUnverifiedSource()
    {
        var f = Map("""
            {"code":"3017620422003","product_name":"Nutella","brands":"Ferrero","quantity":"400 g","serving_quantity":15,"serving_size":"15 g",
             "countries_tags":["en:france","en:germany"],
             "nutriments":{"energy-kcal_100g":539,"proteins_100g":6.3,"carbohydrates_100g":57.5,"fat_100g":30.9,"fiber_100g":3.4}}
            """)!;
        Assert.Equal(FoodSources.OpenFoodFactsCode, f.SourceCode);
        Assert.Equal(60.9, f.NutrientsPer100[NutrientKind.Carbohydrate], 3);
        Assert.Equal("3017620422003", f.Barcode);
        Assert.Equal(15, Assert.Single(f.Portions).AmountInBaseUnit);
    }

    [Fact]
    public void BrazilianDrink_IsPerMillilitre_CarbohydrateAsLabelled()
    {
        var f = Map("""
            {"code":"7894900011517","product_name":"Refrigerante","product_name_pt":"Refrigerante de cola","brands":["Marca"],"quantity":"350 ml",
             "countries_tags":["en:brazil"],"nutriments":{"energy-kcal_100g":42,"carbohydrates_100g":10.6,"fiber_100g":0}}
            """)!;
        Assert.Equal(Luma.Nutrition.FoodLogging.BaseUnit.Millilitre, f.BaseUnit);
        Assert.Equal(10.6, f.NutrientsPer100[NutrientKind.Carbohydrate]);
        Assert.Equal("Refrigerante de cola", f.AlternateName);
        Assert.Equal("Marca", f.Brand);
    }

    [Theory]
    [InlineData("""{"code":"1","product_name":"X","countries_tags":["en:united-states"],"nutriments":{"energy-kcal_100g":100}}""")] // not Europe/Brazil
    [InlineData("""{"code":"1","product_name":"X","countries_tags":["en:france"],"nutriments":{"proteins_100g":5}}""")]           // no energy
    [InlineData("""{"code":"1","countries_tags":["en:france"],"nutriments":{"energy-kcal_100g":100}}""")]                         // no name
    public void UnusableProducts_AreSkipped(string json) => Assert.Null(Map(json));

    [Fact]
    public void SearchQuery_DropsQuerySyntax_AndFiltersCountries()
    {
        var q = OpenFoodFactsClient.SearchQuery("coca-cola: zero (lata) OR")!;
        Assert.StartsWith("coca~1 cola~1 zero~1 lata~1 AND (", q);
        Assert.Contains("countries:\"en:brazil\"", q);
        Assert.Contains("countries:\"en:portugal\"", q);
        Assert.Null(OpenFoodFactsClient.SearchQuery("\"*?"));
        Assert.StartsWith("toddy AND (", OpenFoodFactsClient.SearchQuery("toddy", fuzzy: false));
    }

    [Fact]
    public void SearchApiCountries_AreRead()
    {
        // search.openfoodfacts.org names the field "countries" (not "countries_tags") and returns brands as a list.
        var f = Map("""{"code":"5449000000996","product_name":"Coca-Cola Original","brands":["Coca-Cola"],"countries":["en:belgium","en:france"],"nutriments":{"energy-kcal_100g":42}}""");
        Assert.NotNull(f);
        Assert.Equal("Coca-Cola", f!.Brand);
    }
}

[Collection(ApiCollection.Name)]
public class FoodSourceOrderTests(LumaApiFactory api)
{
    private async Task ImportSubsetAsync()
    {
        using var scope = api.Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<FoodDatasetImporter>();
        await importer.ImportAsync(FoodSources.TacoId, "test-subset", () =>
        [
            new DatasetFood("3", "Arroz, tipo 1, cozido", null, "TACO",
                new Dictionary<NutrientKind, double> { [NutrientKind.EnergyKcal] = 128.26, [NutrientKind.Protein] = 2.52, [NutrientKind.Carbohydrate] = 28.06, [NutrientKind.Fat] = 0.23, [NutrientKind.Fibre] = 1.56 }),
        ], default);
        await importer.ImportAsync(FoodSources.CiqualId, "test-subset", () =>
        [
            new DatasetFood("13021", "Mango, pulp, raw", "Mangue, pulpe, crue", "Ciqual",
                new Dictionary<NutrientKind, double> { [NutrientKind.EnergyKcal] = 69.3, [NutrientKind.Protein] = 0.62, [NutrientKind.Carbohydrate] = 15.4, [NutrientKind.Fat] = 0.31, [NutrientKind.Fibre] = 1.9 }),
        ], default);
    }

    [Fact]
    public async Task ImportedTablesWin_AndUsdaIsOnlyFallback()
    {
        await ImportSubsetAsync();
        var c = await api.NewUserAsync(aiConsent: true);
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();

        // Ciqual has a good mango match, so the USDA fallback isn't needed for it.
        var before = api.Foods.SearchCalls;
        var results = await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=mango", Json);
        Assert.Equal("Mango, pulp, raw", results[0].GetProperty("name").GetString());
        Assert.Equal("Ciqual (ANSES, France)", results[0].GetProperty("source").GetString());
        Assert.True(results[0].GetProperty("isVerifiedSource").GetBoolean());
        Assert.Equal(before, api.Foods.SearchCalls);

        // French name works too.
        var fr = await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=mangue", Json);
        Assert.Equal("Mango, pulp, raw", fr[0].GetProperty("name").GetString());

        // Nothing local for kohlrabi (no other test uses it) → USDA fallback is queried.
        var kohlrabi = await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=kohlrabi", Json);
        Assert.True(api.Foods.SearchCalls > before);
        Assert.Equal("USDA FoodData Central", kohlrabi[0].GetProperty("source").GetString());
    }

    [Fact]
    public async Task PortugueseDescription_MatchesTaco()
    {
        await ImportSubsetAsync();
        var c = await api.NewUserAsync(aiConsent: true, language: "pt-BR");
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();
        var draft = await (await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "almocei 150 g de arroz" }, Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        var item = Assert.Single(draft.GetProperty("items").EnumerateArray());
        Assert.Equal("TACO (NEPA/UNICAMP, Brasil)", item.GetProperty("food").GetProperty("source").GetString());
        Assert.Equal("Arroz, tipo 1, cozido", item.GetProperty("food").GetProperty("name").GetString());
        Assert.Equal(192.39, item.GetProperty("nutrition").GetProperty("calories").GetDouble()); // 128.26 x 1.5
        Assert.Contains(draft.GetProperty("notices").EnumerateArray(), n => n.GetString()!.Contains("TACO"));
        // USDA had the stronger name match, but it is only a fallback when TACO/Ciqual have a relevant match.
        Assert.Contains(item.GetProperty("candidates").EnumerateArray(), c => c.GetProperty("sourceCode").GetString() == "usda-fdc");
    }

    [Fact] // Ciqual/TACO have no standard portions: "3 slices" uses the AI's weight estimate, flagged as an estimate
    public async Task HouseholdMeasure_WithoutDatabasePortion_UsesFlaggedWeightEstimate()
    {
        await ImportSubsetAsync();
        var c = await api.NewUserAsync(aiConsent: true);
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();
        var draft = await (await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "3 mango slices" }, Json)).Content.ReadFromJsonAsync<JsonElement>(Json);
        var item = Assert.Single(draft.GetProperty("items").EnumerateArray());
        Assert.Equal("Ready", item.GetProperty("status").GetString());
        Assert.True(item.GetProperty("isEstimate").GetBoolean());
        Assert.Equal("Low", item.GetProperty("confidence").GetString());
        Assert.Equal(120, item.GetProperty("quantity").GetDouble());
        Assert.Equal("Gram", item.GetProperty("unit").GetString());
        Assert.Equal("3 × slice", item.GetProperty("portionDescription").GetString());
        Assert.Equal(83.16, item.GetProperty("nutrition").GetProperty("calories").GetDouble()); // Ciqual 69.3 kcal/100 g x 120 g
    }
}

[Collection(ApiCollection.Name)]
public class FoodSearchTests(LumaApiFactory api)
{
    /// <summary>Adds TACO-style foods with a name no other test uses, so results are predictable.</summary>
    private async Task AddFoodsAsync(params (string Id, string Name, string? Brand, Guid Source, string DataType)[] foods)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LumaDbContext>();
        var now = api.Clock.GetUtcNow();
        foreach (var f in foods)
        {
            if (db.Foods.Any(x => x.SourceFoodId == f.Id)) continue;
            db.Foods.Add(new Food
            {
                FoodSourceId = f.Source, SourceFoodId = f.Id, SourceDataType = f.DataType, Name = f.Name, Brand = f.Brand,
                RetrievedAt = now, CreatedAt = now, UpdatedAt = now,
                Nutrients = [new FoodNutrient { Nutrient = NutrientKind.EnergyKcal, AmountPer100g = 50 }],
            });
        }

        await db.SaveChangesAsync();
    }

    private static string[] Names(JsonElement results) => results.EnumerateArray().Select(r => r.GetProperty("name").GetString()!).ToArray();

    [Fact]
    public async Task Search_IgnoresAccents_AndListsCookedBeforeRaw()
    {
        await AddFoodsAsync(
            ("search-t1", "Jabuticabá, crua", null, FoodSources.TacoId, "TACO"),
            ("search-t2", "Jabuticabá, cozida", null, FoodSources.TacoId, "TACO"),
            ("search-t3", "Jabuticabá caseira", "Marca Qualquer", FoodSources.OpenFoodFactsId, "Open Food Facts"));
        var c = await api.NewUserAsync();

        var plain = Names(await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=jabuticaba", Json));
        Assert.Equal(["Jabuticabá, cozida", "Jabuticabá, crua", "Jabuticabá caseira"], plain.Take(3));

        // Asking for raw puts raw first; the gender ending doesn't matter ("cru" vs "crua").
        var raw = Names(await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=jabuticaba%20cru", Json));
        Assert.Equal("Jabuticabá, crua", raw[0]);

        // Naming the brand puts the branded product first.
        var brand = Names(await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=jabuticaba%20marca%20qualquer", Json));
        Assert.Equal("Jabuticabá caseira", brand[0]);
    }

    [Fact]
    public async Task Search_FixesTypos()
    {
        await AddFoodsAsync(("search-t4", "Pequizeiro, fruto, cozido", null, FoodSources.TacoId, "TACO"));
        var c = await api.NewUserAsync();

        Assert.Contains("Pequizeiro, fruto, cozido", Names(await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=pequizerio", Json)));
        Assert.Contains("Pequizeiro, fruto, cozido", Names(await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=pequizeirro", Json)));
        // A word still being typed isn't "corrected" into something else.
        Assert.Contains("Pequizeiro, fruto, cozido", Names(await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=pequiz", Json)));
    }
}

[Collection(ApiCollection.Name)]
public class OpenFoodFactsImportTests(LumaApiFactory api)
{
    [Fact]
    public async Task BrazilianProducts_AreImportedOnce_AndSearchable()
    {
        var path = Path.Combine(Path.GetTempPath(), $"off-test-{Guid.NewGuid():N}.jsonl.gz");
        await using (var file = File.Create(path))
        await using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
        await using (var w = new StreamWriter(gzip))
        {
            await w.WriteLineAsync("""{"code":"7890000000017","product_name":"Achocolatado em pó Zumbalu","brands":"Zumbalu","countries_tags":"en:brazil","quantity":"400 g","serving_size":"20 g","serving_quantity":"20","energy-kcal_100g":"380","proteins_100g":"4","carbohydrates_100g":"88","fat_100g":"2","fiber_100g":"3"}""");
            await w.WriteLineAsync("""{"code":"7890000000024","product_name":"Zumbalu USA","brands":"Zumbalu","countries_tags":"en:united-states","energy-kcal_100g":"380"}"""); // not sold in Brazil
            await w.WriteLineAsync("""{"code":"7890000000031","product_name":"Zumbalu errado","brands":"Zumbalu","countries_tags":"en:brazil","energy-kcal_100g":"38000"}"""); // label typo
            await w.WriteLineAsync("not json");
        }

        try
        {
            var version = "test-" + Guid.NewGuid().ToString("N");
            using (var scope = api.Services.CreateScope())
            {
                var importer = scope.ServiceProvider.GetRequiredService<OpenFoodFactsDatasetImporter>();
                Assert.Equal(1, await importer.ImportAsync(path, default, version));
            }

            using (var scope = api.Services.CreateScope())
                Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<OpenFoodFactsDatasetImporter>().ImportAsync(path, default, version));

            var c = await api.NewUserAsync();
            var results = await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=zumbalu", Json);
            var product = Assert.Single(results.EnumerateArray());
            Assert.Equal("Achocolatado em pó Zumbalu", product.GetProperty("name").GetString());
            Assert.Equal("Zumbalu", product.GetProperty("brand").GetString());
            Assert.False(product.GetProperty("isVerifiedSource").GetBoolean());
            Assert.Equal(20, product.GetProperty("portions")[0].GetProperty("amountInBaseUnit").GetDouble());
        }
        finally
        {
            File.Delete(path);
        }
    }
}

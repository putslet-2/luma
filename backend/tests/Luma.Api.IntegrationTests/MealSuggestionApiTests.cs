using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luma.Api.Application;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Foods;
using Luma.Nutrition;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class MealSuggestionApiTests(LumaApiFactory api) : IAsyncLifetime
{
    private List<string> _added = [];

    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>Removes the foods this test added, so other tests' food searches see the same small food table as before.</summary>
    public async Task DisposeAsync()
    {
        if (_added.Count == 0) return;
        await using var db = api.CreateDbContext();
        await db.Foods.Where(f => f.FoodSourceId == FoodSources.TacoId && _added.Contains(f.SourceFoodId)).ExecuteDeleteAsync();
    }

    private static string DataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "food-datasets"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("data/food-datasets"), "data", "food-datasets");
    }

    /// <summary>Imports, from the real TACO file, just the foods the suggestions use (so other tests' searches are unaffected).</summary>
    private async Task ImportSuggestionFoodsAsync()
    {
        var ids = MealSuggestionService.Catalog.SelectMany(m => m.Foods).Select(f => f.TacoId).ToHashSet();
        var rows = TacoParser.Parse(Path.Combine(DataDir(), "taco_4a_edicao.xlsx")).Where(f => ids.Contains(f.SourceFoodId)).ToList();
        Assert.Equal(ids.Count, rows.Count); // every suggested food exists in TACO
        await using (var db = api.CreateDbContext())
        {
            var existing = await db.Foods.Where(f => f.FoodSourceId == FoodSources.TacoId && ids.Contains(f.SourceFoodId)).Select(f => f.SourceFoodId).ToListAsync();
            _added = ids.Except(existing).ToList();
        }

        using var scope = api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FoodDatasetImporter>().ImportAsync(FoodSources.TacoId, $"suggestions-{Guid.NewGuid():N}", () => rows, default);
    }

    private static async Task<JsonElement> Body(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>(LumaApiFactory.Json);
    }

    /// <summary>The standard 2350 kcal test profile, with a chosen eating style, preferences and allergies.</summary>
    private async Task<HttpClient> UserAsync(string pattern = "Omnivore", string[]? preferences = null, string[]? allergies = null, string? language = null)
    {
        var c = await api.NewUserAsync(language: language);
        var profile = JsonSerializer.SerializeToNode(Profiles.Metric(api.Clock.Today), LumaApiFactory.Json)!.AsObject();
        profile["dietaryPattern"] = pattern;
        profile["dietaryPreferences"] = new JsonArray((preferences ?? []).Select(p => (JsonNode)p).ToArray());
        profile["allergies"] = new JsonArray((allergies ?? []).Select(a => (JsonNode)a).ToArray());
        await Body(await c.PutAsJsonAsync("/api/profile", profile, LumaApiFactory.Json));
        return c;
    }

    private static async Task<JsonElement> Suggest(HttpClient c, string mealType) =>
        await Body(await c.GetAsync($"/api/meals/suggestions?mealType={mealType}&date=2026-11-11"));

    private static string[] Ids(JsonElement r) => r.GetProperty("suggestions").EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToArray();

    private static JsonElement Find(JsonElement r, string id) => r.GetProperty("suggestions").EnumerateArray().Single(s => s.GetProperty("id").GetString() == id);

    private static string Measured(JsonElement suggestion, string name)
    {
        var i = suggestion.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
        return $"{i.GetProperty("quantity").GetDouble()} × {i.GetProperty("measure").GetString()} = {i.GetProperty("grams").GetDouble()} g";
    }

    private static Dictionary<string, double> Grams(JsonElement suggestion) =>
        suggestion.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("name").GetString()!, i => i.GetProperty("grams").GetDouble());

    [Fact]
    public async Task Lunch_IsBrazilian_AndSizedToTheLunchShareOfTheDay()
    {
        await ImportSuggestionFoodsAsync();
        var c = await UserAsync();
        var lunch = await Suggest(c, "Lunch");

        Assert.Equal(823, lunch.GetProperty("calorieBudget").GetInt32()); // 35 % of 2350 kcal
        Assert.Contains("pf-frango", Ids(lunch));
        Assert.DoesNotContain("pao-queijo-minas", Ids(lunch));             // breakfast only

        // Base plate is ~400 kcal, so portions grow to the 1.5× limit (150 g rice, 120 g beans, 150 g chicken), then are
        // rounded to kitchen measures people can use without a scale.
        var plate = Find(lunch, "pf-frango");
        Assert.Equal("Rice, beans, grilled chicken and salad", plate.GetProperty("name").GetString());
        Assert.Equal("3.5 × serving spoon = 157.5 g", Measured(plate, "White rice"));
        Assert.Equal("1 × ladle = 100 g", Measured(plate, "Pinto beans (carioca)"));
        Assert.Equal("1.5 × fillet = 150 g", Measured(plate, "Grilled chicken breast"));
        Assert.Equal("1 × teaspoon = 4 g", Measured(plate, "Olive oil"));
        Assert.All(plate.GetProperty("items").EnumerateArray(), i =>
        {
            Assert.Equal("TACO (NEPA/UNICAMP, Brasil)", i.GetProperty("source").GetString());
            Assert.Equal(JsonValueKind.String, i.GetProperty("measure").ValueKind); // every food of this plate has a household measure
        });
        var kcal = plate.GetProperty("totals").GetProperty("calories").GetDouble();
        Assert.InRange(kcal, 550, 823);
    }

    [Fact]
    public async Task Snack_ShrinksLargePortions_ToTheSnackShare()
    {
        await ImportSuggestionFoodsAsync();
        var c = await UserAsync();
        var snack = await Suggest(c, "Snack");
        Assert.Equal(235, snack.GetProperty("calorieBudget").GetInt32()); // 10 %
        Assert.All(snack.GetProperty("suggestions").EnumerateArray(),
            s => Assert.InRange(s.GetProperty("totals").GetProperty("calories").GetDouble(), 40, 235 * 1.1));
    }

    [Fact]
    public async Task WithoutATarget_UsualPortionsAreShown()
    {
        await ImportSuggestionFoodsAsync();
        var c = await api.NewUserAsync();
        var lunch = await Suggest(c, "Lunch");
        Assert.Equal(JsonValueKind.Null, lunch.GetProperty("calorieBudget").ValueKind);
        Assert.Equal(100, Grams(Find(lunch, "pf-frango"))["White rice"]);
    }

    [Fact]
    public async Task VegetarianAndLactoseFree_GetNoMeatFishOrDairy()
    {
        await ImportSuggestionFoodsAsync();
        var c = await UserAsync("Vegetarian", ["lactose_free"]);
        var breakfast = Ids(await Suggest(c, "Breakfast"));
        Assert.Contains("cuscuz-ovo", breakfast);
        Assert.Contains("frutas-aveia", breakfast);
        Assert.DoesNotContain("pao-queijo-minas", breakfast);
        Assert.DoesNotContain("iogurte-frutas", breakfast);

        var dinner = Ids(await Suggest(c, "Dinner"));
        Assert.Contains("pf-tofu", dinner);
        Assert.Contains("pf-ovo", dinner);
        Assert.DoesNotContain("pf-frango", dinner);
        Assert.DoesNotContain("pf-peixe", dinner);
        Assert.DoesNotContain("omelete", dinner); // cheese
    }

    [Fact]
    public async Task Vegan_GetsPlantMealsOnly_AndHonestNamesInPortuguese()
    {
        await ImportSuggestionFoodsAsync();
        var c = await UserAsync("Vegan", language: "pt-BR");
        var lunch = await Suggest(c, "Lunch");
        Assert.Equal(["pf-tofu"], Ids(lunch));
        Assert.Equal("Arroz, feijão, tofu e salada", Find(lunch, "pf-tofu").GetProperty("name").GetString());
        Assert.Contains("Feijão carioca", Grams(Find(lunch, "pf-tofu")).Keys);
        Assert.DoesNotContain("iogurte-mel", Ids(await Suggest(c, "Snack"))); // honey and dairy
    }

    [Fact]
    public async Task Allergies_RemoveMeals_AndUnknownAllergiesAskTheUserToCheck()
    {
        await ImportSuggestionFoodsAsync();
        var known = await UserAsync(allergies: ["Ovo"]);
        var breakfast = await Suggest(known, "Breakfast");
        Assert.False(breakfast.GetProperty("checkAllergies").GetBoolean());
        Assert.DoesNotContain("cuscuz-ovo", Ids(breakfast));
        Assert.DoesNotContain("tapioca-ovo", Ids(breakfast));

        var unknown = await UserAsync(allergies: ["frutos do mar"]);
        Assert.True((await Suggest(unknown, "Breakfast")).GetProperty("checkAllergies").GetBoolean());
    }

    [Theory]
    [InlineData(DietaryPattern.Omnivore, new string[0], new[] { "glúten" }, Contains.Gluten, false)]
    [InlineData(DietaryPattern.Omnivore, new[] { "halal" }, new string[0], Contains.Pork, false)]
    [InlineData(DietaryPattern.Pescatarian, new string[0], new[] { "Leite", "kiwi" }, Contains.Meat | Contains.Poultry | Contains.Pork | Contains.Dairy, true)]
    [InlineData(DietaryPattern.Omnivore, new string[0], new[] { "amendoim" }, Contains.Peanut, false)]
    public void Exclusions_FollowDietPreferencesAndAllergies(DietaryPattern pattern, string[] preferences, string[] allergies, Contains expected, bool unknown)
    {
        var (excluded, hasUnknown) = MealSuggestionService.Exclusions(pattern, preferences, allergies);
        Assert.Equal(expected, excluded);
        Assert.Equal(unknown, hasUnknown);
    }

    [Fact]
    public async Task LoggingASuggestion_AddsTheShownPortions_Once()
    {
        await ImportSuggestionFoodsAsync();
        var c = await UserAsync();
        var shown = Find(await Suggest(c, "Lunch"), "pf-frango");
        var date = api.Clock.Today;
        var request = new { date, mealType = "Lunch", idempotencyKey = Guid.NewGuid().ToString() };

        var saved = await Body(await c.PostAsJsonAsync("/api/meals/suggestions/pf-frango/log", request, LumaApiFactory.Json));
        var again = await Body(await c.PostAsJsonAsync("/api/meals/suggestions/pf-frango/log", request, LumaApiFactory.Json)); // a retry
        Assert.True(again.GetProperty("replayed").GetBoolean());

        var items = saved.GetProperty("meal").GetProperty("items").EnumerateArray().ToArray();
        var expected = shown.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(expected.Select(i => i.GetProperty("foodName").GetString()), items.Select(i => i.GetProperty("foodName").GetString()));
        Assert.Equal(expected.Select(i => i.GetProperty("grams").GetDouble()), items.Select(i => i.GetProperty("grams").GetDouble()));
        // Saved in the measure shown, so the Today screen says "1 × ladle (100 g)".
        Assert.Equal(expected.Select(i => i.GetProperty("measure").GetString()), items.Select(i => i.GetProperty("portionDescription").GetString()));
        Assert.All(items, i => Assert.Equal("Portion", i.GetProperty("unit").GetString()));
        Assert.Equal(shown.GetProperty("totals").GetProperty("calories").GetDouble(), saved.GetProperty("meal").GetProperty("totals").GetProperty("calories").GetDouble(), 0.5);

        var day = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={date:yyyy-MM-dd}", LumaApiFactory.Json);
        Assert.Equal(expected.Length, day.GetProperty("meals").EnumerateArray().Single().GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task UnknownOrUnsuitableSuggestions_CannotBeLogged()
    {
        await ImportSuggestionFoodsAsync();
        var vegetarian = await UserAsync("Vegetarian");
        var body = new { date = api.Clock.Today, mealType = "Lunch" };
        Assert.Equal(HttpStatusCode.NotFound, (await vegetarian.PostAsJsonAsync("/api/meals/suggestions/pf-frango/log", body, LumaApiFactory.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await vegetarian.PostAsJsonAsync("/api/meals/suggestions/no-such-meal/log", body, LumaApiFactory.Json)).StatusCode);
        // A breakfast suggestion can't be logged as lunch.
        Assert.Equal(HttpStatusCode.NotFound, (await vegetarian.PostAsJsonAsync("/api/meals/suggestions/cuscuz-ovo/log", body, LumaApiFactory.Json)).StatusCode);
    }

    private async Task<Guid> TacoFoodAsync(string tacoId)
    {
        await using var db = api.CreateDbContext();
        return await db.Foods.Where(f => f.FoodSourceId == FoodSources.TacoId && f.SourceFoodId == tacoId).Select(f => f.Id).SingleAsync();
    }

    [Fact]
    public async Task Foods_OfferSpoonsAndLadles_InTheUsersLanguage()
    {
        await ImportSuggestionFoodsAsync();
        var c = await api.NewUserAsync(language: "pt-BR");
        var beans = await Body(await c.GetAsync($"/api/foods/{await TacoFoodAsync("561")}"));
        var portions = beans.GetProperty("portions").EnumerateArray().ToArray();
        var ladle = portions.Single(p => p.GetProperty("description").GetString() == "concha");
        Assert.Equal(100, ladle.GetProperty("amountInBaseUnit").GetDouble());
        Assert.True(ladle.GetProperty("isEstimate").GetBoolean());
        Assert.True(ladle.GetProperty("isDefault").GetBoolean());
        Assert.Contains(portions, p => p.GetProperty("description").GetString() == "colher de sopa");

        // Search results carry them too, in English for English users.
        var en = await api.NewUserAsync();
        var found = (await Body(await en.GetAsync($"/api/foods/search?q={Uri.EscapeDataString("feijão carioca cozido")}"))).EnumerateArray()
            .Single(f => f.GetProperty("name").GetString() == "Feijão, carioca, cozido");
        Assert.Contains(found.GetProperty("portions").EnumerateArray(), p => p.GetProperty("description").GetString() == "ladle");
    }

    [Fact]
    public async Task LoggingInSpoons_SavesTheGramsAndTheMeasure()
    {
        await ImportSuggestionFoodsAsync();
        var c = await api.NewUserAsync(language: "pt-BR");
        var rice = await TacoFoodAsync("3");
        var food = await Body(await c.GetAsync($"/api/foods/{rice}"));
        var tablespoon = food.GetProperty("portions").EnumerateArray().Single(p => p.GetProperty("description").GetString() == "colher de sopa").GetProperty("id").GetGuid();

        var saved = await Body(await c.PostAsJsonAsync("/api/meals", new
        {
            date = api.Clock.Today, mealType = "Lunch",
            items = new[] { new { foodId = rice, quantity = 4, unit = "Portion", portionId = tablespoon } },
        }, LumaApiFactory.Json));
        var item = saved.GetProperty("meal").GetProperty("items").EnumerateArray().Single();
        Assert.Equal(100, item.GetProperty("grams").GetDouble());                  // 4 × 25 g
        Assert.Equal("colher de sopa", item.GetProperty("portionDescription").GetString());
        Assert.Equal(128, Math.Round(item.GetProperty("calories").GetDouble()));     // TACO: 128 kcal per 100 g

        // Changing the amount on the Today screen keeps working with the measure.
        var updated = await Body(await c.PatchAsJsonAsync($"/api/meals/items/{item.GetProperty("id").GetGuid()}",
            new { quantity = 2, unit = "Portion", portionId = tablespoon }, LumaApiFactory.Json));
        Assert.Equal(50, updated.GetProperty("grams").GetDouble());

        // The Today screen sends only the new count: the same measure is kept.
        var counted = await Body(await c.PatchAsJsonAsync($"/api/meals/items/{item.GetProperty("id").GetGuid()}", new { quantity = 3 }, LumaApiFactory.Json));
        Assert.Equal(75, counted.GetProperty("grams").GetDouble());
        Assert.Equal(3, counted.GetProperty("quantity").GetDouble());
        Assert.Equal("colher de sopa", counted.GetProperty("portionDescription").GetString());
    }

    [Fact]
    public async Task AMeasureFromAnotherFood_IsRejected()
    {
        await ImportSuggestionFoodsAsync();
        var c = await api.NewUserAsync();
        var beansLadle = (await Body(await c.GetAsync($"/api/foods/{await TacoFoodAsync("561")}"))).GetProperty("portions").EnumerateArray()
            .Single(p => p.GetProperty("description").GetString() == "ladle").GetProperty("id").GetGuid();
        var r = await c.PostAsJsonAsync("/api/meals", new
        {
            date = api.Clock.Today, mealType = "Lunch",
            items = new[] { new { foodId = await TacoFoodAsync("3"), quantity = 1, unit = "Portion", portionId = beansLadle } },
        }, LumaApiFactory.Json);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}

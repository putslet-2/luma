using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class QuickLoggingApiTests(LumaApiFactory api)
{
    private static async Task<JsonElement> Body(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>(Json);
    }

    /// <summary>A user food (deterministic, unaffected by other tests' food caches).</summary>
    private static async Task<Guid> Food(HttpClient c, string name, double kcal) =>
        (await Body(await c.PostAsJsonAsync("/api/foods", new { name, energyKcalPer100g = kcal, proteinPer100g = 5, carbohydratePer100g = 20, fatPer100g = 3, fibrePer100g = 1 }, Json)))
        .GetProperty("id").GetGuid();

    private static async Task<JsonElement> Log(HttpClient c, DateOnly date, string mealType, params (Guid Food, double Grams)[] items) =>
        await Body(await c.PostAsJsonAsync("/api/meals", new { date, mealType, items = items.Select(i => new { foodId = i.Food, grams = i.Grams }) }, Json));

    private static IEnumerable<Guid> AddedIds(JsonElement saved) => saved.GetProperty("addedItemIds").EnumerateArray().Select(x => x.GetGuid());

    private static async Task<JsonElement> Day(HttpClient c, DateOnly date) => await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={date:yyyy-MM-dd}", Json);

    private static JsonElement[] Items(JsonElement meal) => meal.GetProperty("items").EnumerateArray().ToArray();

    [Fact]
    public async Task RecentFoods_MostLoggedFirst_WithLastPortion()
    {
        var c = await api.NewUserAsync();
        var today = api.Clock.Today;
        var oats = await Food(c, "Porridge oats", 380);
        var apple = await Food(c, "Apple", 52);
        await Log(c, today.AddDays(-3), "Breakfast", (oats, 40));
        await Log(c, today.AddDays(-2), "Breakfast", (oats, 50));
        await Log(c, today.AddDays(-1), "Snack", (apple, 150));
        await Log(c, today.AddDays(-1), "Breakfast", (oats, 60));

        var recent = (await c.GetFromJsonAsync<JsonElement>("/api/meals/recent-foods", Json)).EnumerateArray().ToArray();
        Assert.Equal(["Porridge oats", "Apple"], recent.Select(r => r.GetProperty("foodName").GetString()));
        Assert.Equal(3, recent[0].GetProperty("timesLogged").GetInt32());
        Assert.Equal(60, recent[0].GetProperty("grams").GetDouble());             // the latest portion, not the first
        Assert.Equal(228, recent[0].GetProperty("calories").GetDouble());          // 380 kcal/100 g × 60 g
        Assert.Equal(today.AddDays(-1), DateOnly.Parse(recent[0].GetProperty("lastLoggedOn").GetString()!));
    }

    [Fact]
    public async Task RecentFoods_IgnoresOldItems_AndOtherUsers()
    {
        var c = await api.NewUserAsync();
        var other = await api.NewUserAsync();
        var today = api.Clock.Today;
        await Log(c, today.AddDays(-61), "Lunch", (await Food(c, "Old soup", 40), 300));
        await Log(other, today, "Lunch", (await Food(other, "Someone else's stew", 90), 300));
        Assert.Empty((await c.GetFromJsonAsync<JsonElement>("/api/meals/recent-foods", Json)).EnumerateArray());
    }

    [Fact]
    public async Task Repeat_AddsTheSameItemsAgain_ValuesAsLogged()
    {
        var c = await api.NewUserAsync();
        var today = api.Clock.Today;
        var bread = await Food(c, "Wholemeal bread", 250);
        var cheese = await Food(c, "White cheese", 260);
        var yesterday = await Log(c, today.AddDays(-1), "Breakfast", (bread, 50), (cheese, 30));
        var ids = AddedIds(yesterday).ToList();

        // The user corrected the cheese yesterday; the copy keeps the correction.
        await Body(await c.PatchAsJsonAsync($"/api/meals/items/{ids[1]}",
            new { correctedValues = new { calories = 70, proteinGrams = 5, carbohydrateGrams = 1, fatGrams = 5, fibreGrams = 0 } }, Json));

        var saved = await Body(await c.PostAsJsonAsync("/api/meals/repeat", new { date = today, mealType = "Breakfast", itemIds = ids }, Json));
        var items = Items(saved.GetProperty("meal"));
        Assert.Equal(["Wholemeal bread", "White cheese"], items.Select(i => i.GetProperty("foodName").GetString()));
        Assert.All(items, i => Assert.Equal("Repeat", i.GetProperty("entryMethod").GetString()));
        Assert.Equal(125, items[0].GetProperty("calories").GetDouble());
        Assert.Equal(70, items[1].GetProperty("calories").GetDouble());
        Assert.True(items[1].GetProperty("isUserCorrected").GetBoolean());

        Assert.Equal(195, (await Day(c, today)).GetProperty("totals").GetProperty("calories").GetDouble());
        Assert.Equal(2, Items((await Day(c, today.AddDays(-1))).GetProperty("meals")[0]).Length); // yesterday is untouched
    }

    [Fact]
    public async Task Repeat_KeepsTheOrderGiven()
    {
        var c = await api.NewUserAsync();
        var today = api.Clock.Today;
        var names = new[] { "Rice", "Beans", "Grilled chicken", "Salad", "Orange" };
        var foods = new List<Guid>();
        foreach (var n in names) foods.Add(await Food(c, n, 100));
        var ids = AddedIds(await Log(c, today.AddDays(-1), "Lunch", foods.Select(f => (f, 100.0)).ToArray())).ToList();

        await Body(await c.PostAsJsonAsync("/api/meals/repeat", new { date = today, mealType = "Lunch", itemIds = ids }, Json));
        var meal = (await Day(c, today)).GetProperty("meals")[0];
        Assert.Equal(names, Items(meal).Select(i => i.GetProperty("foodName").GetString()));
    }

    [Fact]
    public async Task Repeat_WithSameKey_IsSavedOnce()
    {
        var c = await api.NewUserAsync();
        var today = api.Clock.Today;
        var ids = AddedIds(await Log(c, today.AddDays(-1), "Snack", (await Food(c, "Yogurt", 60), 170))).ToList();
        var request = new { date = today, mealType = "Snack", itemIds = ids, idempotencyKey = Guid.NewGuid().ToString() };

        await Body(await c.PostAsJsonAsync("/api/meals/repeat", request, Json));
        var second = await Body(await c.PostAsJsonAsync("/api/meals/repeat", request, Json));
        Assert.True(second.GetProperty("replayed").GetBoolean());
        Assert.Single(Items((await Day(c, today)).GetProperty("meals")[0]));
    }

    [Fact]
    public async Task Repeat_SomeoneElsesItem_IsNotFound()
    {
        var owner = await api.NewUserAsync();
        var ids = AddedIds(await Log(owner, api.Clock.Today, "Dinner", (await Food(owner, "Lasagne", 160), 300))).ToList();
        var intruder = await api.NewUserAsync();
        var res = await intruder.PostAsJsonAsync("/api/meals/repeat", new { date = api.Clock.Today, mealType = "Dinner", itemIds = ids }, Json);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Empty((await Day(intruder, api.Clock.Today)).GetProperty("meals").EnumerateArray());
    }

    [Fact]
    public async Task Favourite_SaveLogAndDelete()
    {
        var c = await api.NewUserAsync();
        var today = api.Clock.Today;
        var coffee = await Food(c, "Coffee with milk", 30);
        var toast = await Food(c, "Toast with butter", 330);
        var ids = AddedIds(await Log(c, today.AddDays(-1), "Breakfast", (toast, 60), (coffee, 200))).ToList();

        var fav = await Body(await c.PostAsJsonAsync("/api/favourites", new { name = "  My usual breakfast ", itemIds = ids }, Json));
        Assert.Equal("My usual breakfast", fav.GetProperty("name").GetString());
        Assert.Equal(258, fav.GetProperty("totals").GetProperty("calories").GetDouble()); // 198 + 60

        // The favourite is a snapshot: editing yesterday's meal doesn't change it.
        (await c.DeleteAsync($"/api/meals/items/{ids[0]}")).EnsureSuccessStatusCode();
        var list = (await c.GetFromJsonAsync<JsonElement>("/api/favourites", Json)).EnumerateArray().ToArray();
        Assert.Equal(2, Single(list).GetProperty("items").GetArrayLength());

        var logged = await Body(await c.PostAsJsonAsync($"/api/favourites/{fav.GetProperty("id").GetGuid()}/log", new { date = today, mealType = "Breakfast" }, Json));
        Assert.Equal(["Toast with butter", "Coffee with milk"], Items(logged.GetProperty("meal")).Select(i => i.GetProperty("foodName").GetString()));
        Assert.Equal(258, (await Day(c, today)).GetProperty("totals").GetProperty("calories").GetDouble());

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/favourites/{fav.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<JsonElement>("/api/favourites", Json)).EnumerateArray());
        Assert.Equal(258, (await Day(c, today)).GetProperty("totals").GetProperty("calories").GetDouble()); // logged meals stay
    }

    private static JsonElement Single(JsonElement[] list) => Assert.Single(list);

    [Fact]
    public async Task Favourites_ArePrivate()
    {
        var owner = await api.NewUserAsync();
        var ids = AddedIds(await Log(owner, api.Clock.Today, "Lunch", (await Food(owner, "Feijoada", 150), 350))).ToList();
        var fav = await Body(await owner.PostAsJsonAsync("/api/favourites", new { name = "Sunday lunch", itemIds = ids }, Json));
        var id = fav.GetProperty("id").GetGuid();

        var other = await api.NewUserAsync();
        Assert.Empty((await other.GetFromJsonAsync<JsonElement>("/api/favourites", Json)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/favourites/{id}/log", new { date = api.Clock.Today, mealType = "Lunch" }, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/favourites/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/favourites", new { name = "Stolen", itemIds = ids }, Json)).StatusCode);
    }

    [Fact]
    public async Task Favourite_NameIsRequired()
    {
        var c = await api.NewUserAsync();
        var ids = AddedIds(await Log(c, api.Clock.Today, "Snack", (await Food(c, "Nuts", 600), 30))).ToList();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/favourites", new { name = "", itemIds = ids }, Json)).StatusCode);
    }

    [Fact]
    public async Task Favourites_AreInTheDataExport_AndDeletedWithTheAccount()
    {
        var c = await api.NewUserAsync();
        var ids = AddedIds(await Log(c, api.Clock.Today, "Snack", (await Food(c, "Banana bread", 320), 80))).ToList();
        await Body(await c.PostAsJsonAsync("/api/favourites", new { name = "Afternoon treat", itemIds = ids }, Json));

        var export = await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json);
        Assert.Equal("Afternoon treat", export.GetProperty("favouriteMeals")[0].GetProperty("name").GetString());
        var userId = export.GetProperty("account").GetProperty("id").GetGuid();

        (await c.DeleteAsync("/api/me")).EnsureSuccessStatusCode();
        await using var db = api.CreateDbContext();
        Assert.False(db.FavouriteMeals.Any(f => f.UserId == userId));
    }

    [Fact]
    public async Task NeedsHealthDataConsent()
    {
        var c = await api.NewUserAsync(healthConsent: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/meals/recent-foods")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/favourites")).StatusCode);
    }
}

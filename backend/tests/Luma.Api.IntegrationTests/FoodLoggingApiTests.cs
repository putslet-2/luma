using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PhotoRetention = Luma.Api.Application.PhotoRetention;
using ExternalFoodSearchMemory = Luma.Api.Application.ExternalFoodSearchMemory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class FoodLoggingApiTests(LumaApiFactory api)
{
    private static readonly byte[] Png = TestImages.Png(withMetadata: false);

    private async Task<HttpClient> User(bool ai = true)
    {
        var c = await api.NewUserAsync(aiConsent: ai);
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(api.Clock.Today), Json)).EnsureSuccessStatusCode();
        return c;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Json);

    private static object ConfirmBody(JsonElement draft, DateOnly date, string key, Guid? photoId = null) => new
    {
        date,
        mealType = draft.GetProperty("mealType").ValueKind == JsonValueKind.Null ? "Snack" : draft.GetProperty("mealType").GetString(),
        idempotencyKey = key,
        photoId,
        items = draft.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("status").GetString() == "Ready")
            .Select(i => new
            {
                foodId = i.GetProperty("food").GetProperty("id").GetGuid(),
                quantity = i.GetProperty("quantity").GetDouble(),
                unit = i.GetProperty("unit").GetString(),
                entryMethod = draft.GetProperty("source").GetString(),
                portionIsEstimate = i.GetProperty("isEstimate").GetBoolean(),
            }).ToArray(),
    };

    // ------------------------------------------------------------------ Natural language

    [Fact] // Acceptance: describe a meal, review nutrition from the database, save, dashboard updates immediately
    public async Task DescribeMeal_ReviewDraft_Confirm_UpdatesDashboard()
    {
        var c = await User();
        var res = await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "I ate 100g of cooked rice, 120g grilled chicken and 80g salad." }, Json);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var draft = await Body(res);

        Assert.Equal("Text", draft.GetProperty("source").GetString());
        Assert.Equal("Lunch", draft.GetProperty("mealType").GetString());
        var items = draft.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        Assert.All(items, i => Assert.Equal("Ready", i.GetProperty("status").GetString()));
        Assert.All(items, i => Assert.True(i.GetProperty("food").GetProperty("isVerifiedSource").GetBoolean()));
        var rice = items[0];
        Assert.Equal("Rice, white, long-grain, regular, cooked", rice.GetProperty("food").GetProperty("name").GetString());
        Assert.Equal(130, rice.GetProperty("nutrition").GetProperty("calories").GetDouble()); // from the database, 130 kcal/100 g
        Assert.Equal("Boiled", rice.GetProperty("cookingMethod").GetString());
        Assert.Equal(344, draft.GetProperty("estimatedTotals").GetProperty("calories").GetDouble()); // 130 + 198 + 16
        Assert.Contains(draft.GetProperty("notices").EnumerateArray(), n => n.GetString()!.Contains("Ciqual"));

        // Nothing saved yet.
        var before = await c.GetFromJsonAsync<JsonElement>($"/api/dashboard?date={api.Clock.Today:yyyy-MM-dd}", Json);
        Assert.Equal(0, before.GetProperty("consumed").GetProperty("calories").GetDouble());

        var saved = await c.PostAsJsonAsync("/api/meals", ConfirmBody(draft, api.Clock.Today, "key-describe-0001"), Json);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var savedBody = await Body(saved);
        Assert.All(savedBody.GetProperty("meal").GetProperty("items").EnumerateArray(), i => Assert.Equal("Text", i.GetProperty("entryMethod").GetString()));

        var after = await c.GetFromJsonAsync<JsonElement>($"/api/dashboard?date={api.Clock.Today:yyyy-MM-dd}", Json);
        Assert.Equal(344, after.GetProperty("consumed").GetProperty("calories").GetDouble());
        Assert.Equal(41.1, after.GetProperty("consumed").GetProperty("proteinGrams").GetDouble());
        Assert.Equal(1916, after.GetProperty("remainingCalories").GetDouble());
    }

    [Fact]
    public async Task UnknownFood_NeedsChoice_AndCannotBeSavedWithoutFood()
    {
        var c = await User();
        var draft = await Body(await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "rice, chicken, salad and a smoothie" }, Json));
        var smoothie = draft.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("detectedName").GetString() == "dragonfruit smoothie");
        Assert.Equal("ChooseFood", smoothie.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, smoothie.GetProperty("nutrition").ValueKind); // no invented values
        Assert.Contains(draft.GetProperty("notices").EnumerateArray(), n => n.GetString()!.Contains("choose"));

        var res = await c.PostAsJsonAsync("/api/meals", new { date = api.Clock.Today, mealType = "Lunch", items = new[] { new { quantity = 1, unit = "Portion" } } }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task InvalidAiItems_AreDroppedAndReported()
    {
        var c = await User();
        var draft = await Body(await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "something weird" }, Json));
        Assert.Equal(3, draft.GetProperty("items").GetArrayLength());
        Assert.Contains(draft.GetProperty("issues").EnumerateArray(), i => i.GetString() == "item_3_invalid_quantity");
    }

    [Fact]
    public async Task AiFeatures_RequireConsent()
    {
        var c = await User(ai: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "rice" }, Json)).StatusCode);
        using var form = PhotoForm(Png);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/meals/analyze-photo", form)).StatusCode);
    }

    [Fact]
    public async Task ParseText_ValidatesLength()
    {
        var c = await User();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/meals/parse-text", new { text = new string('a', 1001) }, Json)).StatusCode);
    }

    [Fact] // regression: "2 slices" became 0; "banana, raw" missed the cached "Bananas, raw"
    public async Task HouseholdUnits_KeepAmounts_AndPunctuatedNamesMatchCache()
    {
        var c = await User();
        await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json); // banana now cached
        var draft = await Body(await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "for breakfast 2 slices of bread and a banana" }, Json));
        var items = draft.GetProperty("items").EnumerateArray().ToList();

        var bread = items.Single(i => i.GetProperty("detectedName").GetString() == "bread, whole wheat");
        Assert.Equal(2, bread.GetProperty("quantity").GetDouble());
        Assert.Equal("Portion", bread.GetProperty("unit").GetString());

        var banana = items.Single(i => i.GetProperty("detectedName").GetString() == "banana, raw");
        Assert.Equal("Ready", banana.GetProperty("status").GetString());
        Assert.Equal("Bananas, raw", banana.GetProperty("food").GetProperty("name").GetString());
        Assert.Equal(105.02, banana.GetProperty("nutrition").GetProperty("calories").GetDouble()); // 1 medium = 118 g
    }

    [Fact]
    public async Task FoodDatabaseBusy_IsExplained()
    {
        var c = await User();
        api.Foods.Unavailable = true;
        api.Services.GetRequiredService<ExternalFoodSearchMemory>().Clear(); // another test may have searched it already
        try
        {
            var draft = await Body(await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "dragon fruit smoothie" }, Json));
            Assert.Contains(draft.GetProperty("notices").EnumerateArray(), n => n.GetString()!.Contains("busy"));
        }
        finally
        {
            api.Foods.Unavailable = false;
        }
    }

    // ------------------------------------------------------------------ Duplicate prevention

    [Fact]
    public async Task SameIdempotencyKey_SavesOnce()
    {
        var c = await User();
        var draft = await Body(await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "rice chicken salad" }, Json));
        var body = ConfirmBody(draft, api.Clock.Today, "key-dup-00000001");

        var first = await Body(await c.PostAsJsonAsync("/api/meals", body, Json));
        var second = await Body(await c.PostAsJsonAsync("/api/meals", body, Json));
        Assert.False(first.GetProperty("replayed").GetBoolean());
        Assert.True(second.GetProperty("replayed").GetBoolean());
        Assert.Equal(first.GetProperty("addedItemIds").ToString(), second.GetProperty("addedItemIds").ToString());

        var daily = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={api.Clock.Today:yyyy-MM-dd}", Json);
        Assert.Equal(344, daily.GetProperty("totals").GetProperty("calories").GetDouble());
    }

    [Fact]
    public async Task ConcurrentDuplicateSubmissions_SaveOnce()
    {
        var c = await User();
        var draft = await Body(await c.PostAsJsonAsync("/api/meals/parse-text", new { text = "rice chicken salad" }, Json));
        var body = ConfirmBody(draft, api.Clock.Today.AddDays(-1), "key-race-0000001");
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => c.PostAsJsonAsync("/api/meals", body, Json)));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var daily = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={api.Clock.Today.AddDays(-1):yyyy-MM-dd}", Json);
        Assert.Equal(344, daily.GetProperty("totals").GetProperty("calories").GetDouble());
    }

    private async Task<JsonElement> Banana(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json)).EnumerateArray().First(f => f.GetProperty("name").GetString() == "Bananas, raw");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentFirstSaves_ToAnEmptyMeal_AreAllKept(bool withKeys)
    {
        // Two devices (or a quick double add) adding different foods to an empty breakfast at the same moment.
        var c = await User();
        var banana = (await Banana(c)).GetProperty("id").GetGuid();
        var date = api.Clock.Today.AddDays(-20 - (withKeys ? 1 : 0));
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => c.PostAsJsonAsync("/api/meals", new
        {
            date, mealType = "Breakfast", idempotencyKey = withKeys ? $"first-save-{Guid.NewGuid():N}" : null,
            items = new[] { new { foodId = banana, grams = 100 + i } },
        }, Json)));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var daily = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={date:yyyy-MM-dd}", Json);
        var meals = daily.GetProperty("meals");
        Assert.Equal(1, meals.GetArrayLength());
        Assert.Equal(5, meals[0].GetProperty("items").GetArrayLength());
        Assert.Equal(Math.Round(0.89 * (100 + 101 + 102 + 103 + 104), 2), daily.GetProperty("totals").GetProperty("calories").GetDouble(), 2);
    }

    [Fact]
    public async Task EditingTheWeightOfACorrectedPortionItem_KeepsTheCountInPortions()
    {
        var c = await User();
        var banana = await Banana(c);
        var food = await c.GetFromJsonAsync<JsonElement>($"/api/foods/{banana.GetProperty("id").GetGuid()}", Json);
        var portion = food.GetProperty("portions")[0];
        var portionGrams = portion.GetProperty("amountInBaseUnit").GetDouble();
        var saved = await Body(await c.PostAsJsonAsync("/api/meals", new
        {
            date = api.Clock.Today.AddDays(-22), mealType = "Snack",
            items = new[] { new { foodId = banana.GetProperty("id").GetGuid(), quantity = 2.0, unit = "Portion", portionId = portion.GetProperty("id").GetGuid() } },
        }, Json));
        var id = saved.GetProperty("meal").GetProperty("items")[0].GetProperty("id").GetGuid();
        (await c.PatchAsJsonAsync($"/api/meals/items/{id}", new { correctedValues = new { calories = 200, proteinGrams = 2, carbohydrateGrams = 50, fatGrams = 1, fibreGrams = 6 } }, Json))
            .EnsureSuccessStatusCode();

        var edited = await Body(await c.PatchAsJsonAsync($"/api/meals/items/{id}", new { grams = Math.Round(portionGrams * 3, 2) }, Json));
        Assert.Equal("Portion", edited.GetProperty("unit").GetString());
        Assert.Equal(3, edited.GetProperty("quantity").GetDouble(), 2);
        Assert.Equal(300, edited.GetProperty("calories").GetDouble(), 1); // corrected values scale with the amount
    }

    // ------------------------------------------------------------------ Photos

    private static MultipartFormDataContent PhotoForm(byte[] bytes, string contentType = "image/png")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "photo", "meal.png");
        return form;
    }

    [Fact]
    public async Task Photo_GivesEstimatesWithUncertainty_StoredEncrypted_DeletedOnConfirm()
    {
        var c = await User();
        using var form = PhotoForm(Png);
        var res = await c.PostAsync("/api/meals/analyze-photo", form);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var draft = await Body(res);

        Assert.Equal("Photo", draft.GetProperty("source").GetString());
        var items = draft.GetProperty("items").EnumerateArray().ToList();
        var side = items.Single(i => i.GetProperty("separateDish").GetBoolean());
        Assert.Equal("rice, white, cooked", side.GetProperty("detectedName").GetString());
        Assert.Contains(draft.GetProperty("notices").EnumerateArray(), n => n.GetString()!.Contains("another plate"));
        var item = items.Single(i => !i.GetProperty("separateDish").GetBoolean());
        Assert.True(item.GetProperty("isEstimate").GetBoolean());
        Assert.Equal("Medium", item.GetProperty("confidence").GetString());
        Assert.Equal(90, item.GetProperty("quantityMin").GetDouble());
        Assert.Equal(160, item.GetProperty("quantityMax").GetDouble());
        Assert.Equal(106.8, item.GetProperty("nutrition").GetProperty("calories").GetDouble()); // USDA banana x 120 g
        Assert.Contains(draft.GetProperty("notices").EnumerateArray(), n => n.GetString()!.Contains("approximate"));
        Assert.Equal(Png, api.Ai.LastImage);

        // Stored encrypted under a random name.
        var photoId = draft.GetProperty("photoId").GetGuid();
        string key;
        await using (var db = api.CreateDbContext()) key = (await db.MealPhotos.SingleAsync(p => p.Id == photoId)).StorageKey!;
        var onDisk = await File.ReadAllBytesAsync(Path.Combine(api.PhotoPath, key + ".bin"));
        Assert.False(onDisk.AsSpan().StartsWith(Png.AsSpan(0, 8)));

        // Confirming deletes the image.
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/meals", ConfirmBody(draft, api.Clock.Today, "key-photo-000001", photoId), Json)).StatusCode);
        Assert.False(File.Exists(Path.Combine(api.PhotoPath, key + ".bin")));
        await using (var db = api.CreateDbContext())
        {
            var photo = await db.MealPhotos.SingleAsync(p => p.Id == photoId);
            Assert.Null(photo.StorageKey);
            Assert.NotNull(photo.MealId);
        }

        var saved = await c.GetFromJsonAsync<JsonElement>($"/api/meals/daily?date={api.Clock.Today:yyyy-MM-dd}", Json);
        var savedItem = saved.GetProperty("meals")[0].GetProperty("items")[0];
        Assert.True(savedItem.GetProperty("portionIsEstimate").GetBoolean());
        Assert.Equal("Photo", savedItem.GetProperty("entryMethod").GetString());
    }

    [Fact] // privacy: GPS/device metadata never reaches storage or the AI
    public async Task Photo_MetadataIsStripped_BeforeStorageAndAi()
    {
        var c = await User();
        using var form = PhotoForm(TestImages.Jpeg(withMetadata: true), "image/jpeg");
        var draft = await Body(await c.PostAsync("/api/meals/analyze-photo", form));

        Assert.False(TestImages.Contains(api.Ai.LastImage!, "GPSLatitude"));
        Assert.True(TestImages.Contains(api.Ai.LastImage!, "PIXELDATA"));

        var photoId = draft.GetProperty("photoId").GetGuid();
        string key;
        await using (var db = api.CreateDbContext()) key = (await db.MealPhotos.SingleAsync(p => p.Id == photoId)).StorageKey!;
        using var scope = api.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<Luma.Infrastructure.Photos.IPhotoStore>().ReadAsync(key, default);
        Assert.False(TestImages.Contains(stored!, "GPSLatitude"));
        Assert.Equal(TestImages.Jpeg(withMetadata: false), stored);
    }

    [Fact]
    public async Task Photo_RejectsNonImagesAndLargeFiles()
    {
        var c = await User();
        using var notImage = PhotoForm("hello, not an image"u8.ToArray(), "image/png"); // lies about its type
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await c.PostAsync("/api/meals/analyze-photo", notImage)).StatusCode);

        var big = new byte[5 * 1024 * 1024 + 1];
        Png.CopyTo(big, 0);
        using var corrupt = PhotoForm(Png[..30]); // looks like a PNG but is truncated
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await c.PostAsync("/api/meals/analyze-photo", corrupt)).StatusCode);
        using var tooBig = PhotoForm(big);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await c.PostAsync("/api/meals/analyze-photo", tooBig)).StatusCode);
    }

    [Fact]
    public async Task UnconfirmedPhotos_AreDeletedAfterRetention()
    {
        var c = await User();
        using var form = PhotoForm(Png);
        var photoId = (await Body(await c.PostAsync("/api/meals/analyze-photo", form))).GetProperty("photoId").GetGuid();
        string key;
        await using (var db = api.CreateDbContext()) key = (await db.MealPhotos.SingleAsync(p => p.Id == photoId)).StorageKey!;

        var realNow = api.Clock.Now;
        try
        {
            api.Clock.Now = realNow.AddHours(25);
            using var scope = api.Services.CreateScope();
            Assert.True(await scope.ServiceProvider.GetRequiredService<PhotoRetention>().PurgeExpiredAsync(default) >= 1);
        }
        finally
        {
            api.Clock.Now = realNow;
        }

        Assert.False(File.Exists(Path.Combine(api.PhotoPath, key + ".bin")));
        await using (var db = api.CreateDbContext())
        {
            var photo = await db.MealPhotos.SingleAsync(p => p.Id == photoId);
            Assert.Null(photo.StorageKey);
            Assert.Null(photo.AnalysisJson);
        }
    }

    [Fact]
    public async Task DeletingAccount_DeletesPhotoFiles()
    {
        var c = await User();
        using var form = PhotoForm(Png);
        var photoId = (await Body(await c.PostAsync("/api/meals/analyze-photo", form))).GetProperty("photoId").GetGuid();
        string key;
        await using (var db = api.CreateDbContext()) key = (await db.MealPhotos.SingleAsync(p => p.Id == photoId)).StorageKey!;

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAccountAsync(c)).StatusCode);
        Assert.False(File.Exists(Path.Combine(api.PhotoPath, key + ".bin")));
    }

    // ------------------------------------------------------------------ Search, portions, units, barcode

    [Fact]
    public async Task StandardPortions_AreUsed()
    {
        var c = await User();
        var banana = (await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json))[0];
        var detail = await c.GetFromJsonAsync<JsonElement>($"/api/foods/{banana.GetProperty("id").GetGuid()}", Json);
        var medium = detail.GetProperty("portions").EnumerateArray().Single(p => p.GetProperty("description").GetString()!.Contains("medium"));
        Assert.Equal(118, medium.GetProperty("amountInBaseUnit").GetDouble());

        var saved = await Body(await c.PostAsJsonAsync("/api/meals", new
        {
            date = api.Clock.Today, mealType = "Snack",
            items = new[] { new { foodId = banana.GetProperty("id").GetGuid(), quantity = 1, unit = "Portion", portionId = medium.GetProperty("id").GetGuid() } },
        }, Json));
        var item = saved.GetProperty("meal").GetProperty("items")[0];
        Assert.Equal(118, item.GetProperty("grams").GetDouble());
        Assert.Equal(105.02, item.GetProperty("calories").GetDouble());
        Assert.Contains("medium", item.GetProperty("portionDescription").GetString());
    }

    [Fact]
    public async Task BrandSearch_Millilitres_AndUnitMismatch()
    {
        var c = await User();
        var juice = (await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=prairie", Json))[0];
        Assert.Equal("PRAIRIE FARMS", juice.GetProperty("brand").GetString());
        Assert.Equal("Millilitre", juice.GetProperty("baseUnit").GetString());
        var id = juice.GetProperty("id").GetGuid();

        var grams = await c.PostAsJsonAsync("/api/meals", new { date = api.Clock.Today, mealType = "Breakfast", items = new[] { new { foodId = id, quantity = 250, unit = "Gram" } } }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, grams.StatusCode);
        Assert.Equal("unit_mismatch", (await Body(grams)).GetProperty("code").GetString());

        var ml = await Body(await c.PostAsJsonAsync("/api/meals", new { date = api.Clock.Today, mealType = "Breakfast", items = new[] { new { foodId = id, quantity = 250, unit = "Millilitre" } } }, Json));
        Assert.Equal(115, ml.GetProperty("meal").GetProperty("items")[0].GetProperty("calories").GetDouble());
    }

    [Fact]
    public async Task Barcode_Lookup()
    {
        var c = await User();
        var res = await c.GetAsync("/api/foods/barcode/072730292413");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("ORANGE JUICE", (await Body(res)).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/foods/barcode/abc")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/foods/barcode/00000000")).StatusCode); // all zeros
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/foods/barcode/12345678")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/foods/barcode/0072730292413")).StatusCode); // EAN-13 form of the UPC
    }

    [Fact]
    public async Task CustomFood_InMillilitres_WithServing()
    {
        var c = await User();
        var food = await Body(await c.PostAsJsonAsync("/api/foods", new
        {
            name = "Homemade smoothie", energyKcalPer100g = 60, proteinPer100g = 2, carbohydratePer100g = 12, fatPer100g = 0.5, fibrePer100g = 1.5,
            baseUnit = "Millilitre", servingSize = 300, servingDescription = "1 glass",
        }, Json));
        Assert.False(food.GetProperty("isVerifiedSource").GetBoolean());
        var portions = food.GetProperty("portions").EnumerateArray().ToArray();
        var portion = Assert.Single(portions, p => !p.GetProperty("isEstimate").GetBoolean());
        Assert.Equal(300, portion.GetProperty("amountInBaseUnit").GetDouble());
        Assert.True(portion.GetProperty("isDefault").GetBoolean());
        // Standard spoon and cup volumes are offered too, but not a second "glass" next to the user's own.
        Assert.DoesNotContain(portions, p => p.GetProperty("description").GetString() == "glass");
        Assert.Contains(portions, p => p.GetProperty("description").GetString() == "tablespoon");
    }
}

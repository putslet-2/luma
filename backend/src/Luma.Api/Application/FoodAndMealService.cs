using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Foods;
using Luma.Infrastructure.Photos;
using Luma.Nutrition.FoodLogging;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record NutrientsPer100g(double? EnergyKcal, double? Protein, double? Carbohydrate, double? Fat, double? Fibre);

/// <param name="IsEstimate">A household measure (spoon, ladle, unit…): its weight is a typical value, not measured.</param>
/// <param name="IsDefault">The portion to suggest first when the user picks this food.</param>
public sealed record PortionResponse(Guid Id, string Description, double AmountInBaseUnit, bool IsEstimate = false, bool IsDefault = false);

public sealed record FoodResponse(
    Guid Id, string Name, string? AlternateName, string? Brand, string Source, string SourceCode, bool IsVerifiedSource, string? Attribution,
    BaseUnit BaseUnit, string? Barcode, double? ServingSizeGrams, string? ServingDescription,
    NutrientsPer100g Per100g, IReadOnlyList<PortionResponse> Portions);

public sealed record CreateFoodRequest(
    [Required, StringLength(200, MinimumLength = 1)] string Name,
    [StringLength(200)] string? Brand,
    [Range(0, 900)] double EnergyKcalPer100g,
    [Range(0, 100)] double ProteinPer100g,
    [Range(0, 100)] double CarbohydratePer100g,
    [Range(0, 100)] double FatPer100g,
    [Range(0, 100)] double FibrePer100g,
    BaseUnit BaseUnit = BaseUnit.Gram,
    [Range(1, 2000)] double? ServingSize = null,
    [StringLength(100)] string? ServingDescription = null);

public sealed record PortionNutrients(
    [Range(0, 10000)] double Calories, [Range(0, 1000)] double ProteinGrams, [Range(0, 1000)] double CarbohydrateGrams,
    [Range(0, 1000)] double FatGrams, [Range(0, 1000)] double FibreGrams);

public sealed record MealItemRequest
{
    [Required] public Guid? FoodId { get; init; }

    /// <summary>Amount in <see cref="Unit"/>. For portions, the number of portions.</summary>
    [Range(0.01, 5000)] public double? Quantity { get; init; }
    public QuantityUnit? Unit { get; init; }
    public Guid? PortionId { get; init; }

    /// <summary>Legacy: amount in the food's base unit (g or ml).</summary>
    [Range(0.1, 5000)] public double? Grams { get; init; }

    /// <summary>Optional corrected values for this portion (user knows better, e.g. from a label).</summary>
    public PortionNutrients? CorrectedValues { get; init; }

    public EntryMethod EntryMethod { get; init; } = EntryMethod.Search;
    public CookingMethod CookingMethod { get; init; } = CookingMethod.Unknown;

    /// <summary>True when the portion is an unedited photo estimate.</summary>
    public bool PortionIsEstimate { get; init; }
}

public sealed record CreateMealRequest
{
    public required DateOnly Date { get; init; }
    public required MealType MealType { get; init; }
    [MinLength(1), MaxLength(30)] public required List<MealItemRequest> Items { get; init; }

    /// <summary>Client-generated key (e.g. a UUID) for this save. Retrying with the same key never duplicates the meal.</summary>
    [StringLength(64, MinimumLength = 8)] public string? IdempotencyKey { get; init; }

    /// <summary>Photo this meal was logged from; its image is deleted once the meal is saved.</summary>
    public Guid? PhotoId { get; init; }
}

public sealed record UpdateMealItemRequest
{
    [Range(0.01, 5000)] public double? Quantity { get; init; }
    public QuantityUnit? Unit { get; init; }
    public Guid? PortionId { get; init; }
    [Range(0.1, 5000)] public double? Grams { get; init; }
    public PortionNutrients? CorrectedValues { get; init; }
}

public sealed record MealItemResponse(
    Guid Id, Guid? FoodId, string FoodName, string Source, bool IsVerifiedSource, double Quantity, QuantityUnit Unit,
    string? PortionDescription, double Grams, BaseUnit BaseUnit, double Calories, double ProteinGrams, double CarbohydrateGrams,
    double FatGrams, double FibreGrams, bool IsUserCorrected, EntryMethod EntryMethod, bool PortionIsEstimate, CookingMethod CookingMethod);

public sealed record MealResponse(Guid Id, DateOnly Date, MealType MealType, IReadOnlyList<MealItemResponse> Items, NutritionTotals Totals);

public sealed record SaveMealResponse(MealResponse Meal, IReadOnlyList<Guid> AddedItemIds, bool Replayed);

public sealed record NutritionTotals(double Calories, double ProteinGrams, double CarbohydrateGrams, double FatGrams, double FibreGrams)
{
    public static readonly NutritionTotals Zero = new(0, 0, 0, 0, 0);

    public static NutritionTotals Sum(IEnumerable<MealItem> items)
    {
        var list = items.ToList();
        return Sum(list.Select(i => new NutritionTotals(i.Calories, i.ProteinGrams, i.CarbohydrateGrams, i.FatGrams, i.FibreGrams)));
    }

    public static NutritionTotals Sum(IEnumerable<NutritionTotals> parts)
    {
        var list = parts.ToList();
        return new(Math.Round(list.Sum(i => i.Calories), 1), Math.Round(list.Sum(i => i.ProteinGrams), 1),
            Math.Round(list.Sum(i => i.CarbohydrateGrams), 1), Math.Round(list.Sum(i => i.FatGrams), 1), Math.Round(list.Sum(i => i.FibreGrams), 1));
    }
}

public sealed record DailyMealsResponse(DateOnly Date, IReadOnlyList<MealResponse> Meals, NutritionTotals Totals, bool MarkedComplete);

public sealed record DailySummary(DateOnly Date, NutritionTotals Totals, int MealsLogged, bool MarkedComplete);

/// <summary>Food database access: search, details with portions, barcode, user foods. Never uses AI.</summary>
public sealed class FoodService(LumaDbContext db, IEnumerable<IFoodDataProvider> providers, TimeProvider clock, ILogger<FoodService> log, ExternalFoodSearchMemory recent)
{
    /// <summary>True when the external database couldn't be reached during this request (e.g. rate limited).</summary>
    public bool ExternalSourceUnavailable { get; private set; }

    private IQueryable<Food> Foods => db.Foods.Include(f => f.Source).Include(f => f.Nutrients).Include(f => f.Portions);

    /// <summary>
    /// Searches name, alternate-language name and brand, ignoring accents, gender/plural endings and small typos.
    /// Order: the user's own foods, then by <see cref="FoodMatcher.Rank"/> (official tables Ciqual/TACO before
    /// packaged products, unless the query names the brand). External sources (Open Food Facts, then USDA as a
    /// fallback) are only asked when no verified local food matches well, and the same query at most once per
    /// <see cref="ExternalFoodSearchMemory.Interval"/>, since everything they return is cached locally.
    /// </summary>
    public async Task<IReadOnlyList<Food>> SearchFoodsAsync(Guid userId, string query, CancellationToken ct, bool cacheOnlyIfGoodMatch = true)
    {
        query = query.Trim();
        if (query.Length < 2) return [];

        var (cached, effective) = await SearchCacheAsync(userId, query, ct);
        double Best() => cached.Count == 0 ? 0 : cached.Max(f => Match(effective, f));
        // Only reference tables and the user's own foods count: a branded USDA product matching "coca cola"
        // shouldn't stop the search for the products sold in Brazil and Europe.
        var goodLocal = cached.Any(f => (IsReferenceFood(f) && (FoodMatcher.NamedAfter(effective, f.Name) || f.AlternateName is { } alt && FoodMatcher.NamedAfter(effective, alt))
                                          || f.CreatedByUserId == userId) && Match(effective, f) >= 0.99);
        // Plenty of local products matching every word (e.g. from the Open Food Facts import) also answer it.
        goodLocal |= cached.Count(f => Match(effective, f) >= 0.99) >= 5;
        var key = FoodMatcher.Fold(query);
        var searchedRecently = recent.WasSearchedSince(key, clock.GetUtcNow() - ExternalFoodSearchMemory.Interval);

        if (!(cacheOnlyIfGoodMatch && goodLocal) && !searchedRecently)
        {
            var anyFailed = false;
            foreach (var provider in providers)
            {
                if (provider.IsFallback && Best() >= 0.6) continue;
                try
                {
                    foreach (var ext in await provider.SearchAsync(query, 25, ct)) await UpsertAsync(ext, ct);
                    await db.SaveChangesAsync(ct);
                    (cached, effective) = await SearchCacheAsync(userId, query, ct);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    anyFailed = ExternalSourceUnavailable = true;
                    log.LogWarning(ex, "Food source {Source} unavailable; continuing with other sources.", provider.SourceCode);
                }
            }

            if (!anyFailed) recent.Remember(key, clock.GetUtcNow());
        }

        var ranking = FoodMatcher.ExpandAliases(effective);
        // When the search names no preparation, list the cooked version of a food before its raw one
        // ("Arroz, tipo 1, cozido" before "…, cru"): that is what people eat. Foods only sold raw keep their place.
        var preparationNamed = FoodMatcher.PreparationOf(effective).Count > 0;
        var cookedBases = preparationNamed ? [] : cached
            .Where(f => FoodMatcher.PreparationOf(f.Name) is var p && p.Count > 0 && !p.Contains("raw"))
            .Select(f => FoodMatcher.BaseName(f.Name)).ToHashSet();
        double RawPenalty(Food f) =>
            cookedBases.Count > 0 && FoodMatcher.PreparationOf(f.Name).Contains("raw") && cookedBases.Contains(FoodMatcher.BaseName(f.Name)) ? 0.03 : 0;
        return cached
            .Select(f => (f, rank: Rank(ranking, f) is var r && r > 0 ? r - RawPenalty(f) : 0))
            .Where(x => x.rank > 0)
            .OrderByDescending(x => x.f.CreatedByUserId == userId)
            .ThenByDescending(x => x.rank).ThenBy(x => x.f.Name.Length)
            .Take(30).Select(x => x.f).ToList();
    }

    /// <summary>Generic foods from a composition table (Ciqual, TACO, USDA Foundation/SR Legacy/FNDDS), not products.</summary>
    private static bool IsReferenceFood(Food f) =>
        f.SourceDataType is "Ciqual" or "TACO" or "Foundation" or "SR Legacy" or "Survey (FNDDS)";

    /// <summary>Best token match on the food's name or its alternate-language name.</summary>
    public static double Match(string query, Food f) =>
        Math.Max(FoodMatcher.Score(query, f.Name, f.Brand), f.AlternateName is { } alt ? FoodMatcher.Score(query, alt, f.Brand) : 0);

    /// <summary>Search order for one food: <see cref="FoodMatcher.Rank"/> on its name or alternate name. Unverified
    /// products (Open Food Facts) rank below the official tables unless the search names their brand.</summary>
    private static double Rank(string query, Food f)
    {
        var brandNamed = FoodMatcher.NamesBrand(query, f.Brand);
        var rank = Math.Max(FoodMatcher.Rank(query, f.Name, f.Brand, f.SourceDataType, brandNamed),
            f.AlternateName is { } alt ? FoodMatcher.Rank(query, alt, f.Brand, f.SourceDataType, brandNamed) : 0);
        return rank > 0 && !brandNamed && f.Source?.IsVerified != true && f.CreatedByUserId is null ? rank - 0.08 : rank;
    }

    public async Task<IReadOnlyList<FoodResponse>> SearchAsync(Guid userId, string query, CancellationToken ct, string language = "en") =>
        (await SearchFoodsAsync(userId, query, ct)).Select(f => ToResponse(f, language)).ToList();

    /// <summary>
    /// Local candidates, compared on <c>nutrition.food_search_text</c> (lower case, no accents) with stemmed
    /// words, so "feijao" finds "Feijão" and "carne moida" finds "moído". Foods containing every word come
    /// first; then foods containing the main word, since tables phrase things differently ("arroz branco" vs
    /// TACO's "Arroz, tipo 1, cozido"). When nothing matches the words as typed, similar-looking foods are
    /// fetched and misspelt words are corrected against them ("frnago" → "frango"). Returns the candidates and
    /// the query to rank them with (corrected when needed).
    /// </summary>
    private async Task<(List<Food> Foods, string Query)> SearchCacheAsync(Guid userId, string query, CancellationToken ct, bool correctTypos = true)
    {
        var patterns = FoodMatcher.SearchPatterns(query).Take(5).ToArray();
        if (patterns.Length == 0) return ([], query);
        var first = patterns[0];
        var folded = FoodMatcher.Fold(query);

        var ids = await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM (
              (SELECT "Id", 0 AS tier FROM nutrition.foods
               WHERE ("CreatedByUserId" IS NULL OR "CreatedByUserId" = {userId})
                 AND nutrition.food_search_text("Name", "AlternateName", "Brand") LIKE ALL ({patterns})
               LIMIT 150)
              UNION ALL
              (SELECT "Id", 1 AS tier FROM nutrition.foods
               WHERE ("CreatedByUserId" IS NULL OR "CreatedByUserId" = {userId})
                 AND nutrition.food_search_text("Name", "AlternateName", "Brand") LIKE {first}
               ORDER BY public.word_similarity({folded}, nutrition.food_search_text("Name", "AlternateName", "Brand")) DESC
               LIMIT 300)
            ) c
            """).ToListAsync(ct);

        var foods = await LoadAsync(ids.Distinct().ToList(), ct);
        if (!correctTypos) return (foods, query);
        if (foods.Any(f => Match(query, f) >= 0.99))
        {
            // Found, but maybe only by a prefix of a misspelt word ("bananna" starts with "banan").
            var fixedQuery = FoodMatcher.CorrectTypos(query, foods.SelectMany(f => new[] { f.Name, f.AlternateName ?? "" }));
            return (foods, fixedQuery);
        }

        // Nothing contains every word as typed: look for similar spellings.
        var similarIds = await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM nutrition.foods
            WHERE ("CreatedByUserId" IS NULL OR "CreatedByUserId" = {userId})
              AND public.word_similarity({folded}, nutrition.food_search_text("Name", "AlternateName", "Brand")) >= 0.35
            ORDER BY public.word_similarity({folded}, nutrition.food_search_text("Name", "AlternateName", "Brand")) DESC
            LIMIT 80
            """).ToListAsync(ct);
        var similar = await LoadAsync(similarIds.Except(foods.Select(f => f.Id)).ToList(), ct);
        var corrected = FoodMatcher.CorrectTypos(query, similar.Concat(foods).SelectMany(f => new[] { f.Name, f.AlternateName ?? "" }));
        if (corrected == query) return (foods.Concat(similar).ToList(), query);

        // Search again with the corrected words, so foods the similarity query missed are found too.
        var (again, _) = await SearchCacheAsync(userId, corrected, ct, correctTypos: false);
        return (again.Concat(similar).DistinctBy(f => f.Id).ToList(), corrected);
    }

    private async Task<List<Food>> LoadAsync(List<Guid> ids, CancellationToken ct) =>
        ids.Count == 0 ? [] : await Foods.AsNoTracking().AsSplitQuery().Where(f => ids.Contains(f.Id)).ToListAsync(ct);

    /// <summary>Food with its standard portions, fetched from the source the first time.</summary>
    public async Task<Food> GetFoodAsync(Guid userId, Guid foodId, CancellationToken ct)
    {
        var food = await Foods.SingleOrDefaultAsync(f => f.Id == foodId && (f.CreatedByUserId == null || f.CreatedByUserId == userId), ct)
                   ?? throw new ApiException(404, "food_not_found");
        if (food.PortionsRetrievedAt is null && providers.FirstOrDefault(p => p.SourceCode == food.Source?.Code) is { } provider)
        {
            try
            {
                foreach (var p in await provider.GetPortionsAsync(food.SourceFoodId, ct))
                {
                    if (food.Portions.All(x => !x.Description.Equals(p.Description, StringComparison.OrdinalIgnoreCase)))
                        food.Portions.Add(new FoodPortion { Description = p.Description, AmountInBaseUnit = p.AmountInBaseUnit });
                }

                food.PortionsRetrievedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                ExternalSourceUnavailable = true;
                log.LogWarning(ex, "Could not load portions for food {FoodId}.", food.Id);
            }
        }

        return food;
    }

    public async Task<FoodResponse?> LookupBarcodeAsync(string barcode, CancellationToken ct)
    {
        var digits = new string(barcode.Where(char.IsDigit).ToArray());
        var significant = digits.TrimStart('0'); // UPC-A and EAN-13 differ only by leading zeros
        if (digits.Length is < 8 or > 14 || significant.Length == 0) throw new ApiException(400, "invalid_barcode");
        var cached = (await Foods.Where(f => f.Barcode != null && f.Barcode.EndsWith(significant)).ToListAsync(ct))
            .FirstOrDefault(f => f.Barcode!.TrimStart('0') == significant);
        if (cached is not null) return ToResponse(cached);
        ExternalFood? ext = null;
        foreach (var provider in providers.OrderBy(p => p.IsFallback))
        {
            try
            {
                ext = await provider.LookupBarcodeAsync(digits, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                ExternalSourceUnavailable = true;
                log.LogWarning(ex, "Barcode lookup failed at {Source}.", provider.SourceCode);
            }

            if (ext is not null) break;
        }

        if (ext is null) return null;
        var food = await UpsertAsync(ext, ct);
        await db.SaveChangesAsync(ct);
        return ToResponse(await Foods.SingleAsync(f => f.Id == food.Id, ct));
    }

    public async Task<FoodResponse> CreateUserFoodAsync(Guid userId, CreateFoodRequest r, CancellationToken ct)
    {
        var food = new Food
        {
            FoodSourceId = FoodSources.UserId,
            SourceFoodId = Guid.NewGuid().ToString("N"),
            Name = r.Name.Trim(),
            Brand = string.IsNullOrWhiteSpace(r.Brand) ? null : r.Brand.Trim(),
            BaseUnit = r.BaseUnit,
            ServingSizeGrams = r.ServingSize,
            ServingDescription = r.ServingDescription,
            CreatedByUserId = userId,
            RetrievedAt = clock.GetUtcNow(),
            PortionsRetrievedAt = clock.GetUtcNow(),
            Nutrients =
            [
                new() { Nutrient = NutrientKind.EnergyKcal, AmountPer100g = r.EnergyKcalPer100g },
                new() { Nutrient = NutrientKind.Protein, AmountPer100g = r.ProteinPer100g },
                new() { Nutrient = NutrientKind.Carbohydrate, AmountPer100g = r.CarbohydratePer100g },
                new() { Nutrient = NutrientKind.Fat, AmountPer100g = r.FatPer100g },
                new() { Nutrient = NutrientKind.Fibre, AmountPer100g = r.FibrePer100g },
            ],
            Portions = r.ServingSize is { } s ? [new FoodPortion { Description = r.ServingDescription ?? "1 serving", AmountInBaseUnit = s }] : [],
        };
        db.Foods.Add(food);
        await db.SaveChangesAsync(ct);
        return ToResponse(await Foods.SingleAsync(f => f.Id == food.Id, ct));
    }

    private async Task<Food> UpsertAsync(ExternalFood ext, CancellationToken ct)
    {
        var sourceId = FoodSources.IdFor(ext.SourceCode);
        var food = db.Foods.Local.SingleOrDefault(f => f.FoodSourceId == sourceId && f.SourceFoodId == ext.SourceFoodId)
                   ?? await db.Foods.Include(f => f.Nutrients).Include(f => f.Portions)
                       .SingleOrDefaultAsync(f => f.FoodSourceId == sourceId && f.SourceFoodId == ext.SourceFoodId, ct);
        if (food is null)
        {
            food = new Food { FoodSourceId = sourceId, SourceFoodId = ext.SourceFoodId, Name = ext.Name };
            db.Foods.Add(food);
        }

        food.Name = ext.Name.Length <= 300 ? ext.Name : ext.Name[..300];
        food.AlternateName = ext.AlternateName is { } alt ? (alt.Length <= 300 ? alt : alt[..300]) : null;
        food.Brand = ext.Brand is { } b && b.Length > 200 ? b[..200] : ext.Brand;
        food.SourceDataType = ext.DataType;
        food.BaseUnit = ext.BaseUnit;
        food.Barcode = ext.Barcode;
        food.ServingSizeGrams = ext.ServingSize;
        food.ServingDescription = ext.ServingDescription;
        food.RetrievedAt = clock.GetUtcNow();
        foreach (var (kind, amount) in ext.NutrientsPer100)
        {
            var n = food.Nutrients.SingleOrDefault(x => x.Nutrient == kind);
            if (n is null) food.Nutrients.Add(new FoodNutrient { Nutrient = kind, AmountPer100g = amount });
            else n.AmountPer100g = amount;
        }

        foreach (var p in ext.Portions)
        {
            if (food.Portions.All(x => !x.Description.Equals(p.Description, StringComparison.OrdinalIgnoreCase)))
                food.Portions.Add(new FoodPortion { Description = p.Description, AmountInBaseUnit = p.AmountInBaseUnit });
        }

        return food;
    }

    public static double? Nutrient(Food f, NutrientKind k) => f.Nutrients.SingleOrDefault(n => n.Nutrient == k)?.AmountPer100g;

    /// <summary>
    /// The database's own portions (smallest first), then household measures (spoons, ladles, units) for foods we
    /// recognise, so people without a kitchen scale can log what they ate. One of them is marked as the default.
    /// </summary>
    public static IReadOnlyList<PortionResponse> PortionsFor(Food f, string language)
    {
        var stored = f.Portions.OrderBy(p => p.AmountInBaseUnit).Select((p, i) => new PortionResponse(p.Id, p.Description, p.AmountInBaseUnit, false, i == 0));
        var household = HouseholdMeasures.For(f.Name, f.AlternateName, f.BaseUnit)
            // Not a second "glass" next to the food's own "1 glass (300 ml)".
            .Where(m => !f.Portions.Any(p => p.Description.Contains(HouseholdMeasures.Name(m.Measure, language), StringComparison.OrdinalIgnoreCase)))
            .Select(m => new PortionResponse(HouseholdMeasures.Id(f.Id, m.Measure), HouseholdMeasures.Name(m.Measure, language), m.Amount, true,
                m.IsDefault && f.Portions.Count == 0));
        return [.. stored, .. household];
    }

    public static FoodResponse ToResponse(Food f) => ToResponse(f, "en");

    public static FoodResponse ToResponse(Food f, string language) => new(
        f.Id, f.Name, f.AlternateName, f.Brand, f.Source?.Name ?? "", f.Source?.Code ?? "", f.Source?.IsVerified == true, f.Source?.Attribution,
        f.BaseUnit, f.Barcode, f.ServingSizeGrams, f.ServingDescription,
        new NutrientsPer100g(Nutrient(f, NutrientKind.EnergyKcal), Nutrient(f, NutrientKind.Protein), Nutrient(f, NutrientKind.Carbohydrate),
            Nutrient(f, NutrientKind.Fat), Nutrient(f, NutrientKind.Fibre)),
        PortionsFor(f, language));
}

/// <summary>The single save path for meals: manual search, text and photo logging all end here.</summary>
public sealed class MealService(LumaDbContext db, FoodService foods, IPhotoStore photos, IAuditLog audit, TimeProvider clock)
{
    public async Task<SaveMealResponse> AddAsync(Guid userId, CreateMealRequest r, CancellationToken ct, string language = "en")
    {
        if (r.IdempotencyKey is { } key && await ReplayAsync(userId, key, ct) is { } replay) return replay;

        var built = new List<MealItem>();
        foreach (var item in r.Items) built.Add(await BuildItemAsync(userId, item, language, ct));

        MealPhoto? photo = null;
        if (r.PhotoId is { } photoId)
        {
            photo = await db.MealPhotos.SingleOrDefaultAsync(p => p.Id == photoId && p.UserId == userId, ct)
                    ?? throw new ApiException(404, "photo_not_found");
        }

        return await SaveItemsAsync(userId, r.Date, r.MealType, built, r.IdempotencyKey, "meal.items_added", photo, ct);
    }

    /// <summary>Adds already-built items (e.g. copies of earlier items) to the user's meal, with the same idempotency as <see cref="AddAsync"/>.</summary>
    public async Task<SaveMealResponse> AddCopiesAsync(Guid userId, DateOnly date, MealType type, IReadOnlyList<MealItem> copies, string? idempotencyKey,
        string auditAction, CancellationToken ct)
    {
        if (idempotencyKey is { } key && await ReplayAsync(userId, key, ct) is { } replay) return replay;
        return await SaveItemsAsync(userId, date, type, copies, idempotencyKey, auditAction, null, ct);
    }

    private async Task<SaveMealResponse> SaveItemsAsync(Guid userId, DateOnly date, MealType type, IReadOnlyList<MealItem> items, string? idempotencyKey,
        string auditAction, MealPhoto? photo, CancellationToken ct)
    {
        try
        {
            return await SaveItemsOnceAsync(userId, date, type, items, idempotencyKey, auditAction, photo, ct);
        }
        catch (DbUpdateException)
        {
            // Nothing from this attempt was saved. Either a request with the same key won (replay its result), or another
            // save created this meal at the same moment (e.g. two devices adding to an empty breakfast): add to that meal.
            db.ChangeTracker.Clear();
            if (idempotencyKey is { } key && await ReplayAsync(userId, key, ct) is { } replay) return replay;
            var reloadedPhoto = photo is null ? null : await db.MealPhotos.SingleAsync(p => p.Id == photo.Id && p.UserId == userId, ct);
            try
            {
                return await SaveItemsOnceAsync(userId, date, type, items, idempotencyKey, auditAction, reloadedPhoto, ct);
            }
            catch (DbUpdateException) when (idempotencyKey is { } k2)
            {
                db.ChangeTracker.Clear();
                return await ReplayAsync(userId, k2, ct) ?? throw new ApiException(409, "duplicate_submission");
            }
        }
    }

    private async Task<SaveMealResponse> SaveItemsOnceAsync(Guid userId, DateOnly date, MealType type, IReadOnlyList<MealItem> items, string? idempotencyKey,
        string auditAction, MealPhoto? photo, CancellationToken ct)
    {
        var meal = await db.Meals.Include(m => m.Items).SingleOrDefaultAsync(m => m.UserId == userId && m.Date == date && m.Type == type, ct);
        if (meal is null)
        {
            meal = new Meal { UserId = userId, Date = date, Type = type };
            db.Meals.Add(meal);
        }

        var now = clock.GetUtcNow();
        for (var i = 0; i < items.Count; i++)
        {
            items[i].CreatedAt = now.AddTicks(i * 10); // 1 µs apart (database precision), so items keep the order they were added in
            meal.Items.Add(items[i]);
        }

        if (photo is not null)
        {
            photo.MealId = meal.Id;
            await DeleteImageAsync(photo, ct); // keep data minimal: the image isn't needed once the meal is confirmed
        }

        var response = new SaveMealResponse(ToResponse(meal), items.Select(i => i.Id).ToList(), false);
        if (idempotencyKey is { } k)
        {
            db.MealSubmissions.Add(new MealSubmission { UserId = userId, IdempotencyKey = k, MealId = meal.Id, ResponseJson = Json.Serialize(response) });
        }

        audit.Record(userId, auditAction, nameof(Meal), meal.Id);
        await db.SaveChangesAsync(ct);
        return response;
    }

    private async Task<SaveMealResponse?> ReplayAsync(Guid userId, string key, CancellationToken ct)
    {
        var existing = await db.MealSubmissions.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId && s.IdempotencyKey == key, ct);
        return existing is null ? null : Json.Deserialize<SaveMealResponse>(existing.ResponseJson) with { Replayed = true };
    }

    public async Task DeleteImageAsync(MealPhoto photo, CancellationToken ct)
    {
        if (photo.StorageKey is { } storageKey) await photos.DeleteAsync(storageKey, ct);
        photo.StorageKey = null;
        photo.ImageDeletedAt ??= clock.GetUtcNow();
    }

    public async Task<MealItemResponse> UpdateItemAsync(Guid userId, Guid itemId, UpdateMealItemRequest r, CancellationToken ct, string language = "en")
    {
        var item = await FindItemAsync(userId, itemId, ct);
        if (r.Quantity is not null || r.Grams is not null || r.PortionId is not null)
        {
            var food = item.FoodId is { } id ? await db.Foods.Include(f => f.Nutrients).Include(f => f.Portions).SingleOrDefaultAsync(f => f.Id == id, ct) : null;
            if (food is not null && !item.IsUserCorrected && r.CorrectedValues is null && r.PortionId is null && r.Grams is null
                && (r.Unit ?? item.QuantityUnit) == QuantityUnit.Portion && item.QuantityUnit == QuantityUnit.Portion && r.Quantity is { } count && item.Quantity > 0)
            {
                // "3 instead of 2 tablespoons": same measure, so keep its weight and description.
                ApplyFromFood(item, food, Math.Round(item.Grams / item.Quantity * count, 2));
                item.Quantity = count;
            }
            else if (food is not null && !item.IsUserCorrected && r.CorrectedValues is null)
            {
                var (baseAmount, quantity, unit, portion) = ResolveAmount(food, r.Quantity, r.Unit ?? item.QuantityUnit, r.PortionId, r.Grams, language);
                ApplyFromFood(item, food, baseAmount);
                (item.Quantity, item.QuantityUnit, item.PortionDescription) = (quantity, unit, portion);
            }
            else
            {
                // Corrected or custom values: scale proportionally from the existing portion.
                var newBase = r.Grams ?? (r.Quantity is { } q && item.Quantity > 0 ? item.Grams * q / item.Quantity : item.Grams);
                var factor = newBase / item.Grams;
                Apply(item, new PortionNutrients(item.Calories * factor, item.ProteinGrams * factor, item.CarbohydrateGrams * factor,
                    item.FatGrams * factor, item.FibreGrams * factor));
                var oldGrams = item.Grams;
                item.Grams = Math.Round(newBase, 2);
                // Keep the quantity in the item's own unit: "2 portions" edited to 300 g becomes 3 portions, not "300 portions".
                item.Quantity = r.Quantity ?? (item.QuantityUnit is QuantityUnit.Gram or QuantityUnit.Millilitre || oldGrams <= 0
                    ? item.Grams
                    : Math.Round(item.Quantity * item.Grams / oldGrams, 2));
            }

            item.PortionIsEstimate = false;
        }

        if (r.CorrectedValues is { } v)
        {
            Apply(item, v);
            item.IsUserCorrected = true;
        }

        await db.SaveChangesAsync(ct);
        return ToResponse(item);
    }

    public async Task DeleteItemAsync(Guid userId, Guid itemId, CancellationToken ct)
    {
        db.MealItems.Remove(await FindItemAsync(userId, itemId, ct));
        await db.SaveChangesAsync(ct);
    }

    public async Task<DailyMealsResponse> DailyAsync(Guid userId, DateOnly date, CancellationToken ct)
    {
        var meals = await db.Meals.AsNoTracking().Include(m => m.Items)
            .Where(m => m.UserId == userId && m.Date == date).ToListAsync(ct);
        var complete = await db.DiaryDays.AnyAsync(d => d.UserId == userId && d.Date == date && d.MarkedComplete, ct);
        var ordered = meals.Where(m => m.Items.Count > 0).OrderBy(m => m.Type).Select(ToResponse).ToList();
        return new DailyMealsResponse(date, ordered, NutritionTotals.Sum(meals.SelectMany(m => m.Items)), complete);
    }

    public async Task<IReadOnlyList<DailySummary>> HistoryAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber > 366) throw new ApiException(400, "invalid_date_range");
        var meals = await db.Meals.AsNoTracking().Include(m => m.Items)
            .Where(m => m.UserId == userId && m.Date >= from && m.Date <= to).ToListAsync(ct);
        var complete = await db.DiaryDays.Where(d => d.UserId == userId && d.Date >= from && d.Date <= to && d.MarkedComplete)
            .Select(d => d.Date).ToListAsync(ct);
        return meals.GroupBy(m => m.Date).OrderBy(g => g.Key)
            .Select(g => new DailySummary(g.Key, NutritionTotals.Sum(g.SelectMany(m => m.Items)), g.Count(m => m.Items.Count > 0), complete.Contains(g.Key)))
            .ToList();
    }

    public async Task SetDayCompleteAsync(Guid userId, DateOnly date, bool complete, CancellationToken ct)
    {
        var day = await db.DiaryDays.SingleOrDefaultAsync(d => d.UserId == userId && d.Date == date, ct);
        if (day is null) db.DiaryDays.Add(new DiaryDayStatus { UserId = userId, Date = date, MarkedComplete = complete });
        else day.MarkedComplete = complete;
        await db.SaveChangesAsync(ct);
    }

    private async Task<MealItem> BuildItemAsync(Guid userId, MealItemRequest r, string language, CancellationToken ct)
    {
        if (r.FoodId is not { } foodId) throw new ApiException(400, "food_id_required");
        var food = await foods.GetFoodAsync(userId, foodId, ct);
        var (baseAmount, quantity, unit, portion) = ResolveAmount(food, r.Quantity, r.Unit, r.PortionId, r.Grams, language);

        var item = new MealItem
        {
            FoodId = food.Id,
            FoodName = food.Brand is { } b ? $"{food.Name} ({b})" : food.Name,
            Source = food.Source?.Name ?? "",
            IsVerifiedSource = food.Source?.IsVerified == true,
            Quantity = quantity,
            QuantityUnit = unit,
            PortionDescription = portion,
            BaseUnit = food.BaseUnit,
            EntryMethod = r.EntryMethod,
            CookingMethod = r.CookingMethod,
            PortionIsEstimate = r.PortionIsEstimate,
        };
        ApplyFromFood(item, food, baseAmount);
        if (r.CorrectedValues is { } v)
        {
            Apply(item, v);
            item.IsUserCorrected = true;
        }

        return item;
    }

    /// <summary>Resolves the requested amount to the food's base unit via the pure <see cref="PortionCalculator"/>.</summary>
    private static (double BaseAmount, double Quantity, QuantityUnit Unit, string? Portion) ResolveAmount(
        Food food, double? quantity, QuantityUnit? unit, Guid? portionId, double? legacyGrams, string language)
    {
        if (quantity is null && legacyGrams is { } g)
        {
            var legacyUnit = food.BaseUnit == BaseUnit.Millilitre ? QuantityUnit.Millilitre : QuantityUnit.Gram;
            return (g, g, legacyUnit, null);
        }

        if (quantity is not { } q) throw new ApiException(400, "quantity_required");
        var u = unit ?? (food.BaseUnit == BaseUnit.Millilitre ? QuantityUnit.Millilitre : QuantityUnit.Gram);
        var portion = portionId is { } pid ? FoodService.PortionsFor(food, language).FirstOrDefault(p => p.Id == pid) : null;
        if (portionId is not null && portion is null) throw new ApiException(400, "portion_not_found");
        var option = portion is null ? null : new PortionOption(portion.Id, portion.Description, portion.AmountInBaseUnit);
        var result = PortionCalculator.ToBaseAmount(food.BaseUnit, q, u, option);
        if (result.BaseAmount is not { } baseAmount) throw new ApiException(400, result.Error ?? "invalid_quantity");
        if (baseAmount > 5000) throw new ApiException(400, "quantity_too_large");
        return (Math.Round(baseAmount, 2), q, u, portion?.Description);
    }

    private static void ApplyFromFood(MealItem item, Food food, double baseAmount)
    {
        item.Grams = baseAmount;
        item.Calories = PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.EnergyKcal), baseAmount);
        item.ProteinGrams = PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Protein), baseAmount);
        item.CarbohydrateGrams = PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Carbohydrate), baseAmount);
        item.FatGrams = PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Fat), baseAmount);
        item.FibreGrams = PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Fibre), baseAmount);
    }

    private async Task<MealItem> FindItemAsync(Guid userId, Guid itemId, CancellationToken ct) =>
        await db.MealItems.Where(i => i.Id == itemId && db.Meals.Any(m => m.Id == i.MealId && m.UserId == userId)).SingleOrDefaultAsync(ct)
        ?? throw new ApiException(404, "meal_item_not_found");

    private static void Apply(MealItem item, PortionNutrients v)
    {
        item.Calories = Math.Round(v.Calories, 2);
        item.ProteinGrams = Math.Round(v.ProteinGrams, 2);
        item.CarbohydrateGrams = Math.Round(v.CarbohydrateGrams, 2);
        item.FatGrams = Math.Round(v.FatGrams, 2);
        item.FibreGrams = Math.Round(v.FibreGrams, 2);
    }

    public static MealItemResponse ToResponse(MealItem i) => new(i.Id, i.FoodId, i.FoodName, i.Source, i.IsVerifiedSource, i.Quantity, i.QuantityUnit,
        i.PortionDescription, i.Grams, i.BaseUnit, i.Calories, i.ProteinGrams, i.CarbohydrateGrams, i.FatGrams, i.FibreGrams, i.IsUserCorrected,
        i.EntryMethod, i.PortionIsEstimate, i.CookingMethod);

    public static MealResponse ToResponse(Meal m) => new(m.Id, m.Date, m.Type, m.Items.OrderBy(i => i.CreatedAt).Select(ToResponse).ToList(), NutritionTotals.Sum(m.Items));
}

/// <summary>Queries recently sent to the external food sources (a singleton). Their results are cached in the
/// database, so asking again within <see cref="Interval"/> would only spend the sources' rate limits.</summary>
public sealed class ExternalFoodSearchMemory
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> searches = new();

    public bool WasSearchedSince(string query, DateTimeOffset since) => searches.TryGetValue(query, out var at) && at >= since;

    public void Remember(string query, DateTimeOffset at)
    {
        if (searches.Count > 5000) searches.Clear();
        searches[query] = at;
    }

    public void Clear() => searches.Clear();
}

using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Data;
using Luma.Nutrition.FoodLogging;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

/// <summary>A food the user logs often, with the portion they used last time.</summary>
public sealed record RecentFoodResponse(
    Guid ItemId, Guid? FoodId, string FoodName, string Source, bool IsVerifiedSource, double Quantity, QuantityUnit Unit,
    string? PortionDescription, double Grams, BaseUnit BaseUnit, double Calories, int TimesLogged, DateOnly LastLoggedOn);

public sealed record RepeatItemsRequest
{
    public required DateOnly Date { get; init; }
    public required MealType MealType { get; init; }

    /// <summary>Earlier meal items to add again (e.g. a recent food, or every item of yesterday's breakfast).</summary>
    [MinLength(1), MaxLength(30)] public required List<Guid> ItemIds { get; init; }

    [StringLength(64, MinimumLength = 8)] public string? IdempotencyKey { get; init; }
}

public sealed record CreateFavouriteRequest
{
    [Required, StringLength(100, MinimumLength = 1)] public required string Name { get; init; }
    [MinLength(1), MaxLength(30)] public required List<Guid> ItemIds { get; init; }
}

public sealed record LogFavouriteRequest
{
    public required DateOnly Date { get; init; }
    public required MealType MealType { get; init; }
    [StringLength(64, MinimumLength = 8)] public string? IdempotencyKey { get; init; }
}

public sealed record FavouriteItemResponse(string FoodName, double Quantity, QuantityUnit Unit, string? PortionDescription, double Grams, BaseUnit BaseUnit, double Calories);

public sealed record FavouriteResponse(Guid Id, string Name, IReadOnlyList<FavouriteItemResponse> Items, NutritionTotals Totals);

/// <summary>
/// Logging without searching: recent foods, adding earlier items again, and favourite meals. Copies keep the values
/// exactly as they were logged (including the user's own corrections); no AI and no database lookups are involved.
/// </summary>
public sealed class QuickLoggingService(LumaDbContext db, MealService meals, IAuditLog audit, TimeProvider clock)
{
    public const int RecentDays = 60;
    public const int MaxFavourites = 50;

    public async Task<IReadOnlyList<RecentFoodResponse>> RecentFoodsAsync(Guid userId, int limit, CancellationToken ct)
    {
        var since = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-RecentDays);
        var items = await db.MealItems.AsNoTracking()
            .Join(db.Meals.Where(m => m.UserId == userId && m.Date >= since), i => i.MealId, m => m.Id, (i, m) => new { Item = i, m.Date })
            .ToListAsync(ct);

        return items
            .GroupBy(x => x.Item.FoodId?.ToString() ?? "name:" + x.Item.FoodName.Trim().ToLowerInvariant())
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.Date).ThenByDescending(x => x.Item.CreatedAt).First();
                var i = latest.Item;
                return new RecentFoodResponse(i.Id, i.FoodId, i.FoodName, i.Source, i.IsVerifiedSource, i.Quantity, i.QuantityUnit,
                    i.PortionDescription, i.Grams, i.BaseUnit, Math.Round(i.Calories), g.Count(), latest.Date);
            })
            .OrderByDescending(r => r.TimesLogged).ThenByDescending(r => r.LastLoggedOn).ThenBy(r => r.FoodName)
            .Take(Math.Clamp(limit, 1, 50))
            .ToList();
    }

    public async Task<SaveMealResponse> RepeatAsync(Guid userId, RepeatItemsRequest r, CancellationToken ct)
    {
        var ids = r.ItemIds.Distinct().ToList();
        var originals = await db.MealItems.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && db.Meals.Any(m => m.Id == i.MealId && m.UserId == userId))
            .ToListAsync(ct);
        if (originals.Count != ids.Count) throw new ApiException(404, "meal_item_not_found");

        // Keep the order the client sent (the order shown on screen).
        var copies = ids.Select(id => Copy(originals.Single(o => o.Id == id))).ToList();
        return await meals.AddCopiesAsync(userId, r.Date, r.MealType, copies, r.IdempotencyKey, "meal.items_repeated", ct);
    }

    public async Task<IReadOnlyList<FavouriteResponse>> FavouritesAsync(Guid userId, CancellationToken ct) =>
        (await db.FavouriteMeals.AsNoTracking().Include(f => f.Items).Where(f => f.UserId == userId).ToListAsync(ct))
        .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(ToResponse)
        .ToList();

    public async Task<FavouriteResponse> CreateFavouriteAsync(Guid userId, CreateFavouriteRequest r, CancellationToken ct)
    {
        if (await db.FavouriteMeals.CountAsync(f => f.UserId == userId, ct) >= MaxFavourites) throw new ApiException(409, "too_many_favourites");

        var ids = r.ItemIds.Distinct().ToList();
        var items = await db.MealItems.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && db.Meals.Any(m => m.Id == i.MealId && m.UserId == userId))
            .ToListAsync(ct);
        if (items.Count != ids.Count) throw new ApiException(404, "meal_item_not_found");

        var favourite = new FavouriteMeal
        {
            UserId = userId,
            Name = r.Name.Trim(),
            Items = ids.Select((id, position) =>
            {
                var i = items.Single(x => x.Id == id);
                return new FavouriteMealItem
                {
                    Position = position, FoodId = i.FoodId, FoodName = i.FoodName, Source = i.Source, IsVerifiedSource = i.IsVerifiedSource,
                    Quantity = i.Quantity, QuantityUnit = i.QuantityUnit, PortionDescription = i.PortionDescription, Grams = i.Grams, BaseUnit = i.BaseUnit,
                    CookingMethod = i.CookingMethod, PortionIsEstimate = i.PortionIsEstimate, Calories = i.Calories, ProteinGrams = i.ProteinGrams,
                    CarbohydrateGrams = i.CarbohydrateGrams, FatGrams = i.FatGrams, FibreGrams = i.FibreGrams, IsUserCorrected = i.IsUserCorrected,
                };
            }).ToList(),
        };
        db.FavouriteMeals.Add(favourite);
        audit.Record(userId, "favourite.created", nameof(FavouriteMeal), favourite.Id);
        await db.SaveChangesAsync(ct);
        return ToResponse(favourite);
    }

    public async Task<SaveMealResponse> LogFavouriteAsync(Guid userId, Guid favouriteId, LogFavouriteRequest r, CancellationToken ct)
    {
        var favourite = await db.FavouriteMeals.AsNoTracking().Include(f => f.Items).SingleOrDefaultAsync(f => f.Id == favouriteId && f.UserId == userId, ct)
                        ?? throw new ApiException(404, "favourite_not_found");
        var copies = favourite.Items.OrderBy(i => i.Position).Select(i => new MealItem
        {
            FoodId = i.FoodId, FoodName = i.FoodName, Source = i.Source, IsVerifiedSource = i.IsVerifiedSource, Quantity = i.Quantity,
            QuantityUnit = i.QuantityUnit, PortionDescription = i.PortionDescription, Grams = i.Grams, BaseUnit = i.BaseUnit,
            EntryMethod = EntryMethod.Repeat, CookingMethod = i.CookingMethod, PortionIsEstimate = i.PortionIsEstimate, Calories = i.Calories,
            ProteinGrams = i.ProteinGrams, CarbohydrateGrams = i.CarbohydrateGrams, FatGrams = i.FatGrams, FibreGrams = i.FibreGrams,
            IsUserCorrected = i.IsUserCorrected,
        }).ToList();
        return await meals.AddCopiesAsync(userId, r.Date, r.MealType, copies, r.IdempotencyKey, "favourite.logged", ct);
    }

    public async Task DeleteFavouriteAsync(Guid userId, Guid favouriteId, CancellationToken ct)
    {
        var deleted = await db.FavouriteMeals.Where(f => f.Id == favouriteId && f.UserId == userId).ExecuteDeleteAsync(ct);
        if (deleted == 0) throw new ApiException(404, "favourite_not_found");
    }

    private static MealItem Copy(MealItem i) => new()
    {
        FoodId = i.FoodId, FoodName = i.FoodName, Source = i.Source, IsVerifiedSource = i.IsVerifiedSource, Quantity = i.Quantity,
        QuantityUnit = i.QuantityUnit, PortionDescription = i.PortionDescription, Grams = i.Grams, BaseUnit = i.BaseUnit,
        EntryMethod = EntryMethod.Repeat, CookingMethod = i.CookingMethod, PortionIsEstimate = i.PortionIsEstimate, Calories = i.Calories,
        ProteinGrams = i.ProteinGrams, CarbohydrateGrams = i.CarbohydrateGrams, FatGrams = i.FatGrams, FibreGrams = i.FibreGrams,
        IsUserCorrected = i.IsUserCorrected,
    };

    private static FavouriteResponse ToResponse(FavouriteMeal f)
    {
        var items = f.Items.OrderBy(i => i.Position).ToList();
        return new FavouriteResponse(f.Id, f.Name,
            items.Select(i => new FavouriteItemResponse(i.FoodName, i.Quantity, i.QuantityUnit, i.PortionDescription, i.Grams, i.BaseUnit, Math.Round(i.Calories))).ToList(),
            NutritionTotals.Sum(items.Select(i => new NutritionTotals(i.Calories, i.ProteinGrams, i.CarbohydrateGrams, i.FatGrams, i.FibreGrams))));
    }
}

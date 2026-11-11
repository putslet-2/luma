using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Foods;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

public sealed record NutrientsPer100g(double? EnergyKcal, double? Protein, double? Carbohydrate, double? Fat, double? Fibre);

public sealed record FoodResponse(
    Guid Id, string Name, string? Brand, string Source, string SourceFoodId, bool IsVerifiedSource,
    double? ServingSizeGrams, string? ServingDescription, NutrientsPer100g Per100g);

public sealed record CreateFoodRequest(
    [Required, StringLength(200, MinimumLength = 1)] string Name,
    [Range(0, 900)] double EnergyKcalPer100g,
    [Range(0, 100)] double ProteinPer100g,
    [Range(0, 100)] double CarbohydratePer100g,
    [Range(0, 100)] double FatPer100g,
    [Range(0, 100)] double FibrePer100g,
    [Range(1, 2000)] double? ServingSizeGrams);

public sealed record MealItemRequest
{
    public Guid? FoodId { get; init; }
    [Range(0.1, 5000)] public double Grams { get; init; }

    /// <summary>Optional corrected values for this portion (user knows better, e.g. from a label).</summary>
    public PortionNutrients? CorrectedValues { get; init; }
}

public sealed record PortionNutrients(
    [Range(0, 10000)] double Calories, [Range(0, 1000)] double ProteinGrams, [Range(0, 1000)] double CarbohydrateGrams,
    [Range(0, 1000)] double FatGrams, [Range(0, 1000)] double FibreGrams);

public sealed record CreateMealRequest
{
    public required DateOnly Date { get; init; }
    public required MealType MealType { get; init; }
    [MinLength(1)] public required List<MealItemRequest> Items { get; init; }
}

public sealed record UpdateMealItemRequest
{
    [Range(0.1, 5000)] public double? Grams { get; init; }
    public PortionNutrients? CorrectedValues { get; init; }
}

public sealed record MealItemResponse(
    Guid Id, Guid? FoodId, string FoodName, string Source, double Grams, double Calories, double ProteinGrams,
    double CarbohydrateGrams, double FatGrams, double FibreGrams, bool IsUserCorrected);

public sealed record MealResponse(Guid Id, DateOnly Date, MealType MealType, IReadOnlyList<MealItemResponse> Items, NutritionTotals Totals);

public sealed record NutritionTotals(double Calories, double ProteinGrams, double CarbohydrateGrams, double FatGrams, double FibreGrams)
{
    public static readonly NutritionTotals Zero = new(0, 0, 0, 0, 0);

    public static NutritionTotals Sum(IEnumerable<MealItem> items)
    {
        var list = items.ToList();
        return new(Math.Round(list.Sum(i => i.Calories), 1), Math.Round(list.Sum(i => i.ProteinGrams), 1),
            Math.Round(list.Sum(i => i.CarbohydrateGrams), 1), Math.Round(list.Sum(i => i.FatGrams), 1), Math.Round(list.Sum(i => i.FibreGrams), 1));
    }
}

public sealed record DailyMealsResponse(DateOnly Date, IReadOnlyList<MealResponse> Meals, NutritionTotals Totals, bool MarkedComplete);

public sealed record DailySummary(DateOnly Date, NutritionTotals Totals, int MealsLogged, bool MarkedComplete);

public sealed class FoodService(LumaDbContext db, IFoodDataProvider provider, TimeProvider clock, ILogger<FoodService> log)
{
    public async Task<IReadOnlyList<FoodResponse>> SearchAsync(Guid userId, string query, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length < 2) return [];

        try
        {
            foreach (var ext in await provider.SearchAsync(query, 25, ct))
            {
                await UpsertAsync(ext, ct);
            }

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "Food database unavailable; returning cached results.");
        }

        var pattern = "%" + query.Replace("%", "").Replace("_", "") + "%";
        var foods = await db.Foods.AsNoTracking().Include(f => f.Nutrients)
            .Where(f => EF.Functions.ILike(f.Name, pattern) && (f.CreatedByUserId == null || f.CreatedByUserId == userId))
            .OrderBy(f => f.CreatedByUserId == userId ? 0 : 1).ThenBy(f => f.Name.Length).Take(30).ToListAsync(ct);
        return foods.Select(ToResponse).ToList();
    }

    public async Task<FoodResponse> CreateUserFoodAsync(Guid userId, CreateFoodRequest r, CancellationToken ct)
    {
        var food = new Food
        {
            Source = FoodSources.User,
            SourceFoodId = Guid.NewGuid().ToString("N"),
            Name = r.Name.Trim(),
            ServingSizeGrams = r.ServingSizeGrams,
            CreatedByUserId = userId,
            RetrievedAt = clock.GetUtcNow(),
            Nutrients =
            [
                new() { Nutrient = NutrientKind.EnergyKcal, AmountPer100g = r.EnergyKcalPer100g },
                new() { Nutrient = NutrientKind.Protein, AmountPer100g = r.ProteinPer100g },
                new() { Nutrient = NutrientKind.Carbohydrate, AmountPer100g = r.CarbohydratePer100g },
                new() { Nutrient = NutrientKind.Fat, AmountPer100g = r.FatPer100g },
                new() { Nutrient = NutrientKind.Fibre, AmountPer100g = r.FibrePer100g },
            ],
        };
        db.Foods.Add(food);
        await db.SaveChangesAsync(ct);
        return ToResponse(food);
    }

    private async Task UpsertAsync(ExternalFood ext, CancellationToken ct)
    {
        var food = await db.Foods.Include(f => f.Nutrients).SingleOrDefaultAsync(f => f.Source == ext.Source && f.SourceFoodId == ext.SourceFoodId, ct)
                   ?? db.Foods.Local.SingleOrDefault(f => f.Source == ext.Source && f.SourceFoodId == ext.SourceFoodId);
        if (food is null)
        {
            food = new Food { Source = ext.Source, SourceFoodId = ext.SourceFoodId, Name = ext.Name };
            db.Foods.Add(food);
        }

        food.Name = ext.Name;
        food.Brand = ext.Brand;
        food.SourceDataType = ext.DataType;
        food.ServingSizeGrams = ext.ServingSizeGrams;
        food.ServingDescription = ext.ServingDescription;
        food.RetrievedAt = clock.GetUtcNow();
        foreach (var (kind, amount) in ext.NutrientsPer100g)
        {
            var n = food.Nutrients.SingleOrDefault(x => x.Nutrient == kind);
            if (n is null) food.Nutrients.Add(new FoodNutrient { Nutrient = kind, AmountPer100g = amount });
            else n.AmountPer100g = amount;
        }
    }

    public static FoodResponse ToResponse(Food f)
    {
        double? N(NutrientKind k) => f.Nutrients.SingleOrDefault(n => n.Nutrient == k)?.AmountPer100g;
        return new FoodResponse(f.Id, f.Name, f.Brand, f.Source, f.SourceFoodId, f.IsVerifiedSource, f.ServingSizeGrams, f.ServingDescription,
            new NutrientsPer100g(N(NutrientKind.EnergyKcal), N(NutrientKind.Protein), N(NutrientKind.Carbohydrate), N(NutrientKind.Fat), N(NutrientKind.Fibre)));
    }
}

public sealed class MealService(LumaDbContext db, IAuditLog audit)
{
    public async Task<MealResponse> AddAsync(Guid userId, CreateMealRequest r, CancellationToken ct)
    {
        var meal = await db.Meals.Include(m => m.Items).SingleOrDefaultAsync(m => m.UserId == userId && m.Date == r.Date && m.Type == r.MealType, ct);
        if (meal is null)
        {
            meal = new Meal { UserId = userId, Date = r.Date, Type = r.MealType };
            db.Meals.Add(meal);
        }

        foreach (var item in r.Items)
        {
            meal.Items.Add(await BuildItemAsync(userId, item, ct));
        }

        audit.Record(userId, "meal.items_added", nameof(Meal), meal.Id);
        await db.SaveChangesAsync(ct);
        return ToResponse(meal);
    }

    public async Task<MealItemResponse> UpdateItemAsync(Guid userId, Guid itemId, UpdateMealItemRequest r, CancellationToken ct)
    {
        var item = await FindItemAsync(userId, itemId, ct);
        if (r.CorrectedValues is { } v)
        {
            Apply(item, v);
            item.IsUserCorrected = true;
            if (r.Grams is { } g) item.Grams = g;
        }
        else if (r.Grams is { } grams)
        {
            if (!item.IsUserCorrected && item.FoodId is { } foodId &&
                await db.Foods.Include(f => f.Nutrients).SingleOrDefaultAsync(f => f.Id == foodId, ct) is { } food)
            {
                Scale(item, food, grams);
            }
            else
            {
                // Corrected or custom values: scale proportionally from the existing portion.
                var factor = grams / item.Grams;
                Apply(item, new PortionNutrients(item.Calories * factor, item.ProteinGrams * factor, item.CarbohydrateGrams * factor,
                    item.FatGrams * factor, item.FibreGrams * factor));
            }

            item.Grams = grams;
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

    private async Task<MealItem> BuildItemAsync(Guid userId, MealItemRequest r, CancellationToken ct)
    {
        if (r.FoodId is not { } foodId) throw new ApiException(400, "food_id_required");
        var food = await db.Foods.Include(f => f.Nutrients)
                       .SingleOrDefaultAsync(f => f.Id == foodId && (f.CreatedByUserId == null || f.CreatedByUserId == userId), ct)
                   ?? throw new ApiException(404, "food_not_found");

        var item = new MealItem { FoodId = food.Id, FoodName = food.Name, Source = food.Source, Grams = r.Grams };
        Scale(item, food, r.Grams);
        if (r.CorrectedValues is { } v)
        {
            Apply(item, v);
            item.IsUserCorrected = true;
        }

        return item;
    }

    private async Task<MealItem> FindItemAsync(Guid userId, Guid itemId, CancellationToken ct) =>
        await db.MealItems.Where(i => i.Id == itemId && db.Meals.Any(m => m.Id == i.MealId && m.UserId == userId)).SingleOrDefaultAsync(ct)
        ?? throw new ApiException(404, "meal_item_not_found");

    /// <summary>Portion = per-100 g value x grams / 100. A nutrient the database doesn't report counts as 0.</summary>
    private static void Scale(MealItem item, Food food, double grams)
    {
        double V(NutrientKind k) => Math.Round((food.Nutrients.SingleOrDefault(n => n.Nutrient == k)?.AmountPer100g ?? 0) * grams / 100, 2);
        item.Calories = V(NutrientKind.EnergyKcal);
        item.ProteinGrams = V(NutrientKind.Protein);
        item.CarbohydrateGrams = V(NutrientKind.Carbohydrate);
        item.FatGrams = V(NutrientKind.Fat);
        item.FibreGrams = V(NutrientKind.Fibre);
    }

    private static void Apply(MealItem item, PortionNutrients v)
    {
        item.Calories = Math.Round(v.Calories, 2);
        item.ProteinGrams = Math.Round(v.ProteinGrams, 2);
        item.CarbohydrateGrams = Math.Round(v.CarbohydrateGrams, 2);
        item.FatGrams = Math.Round(v.FatGrams, 2);
        item.FibreGrams = Math.Round(v.FibreGrams, 2);
    }

    public static MealItemResponse ToResponse(MealItem i) => new(i.Id, i.FoodId, i.FoodName, i.Source, i.Grams, i.Calories,
        i.ProteinGrams, i.CarbohydrateGrams, i.FatGrams, i.FibreGrams, i.IsUserCorrected);

    public static MealResponse ToResponse(Meal m) => new(m.Id, m.Date, m.Type, m.Items.OrderBy(i => i.CreatedAt).Select(ToResponse).ToList(), NutritionTotals.Sum(m.Items));
}

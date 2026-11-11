using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Data;
using Luma.Nutrition;
using Luma.Nutrition.FoodLogging;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

/// <param name="Quantity">How many of <paramref name="Measure"/> ("2" × "colher de sopa"); null when the food has no household measure.</param>
/// <param name="PortionId">The household measure's portion id, used when the meal is added.</param>
public sealed record SuggestionItemResponse(
    Guid FoodId, string Name, string FoodName, string Source, double Grams, double Calories, double? Quantity = null, string? Measure = null, Guid? PortionId = null);

public sealed record MealSuggestionResponse(string Id, string Name, IReadOnlyList<SuggestionItemResponse> Items, NutritionTotals Totals);

/// <param name="CalorieBudget">The share of the daily target this meal was sized for; null when the user has no target yet.</param>
/// <param name="CheckAllergies">The user listed allergies we can't check automatically, so the app reminds them to check.</param>
public sealed record MealSuggestionsResponse(MealType MealType, int? CalorieBudget, IReadOnlyList<MealSuggestionResponse> Suggestions, bool CheckAllergies);

public sealed record LogSuggestionRequest
{
    public required DateOnly Date { get; init; }
    public required MealType MealType { get; init; }
    [StringLength(64, MinimumLength = 8)] public string? IdempotencyKey { get; init; }
}

/// <summary>What a suggested meal contains, for diets, preferences and allergies.</summary>
[Flags]
public enum Contains
{
    None = 0,
    Meat = 1,
    Poultry = 2,
    Pork = 4,
    Fish = 8,
    Egg = 16,
    Dairy = 32,
    Gluten = 64,
    Peanut = 128,
    TreeNut = 256,
    Honey = 512,
}

/// <summary>One food of a suggested meal: a TACO food number and its usual amount. Fixed amounts (a cup of coffee) are not resized.</summary>
public sealed record SuggestedFood(string TacoId, double Grams, string En, string Pt, bool Fixed = false);

public sealed record SuggestedMeal(string Id, MealType[] MealTypes, string En, string Pt, Contains Contains, SuggestedFood[] Foods);

/// <summary>
/// Everyday Brazilian meals built from TACO foods, so every number comes from the Brazilian food composition table — no AI.
/// Portions are resized to the user's share of the daily target for that meal, and meals that don't fit their diet,
/// preferences or allergies are left out.
/// </summary>
public sealed class MealSuggestionService(LumaDbContext db, MealService meals)
{
    /// <summary>How the daily target is usually split across meals.</summary>
    public static readonly IReadOnlyDictionary<MealType, double> Share = new Dictionary<MealType, double>
    {
        [MealType.Breakfast] = 0.25, [MealType.Lunch] = 0.35, [MealType.Dinner] = 0.30, [MealType.Snack] = 0.10,
    };

    /// <summary>Portions are never shrunk or grown beyond this, so meals stay realistic.</summary>
    public const double MinScale = 0.7, MaxScale = 1.5;

    private static readonly MealType[] B = [MealType.Breakfast], LD = [MealType.Lunch, MealType.Dinner], D = [MealType.Dinner],
        S = [MealType.Snack], BS = [MealType.Breakfast, MealType.Snack];

    private static SuggestedFood Coffee => new("471", 150, "Black coffee", "Café", Fixed: true);
    private static SuggestedFood Salad => new("78", 30, "Lettuce", "Alface");
    private static SuggestedFood Tomato => new("157", 50, "Tomato", "Tomate");
    private static SuggestedFood Rice => new("3", 100, "White rice", "Arroz branco");
    private static SuggestedFood Beans => new("561", 80, "Pinto beans (carioca)", "Feijão carioca");

    public static readonly IReadOnlyList<SuggestedMeal> Catalog =
    [
        // Breakfast
        new("pao-queijo-minas", B, "French roll with Minas cheese, papaya and coffee", "Pão francês com queijo minas, mamão e café", Contains.Dairy | Contains.Gluten,
            [new("53", 50, "French roll", "Pão francês"), new("461", 30, "Minas fresh cheese", "Queijo minas frescal"), new("226", 150, "Papaya", "Mamão papaia"), Coffee]),
        new("cuscuz-ovo", B, "Corn couscous with egg and coffee", "Cuscuz nordestino com ovo e café", Contains.Egg,
            [new("533", 120, "Corn couscous", "Cuscuz de milho"), new("488", 50, "Boiled egg", "Ovo cozido"), Coffee]),
        new("tapioca-ovo", B, "Tapioca with butter and a boiled egg", "Tapioca com manteiga e ovo cozido", Contains.Egg | Contains.Dairy,
            [new("551", 70, "Tapioca with butter", "Tapioca com manteiga"), new("488", 50, "Boiled egg", "Ovo cozido"), Coffee]),
        new("iogurte-frutas", B, "Yoghurt with banana, oats and honey", "Iogurte com banana, aveia e mel", Contains.Dairy | Contains.Gluten | Contains.Honey,
            [new("448", 170, "Natural yoghurt", "Iogurte natural"), new("182", 80, "Banana", "Banana prata"), new("7", 20, "Oats", "Aveia"), new("507", 10, "Honey", "Mel")]),
        new("pao-integral-requeijao", B, "Wholemeal bread with requeijão and banana", "Pão integral com requeijão e banana", Contains.Dairy | Contains.Gluten,
            [new("52", 50, "Wholemeal bread", "Pão integral"), new("468", 20, "Requeijão (cream cheese)", "Requeijão cremoso"), new("182", 80, "Banana", "Banana prata"), Coffee]),
        new("cuscuz-banana", B, "Corn couscous with banana and coffee", "Cuscuz com banana e café", Contains.None,
            [new("533", 150, "Corn couscous", "Cuscuz de milho"), new("182", 80, "Banana", "Banana prata"), Coffee]),
        new("frutas-aveia", B, "Papaya and banana with oats", "Mamão e banana com aveia", Contains.Gluten,
            [new("226", 150, "Papaya", "Mamão papaia"), new("182", 80, "Banana", "Banana prata"), new("7", 30, "Oats", "Aveia")]),

        // Lunch and dinner
        new("pf-frango", LD, "Rice, beans, grilled chicken and salad", "Arroz, feijão, frango grelhado e salada", Contains.Poultry,
            [Rice, Beans, new("410", 100, "Grilled chicken breast", "Peito de frango grelhado"), Salad, Tomato, new("260", 5, "Olive oil", "Azeite", Fixed: true)]),
        new("pf-bife", LD, "Rice, black beans, steak and vegetables", "Arroz, feijão preto, bife e legumes", Contains.Meat,
            [Rice, new("567", 80, "Black beans", "Feijão preto"), new("377", 100, "Grilled beef (patinho)", "Bife de patinho grelhado"),
             new("109", 50, "Cooked carrot", "Cenoura cozida"), new("112", 50, "Cooked chayote", "Chuchu cozido")]),
        new("pf-peixe", LD, "Brown rice, beans, grilled salmon and broccoli", "Arroz integral, feijão, salmão grelhado e brócolis", Contains.Fish,
            [new("1", 100, "Brown rice", "Arroz integral"), Beans, new("317", 100, "Grilled salmon", "Salmão grelhado"), new("100", 80, "Broccoli", "Brócolis")]),
        new("frango-batata-doce", LD, "Chicken with sweet potato and broccoli", "Frango com batata-doce e brócolis", Contains.Poultry,
            [new("410", 120, "Grilled chicken breast", "Peito de frango grelhado"), new("88", 150, "Sweet potato", "Batata-doce"),
             new("100", 80, "Broccoli", "Brócolis"), Tomato]),
        new("carne-moida-mandioca", LD, "Minced beef with cassava and collard greens", "Carne moída com mandioca e couve", Contains.Meat,
            [new("326", 100, "Minced beef", "Carne moída"), new("129", 120, "Cooked cassava", "Mandioca cozida"), new("116", 40, "Sautéed collard greens", "Couve refogada")]),
        new("pf-tofu", LD, "Rice, beans, tofu and salad", "Arroz, feijão, tofu e salada", Contains.None,
            [Rice, Beans, new("584", 120, "Tofu", "Tofu"), new("116", 40, "Sautéed collard greens", "Couve refogada"), Salad, Tomato, new("260", 5, "Olive oil", "Azeite", Fixed: true)]),
        new("pf-ovo", LD, "Rice, beans, eggs and salad", "Arroz, feijão, ovos e salada", Contains.Egg,
            [Rice, Beans, new("488", 100, "Boiled eggs", "Ovos cozidos"), Salad, Tomato, new("109", 50, "Cooked carrot", "Cenoura cozida")]),
        new("omelete", D, "Cheese omelette with salad", "Omelete de queijo com salada", Contains.Egg | Contains.Dairy,
            [new("484", 120, "Cheese omelette", "Omelete de queijo"), Salad, Tomato, new("142", 50, "Cucumber", "Pepino")]),
        new("frango-abobora", D, "Chicken with pumpkin, chayote and rice", "Frango com abóbora, chuchu e arroz", Contains.Poultry,
            [new("398", 100, "Chicken thigh, no skin", "Coxa de frango sem pele"), new("64", 120, "Cooked pumpkin", "Abóbora cabotiá"),
             new("112", 80, "Cooked chayote", "Chuchu cozido"), new("3", 80, "White rice", "Arroz branco")]),

        // Snacks
        new("banana-aveia", S, "Banana with oats", "Banana com aveia", Contains.Gluten,
            [new("182", 100, "Banana", "Banana prata"), new("7", 15, "Oats", "Aveia")]),
        new("pao-de-queijo", S, "Cheese bread and coffee", "Pão de queijo e café", Contains.Dairy | Contains.Egg,
            [new("140", 50, "Cheese bread", "Pão de queijo"), Coffee]),
        new("romeu-julieta", S, "Minas cheese with guava paste", "Romeu e Julieta (queijo minas com goiabada)", Contains.Dairy,
            [new("461", 30, "Minas fresh cheese", "Queijo minas frescal"), new("198", 25, "Guava paste", "Goiabada")]),
        new("fruta-castanha", S, "Apple and Brazil nuts", "Maçã e castanha-do-pará", Contains.TreeNut,
            [new("222", 130, "Apple", "Maçã"), new("589", 10, "Brazil nuts", "Castanha-do-pará", Fixed: true)]),
        new("iogurte-mel", BS, "Yoghurt with honey and strawberries", "Iogurte com mel e morango", Contains.Dairy | Contains.Honey,
            [new("448", 170, "Natural yoghurt", "Iogurte natural"), new("507", 10, "Honey", "Mel"), new("239", 80, "Strawberries", "Morango")]),
        new("melancia", S, "Watermelon", "Melancia", Contains.None, [new("235", 250, "Watermelon", "Melancia")]),
    ];

    public async Task<MealSuggestionsResponse> SuggestAsync(Guid userId, DateOnly date, MealType mealType, string language, CancellationToken ct)
    {
        var (budget, excluded, checkAllergies) = await UserContextAsync(userId, mealType, ct);
        var candidates = Catalog.Where(m => m.MealTypes.Contains(mealType) && (m.Contains & excluded) == 0).ToList();
        var foods = await FoodsAsync(candidates, ct);
        var suggestions = candidates
            .Select(m => Build(m, foods, budget, language))
            .OfType<MealSuggestionResponse>()
            .ToList();

        // A different first suggestion each day, so the list doesn't feel the same every morning.
        if (suggestions.Count > 0)
        {
            var start = date.DayNumber % suggestions.Count;
            suggestions = [.. suggestions.Skip(start), .. suggestions.Take(start)];
        }

        return new MealSuggestionsResponse(mealType, budget is { } b ? (int)Math.Round(b, MidpointRounding.AwayFromZero) : null, suggestions, checkAllergies);
    }

    /// <summary>Adds the suggestion to the user's meal with the same portions they were shown.</summary>
    public async Task<SaveMealResponse> LogAsync(Guid userId, string suggestionId, LogSuggestionRequest r, string language, CancellationToken ct)
    {
        var meal = Catalog.SingleOrDefault(m => m.Id == suggestionId && m.MealTypes.Contains(r.MealType)) ?? throw new ApiException(404, "suggestion_not_found");
        var (budget, excluded, _) = await UserContextAsync(userId, r.MealType, ct);
        if ((meal.Contains & excluded) != 0) throw new ApiException(404, "suggestion_not_found");
        var built = Build(meal, await FoodsAsync([meal], ct), budget, language) ?? throw new ApiException(404, "suggestion_not_found");

        return await meals.AddAsync(userId, new CreateMealRequest
        {
            Date = r.Date,
            MealType = r.MealType,
            IdempotencyKey = r.IdempotencyKey,
            Items = built.Items.Select(i => i.PortionId is { } portion
                ? new MealItemRequest { FoodId = i.FoodId, Quantity = i.Quantity, Unit = QuantityUnit.Portion, PortionId = portion, EntryMethod = EntryMethod.Suggestion }
                : new MealItemRequest { FoodId = i.FoodId, Grams = i.Grams, EntryMethod = EntryMethod.Suggestion }).ToList(),
        }, ct, language);
    }

    private async Task<(double? Budget, Contains Excluded, bool CheckAllergies)> UserContextAsync(Guid userId, MealType mealType, CancellationToken ct)
    {
        var profile = await db.Profiles.AsNoTracking().Include(p => p.DietaryPreferences).Include(p => p.Allergies).SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var target = await db.Targets.AsNoTracking().Where(t => t.UserId == userId && t.IsCurrent).Select(t => t.DailyCalories).SingleOrDefaultAsync(ct);
        double? budget = target is { } kcal ? kcal * Share[mealType] : null;
        if (profile is null) return (budget, Contains.None, false);

        var (excluded, unknown) = Exclusions(profile.DietaryPattern, profile.DietaryPreferences.Select(d => d.Code), profile.Allergies.Select(a => a.Allergen));
        return (budget, excluded, unknown);
    }

    /// <summary>What to leave out for a diet, preferences and allergies. Unknown allergies can't be checked: the app asks the user to check.</summary>
    public static (Contains Excluded, bool UnknownAllergies) Exclusions(DietaryPattern pattern, IEnumerable<string> preferences, IEnumerable<string> allergies)
    {
        var x = pattern switch
        {
            DietaryPattern.Pescatarian => Contains.Meat | Contains.Poultry | Contains.Pork,
            DietaryPattern.Vegetarian => Contains.Meat | Contains.Poultry | Contains.Pork | Contains.Fish,
            DietaryPattern.Vegan => Contains.Meat | Contains.Poultry | Contains.Pork | Contains.Fish | Contains.Egg | Contains.Dairy | Contains.Honey,
            _ => Contains.None,
        };

        foreach (var p in preferences.Select(Normalise))
        {
            if (p.Contains("lactose") || p.Contains("dairy")) x |= Contains.Dairy;
            if (p.Contains("gluten")) x |= Contains.Gluten;
            if (p.Contains("pork") || p.Contains("halal") || p.Contains("kosher") || p.Contains("porco")) x |= Contains.Pork;
        }

        var unknown = false;
        foreach (var a in allergies.Select(Normalise).Where(a => a.Length > 0))
        {
            var known = false;
            void Map(Contains c, params string[] words)
            {
                if (!words.Any(a.Contains)) return;
                x |= c;
                known = true;
            }

            Map(Contains.Gluten, "gluten", "wheat", "trigo", "celiac", "celiaca");
            Map(Contains.Dairy, "milk", "dairy", "lactose", "leite", "laticinio", "lacteo");
            Map(Contains.Egg, "egg", "ovo");
            Map(Contains.Peanut, "peanut", "amendoim");
            Map(Contains.TreeNut, "nut", "castanha", "nozes", "noz", "amendoa", "almond");
            Map(Contains.Fish, "fish", "peixe", "salmon", "salmao");
            Map(Contains.Honey, "honey", "mel");
            unknown |= !known;
        }

        return (x, unknown);
    }

    private static string Normalise(string s) =>
        new string(s.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());

    private async Task<Dictionary<string, Food>> FoodsAsync(IEnumerable<SuggestedMeal> meals, CancellationToken ct)
    {
        var ids = meals.SelectMany(m => m.Foods).Select(f => f.TacoId).Distinct().ToList();
        return await db.Foods.AsNoTracking().Include(f => f.Nutrients).Include(f => f.Source)
            .Where(f => f.FoodSourceId == FoodSources.TacoId && ids.Contains(f.SourceFoodId))
            .ToDictionaryAsync(f => f.SourceFoodId, ct);
    }

    /// <summary>
    /// The household measure and count closest to <paramref name="grams"/>: halves of spoons, ladles, slices and larger
    /// units (½ tomato), whole small units (3 Brazil nuts) and leaves. Counts above 4 are avoided when another measure fits.
    /// </summary>
    public static (Guid PortionId, string Measure, double Count, double Grams)? InMeasures(Food food, double grams, string language) =>
        HouseholdMeasures.For(food.Name, food.AlternateName, food.BaseUnit)
            .Select((m, order) =>
            {
                var step = m.Measure == Measure.Leaf || m.Measure == Measure.Unit && m.Amount < 40 ? 1.0 : 0.5;
                var count = Math.Max(step, Math.Round(grams / m.Amount / step) * step);
                var amount = Math.Round(count * m.Amount, 1);
                var error = Math.Abs(amount - grams) / grams + (count > 4 ? 0.25 : 0);
                return (m, count, amount, error, order);
            })
            .OrderBy(x => Math.Round(x.error, 3)).ThenBy(x => x.order)
            .Select(x => ((Guid, string, double, double)?)(HouseholdMeasures.Id(food.Id, x.m.Measure), HouseholdMeasures.Name(x.m.Measure, language), x.count, x.amount))
            .FirstOrDefault();

    /// <summary>Resizes the meal to the budget (within <see cref="MinScale"/>–<see cref="MaxScale"/>), rounding to 5 g. Null if a food is missing.</summary>
    private static MealSuggestionResponse? Build(SuggestedMeal meal, Dictionary<string, Food> foods, double? budget, string language)
    {
        if (meal.Foods.Any(f => !foods.ContainsKey(f.TacoId))) return null;

        double Kcal(SuggestedFood f, double grams) => PortionCalculator.Scale(FoodService.Nutrient(foods[f.TacoId], NutrientKind.EnergyKcal), grams);
        var fixedKcal = meal.Foods.Where(f => f.Fixed).Sum(f => Kcal(f, f.Grams));
        var flexibleKcal = meal.Foods.Where(f => !f.Fixed).Sum(f => Kcal(f, f.Grams));
        var scale = budget is { } b && flexibleKcal > 0 ? Math.Clamp((b - fixedKcal) / flexibleKcal, MinScale, MaxScale) : 1;

        var pt = language == "pt-BR";
        var items = meal.Foods.Select(f =>
        {
            var food = foods[f.TacoId];
            var planned = f.Fixed ? f.Grams : f.Grams * scale;
            // In spoons, ladles, slices or units when we know them (most people have no kitchen scale), else in 5 g steps.
            if (InMeasures(food, planned, language) is { } m)
                return (Food: food, Grams: m.Grams, Response: new SuggestionItemResponse(food.Id, pt ? f.Pt : f.En, food.Name, food.Source?.Name ?? "", m.Grams,
                    Math.Round(Kcal(f, m.Grams)), m.Count, m.Measure, m.PortionId));
            var grams = f.Fixed ? f.Grams : Math.Max(5, Math.Round(planned / 5) * 5);
            return (Food: food, Grams: grams, Response: new SuggestionItemResponse(food.Id, pt ? f.Pt : f.En, food.Name, food.Source?.Name ?? "", grams, Math.Round(Kcal(f, grams))));
        }).ToList();

        var totals = NutritionTotals.Sum(items.Select(i => new NutritionTotals(
            PortionCalculator.Scale(FoodService.Nutrient(i.Food, NutrientKind.EnergyKcal), i.Grams),
            PortionCalculator.Scale(FoodService.Nutrient(i.Food, NutrientKind.Protein), i.Grams),
            PortionCalculator.Scale(FoodService.Nutrient(i.Food, NutrientKind.Carbohydrate), i.Grams),
            PortionCalculator.Scale(FoodService.Nutrient(i.Food, NutrientKind.Fat), i.Grams),
            PortionCalculator.Scale(FoodService.Nutrient(i.Food, NutrientKind.Fibre), i.Grams))));

        return new MealSuggestionResponse(meal.Id, pt ? meal.Pt : meal.En, items.Select(i => i.Response).ToList(), totals);
    }
}

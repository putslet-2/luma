using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Ai;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Photos;
using Luma.Nutrition;
using Luma.Nutrition.FoodLogging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Luma.Api.Application;

public sealed record ParseMealTextRequest([Required, StringLength(1000, MinimumLength = 2)] string Text);

public enum DraftItemStatus
{
    /// <summary>Matched to a database food with a resolvable amount; nutrition shown.</summary>
    Ready,

    /// <summary>No confident database match; the user picks from candidates or searches.</summary>
    ChooseFood,

    /// <summary>Food matched but the amount needs a portion (or grams) from the user.</summary>
    ChoosePortion,
}

public sealed record DraftItem(
    string DetectedName,
    double Quantity,
    QuantityUnit Unit,
    string? PortionDescription,
    CookingMethod CookingMethod,
    Confidence Confidence,
    double? QuantityMin,
    double? QuantityMax,
    bool IsEstimate,
    FoodResponse? Food,
    Guid? PortionId,
    double? BaseAmount,
    NutritionTotals? Nutrition,
    IReadOnlyList<FoodResponse> Candidates,
    DraftItemStatus Status);

/// <summary>
/// A suggested meal for the user to review. Nothing is saved until the user confirms via POST /api/meals.
/// Nutrition values come only from the food database; the AI supplied names and amounts.
/// </summary>
public sealed record MealDraftResponse(
    EntryMethod Source,
    Guid? PhotoId,
    MealType? MealType,
    IReadOnlyList<DraftItem> Items,
    NutritionTotals EstimatedTotals,
    IReadOnlyList<string> Unrecognised,
    IReadOnlyList<string> Issues,
    IReadOnlyList<string> Notices);

public sealed class MealLoggingService(
    LumaDbContext db,
    IMealUnderstandingService ai,
    FoodService foods,
    IPhotoStore photos,
    IOptions<PhotoOptions> photoOptions,
    FoodLoggingRules rules,
    IAuditLog audit,
    TimeProvider clock)
{
    public async Task<MealDraftResponse> ParseTextAsync(Guid userId, ParseMealTextRequest request, string language, CancellationToken ct)
    {
        await RequireAiConsentAsync(userId);
        var result = await ai.ParseTextAsync(request.Text.Trim(), language, ct);
        var meal = Unwrap(result);
        audit.Record(userId, "meal.parsed_text");
        await db.SaveChangesAsync(ct);
        return await BuildDraftAsync(userId, meal, EntryMethod.Text, null, language, ct);
    }

    public async Task<MealDraftResponse> AnalyzePhotoAsync(Guid userId, IFormFile file, string language, CancellationToken ct)
    {
        await RequireAiConsentAsync(userId);
        var o = photoOptions.Value;
        if (file.Length == 0) throw new ApiException(400, "empty_file");
        if (file.Length > o.MaximumBytes) throw new ApiException(413, "photo_too_large");

        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream())
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        // Trust the bytes, not the client's declared content type or file name.
        var mediaType = ImageSniffer.DetectMediaType(bytes) ?? throw new ApiException(415, "unsupported_image_type");

        var photo = new MealPhoto
        {
            UserId = userId,
            ContentType = mediaType,
            SizeBytes = bytes.Length,
            StorageKey = await photos.SaveAsync(bytes, ct),
            ExpiresAt = clock.GetUtcNow().AddHours(o.RetentionHours),
        };
        db.MealPhotos.Add(photo);
        audit.Record(userId, "meal.photo_uploaded", nameof(MealPhoto), photo.Id);
        await db.SaveChangesAsync(ct);

        var result = await ai.AnalyzePhotoAsync(bytes, mediaType, language, ct);
        var meal = Unwrap(result);
        photo.AnalysisJson = Json.Serialize(meal);
        await db.SaveChangesAsync(ct);
        return await BuildDraftAsync(userId, meal, EntryMethod.Photo, photo.Id, language, ct);
    }

    private static ParsedMeal Unwrap(AiResult<ParsedMeal> result) => result.Outcome switch
    {
        AiOutcome.Ok => result.Value!,
        AiOutcome.Declined => throw new ApiException(422, "ai_declined"),
        AiOutcome.Invalid => throw new ApiException(502, "ai_invalid_response"),
        _ => throw new ApiException(503, "ai_unavailable"),
    };

    private async Task RequireAiConsentAsync(Guid userId)
    {
        if (!await ConsentService.HasConsentAsync(db, userId, ConsentType.AiCoach))
            throw new ApiException(403, "ai_consent_required");
    }

    private async Task<MealDraftResponse> BuildDraftAsync(Guid userId, ParsedMeal parsed, EntryMethod source, Guid? photoId, string language, CancellationToken ct)
    {
        var validated = ParsedMealValidator.Validate(parsed, rules);
        var isPhoto = source == EntryMethod.Photo;
        var items = new List<DraftItem>();
        foreach (var v in validated.Items)
        {
            items.Add(await MatchAsync(userId, v, isPhoto, ct));
        }

        var notices = new List<string> { Text(language, "values_from_database") };
        if (isPhoto) notices.Add(Text(language, "photo_estimate_uncertain"));
        if (items.Any(i => i.Status != DraftItemStatus.Ready)) notices.Add(Text(language, "some_items_need_input"));
        if (foods.ExternalSourceUnavailable) notices.Add(Text(language, "food_database_busy"));
        notices.Add(Text(language, "review_before_saving"));

        return new MealDraftResponse(source, photoId,
            validated.MealType is { } mt ? Enum.Parse<MealType>(mt) : null,
            items,
            NutritionTotals.Sum(items.Where(i => i.Nutrition is not null).Select(i => i.Nutrition!)),
            validated.Unrecognised, validated.Issues, notices);
    }

    /// <summary>Database lookup step — completely separate from the AI step.</summary>
    private async Task<DraftItem> MatchAsync(Guid userId, ValidatedItem v, bool isEstimate, CancellationToken ct)
    {
        var query = v.Brand is { } b ? $"{b} {v.Name}" : v.Name;
        var found = await foods.SearchFoodsAsync(userId, query, ct, cacheOnlyIfGoodMatch: true);
        var ranked = found
            .Select(f => (food: f, match: FoodMatcher.Score(query, f.Name, f.Brand),
                score: FoodMatcher.Rank(query, f.Name, f.Brand, f.SourceDataType, v.Brand is not null) + (f.Source?.IsVerified == true ? 0.01 : 0)))
            .OrderByDescending(x => x.score).ThenBy(x => x.food.Name.Length).Take(5).ToList();
        var candidates = ranked.Select(x => FoodService.ToResponse(x.food)).ToList();

        DraftItem Item(DraftItemStatus status, FoodResponse? food = null, Guid? portionId = null, double? baseAmount = null, NutritionTotals? n = null) =>
            new(v.Name, v.Quantity, v.Unit, v.PortionDescription, v.CookingMethod, v.Confidence, v.QuantityMin, v.QuantityMax, isEstimate,
                food, portionId, baseAmount, n, candidates, status);

        if (ranked.Count == 0 || ranked[0].match < 0.6) return Item(DraftItemStatus.ChooseFood);

        var best = await foods.GetFoodAsync(userId, ranked[0].food.Id, ct); // loads standard portions
        var bestResponse = FoodService.ToResponse(best);
        var options = best.Portions.Select(p => new PortionOption(p.Id, p.Description, p.AmountInBaseUnit)).ToList();
        var portion = v.Unit == QuantityUnit.Portion ? PortionCalculator.MatchPortion(options, v.PortionDescription) : null;
        var amount = PortionCalculator.ToBaseAmount(best.BaseUnit, v.Quantity, v.Unit, portion);
        if (amount.BaseAmount is not { } baseAmount) return Item(DraftItemStatus.ChoosePortion, bestResponse);

        var nutrition = new NutritionTotals(
            PortionCalculator.Scale(FoodService.Nutrient(best, NutrientKind.EnergyKcal), baseAmount),
            PortionCalculator.Scale(FoodService.Nutrient(best, NutrientKind.Protein), baseAmount),
            PortionCalculator.Scale(FoodService.Nutrient(best, NutrientKind.Carbohydrate), baseAmount),
            PortionCalculator.Scale(FoodService.Nutrient(best, NutrientKind.Fat), baseAmount),
            PortionCalculator.Scale(FoodService.Nutrient(best, NutrientKind.Fibre), baseAmount));
        return Item(DraftItemStatus.Ready, bestResponse, portion?.Id, baseAmount, nutrition);
    }

    private static string Text(string language, string key)
    {
        var pt = ExplanationText.IsPortuguese(language);
        return key switch
        {
            "values_from_database" => pt
                ? "As calorias e nutrientes vêm da base USDA FoodData Central (ou dos seus próprios alimentos). A IA apenas identificou os alimentos e as quantidades."
                : "Calories and nutrients come from USDA FoodData Central (or your own foods). The AI only identified the foods and amounts.",
            "photo_estimate_uncertain" => pt
                ? "As porções estimadas por foto são aproximadas e podem variar bastante. Confira e ajuste cada item."
                : "Portions estimated from a photo are approximate and can be quite far off. Please check and adjust each item.",
            "food_database_busy" => pt
                ? "A base de alimentos USDA está ocupada no momento, então só foram usados alimentos já salvos. Tente buscar os itens restantes em alguns minutos."
                : "The USDA food database is busy right now, so only foods already saved were used. Try searching for the remaining items in a few minutes.",
            "some_items_need_input" => pt
                ? "Alguns itens precisam que você escolha o alimento ou a porção."
                : "Some items need you to choose the food or the portion.",
            _ => pt ? "Nada é salvo até você confirmar." : "Nothing is saved until you confirm.",
        };
    }
}

/// <summary>Deletes meal photo images that were never confirmed, once they expire.</summary>
public sealed class PhotoRetention(LumaDbContext db, IPhotoStore photos, TimeProvider clock, ILogger<PhotoRetention> log)
{
    public async Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expired = await db.MealPhotos.Where(p => p.StorageKey != null && p.ExpiresAt <= now).Take(500).ToListAsync(ct);
        foreach (var p in expired)
        {
            await photos.DeleteAsync(p.StorageKey!, ct);
            p.StorageKey = null;
            p.ImageDeletedAt = now;
            if (p.MealId is null) p.AnalysisJson = null;
        }

        await db.SaveChangesAsync(ct);
        if (expired.Count > 0) log.LogInformation("Deleted {Count} expired meal photos.", expired.Count);
        return expired.Count;
    }
}

public sealed class PhotoRetentionWorker(IServiceScopeFactory scopes, ILogger<PhotoRetentionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<PhotoRetention>().PurgeExpiredAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Photo retention run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

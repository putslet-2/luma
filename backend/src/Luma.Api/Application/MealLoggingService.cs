using System.ComponentModel.DataAnnotations;
using Luma.Infrastructure.Ai;
using Luma.Infrastructure.Data;
using Luma.Infrastructure.Photos;
using Luma.Nutrition;
using Luma.Nutrition.FoodLogging;
using Luma.Nutrition.Membership;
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
    DraftItemStatus Status,
    bool SeparateDish = false,
    string? LocalName = null);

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
    AiUsageService usage,
    IAuditLog audit,
    TimeProvider clock)
{
    public async Task<MealDraftResponse> ParseTextAsync(Guid userId, ParseMealTextRequest request, string language, CancellationToken ct)
    {
        await RequireAiConsentAsync(userId);
        var text = request.Text.Trim();
        return await usage.RunAsync(userId, AiFeature.MealTextParsing, $"{language}\n{text}", async ct =>
        {
            var meal = Unwrap(await ai.ParseTextAsync(text, language, ct));
            audit.Record(userId, "meal.parsed_text");
            await db.SaveChangesAsync(ct);
            return new AiRun<MealDraftResponse>(await BuildDraftAsync(userId, meal, EntryMethod.Text, null, language, ct), Consumes: true);
        }, ct);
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

        // Remove hidden metadata (GPS location, device, time) before the photo is stored or sent to the AI.
        try
        {
            bytes = ImageMetadata.Strip(bytes, mediaType);
        }
        catch (InvalidDataException)
        {
            throw new ApiException(415, "unreadable_image");
        }

        // Invalid uploads are rejected above, before any quota is reserved.
        return await usage.RunAsync(userId, AiFeature.MealPhotoRecognition, $"{language}\n{AiUsageService.Hash(bytes)}", async ct =>
        {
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

            var meal = Unwrap(await ai.AnalyzePhotoAsync(bytes, mediaType, language, ct));
            photo.AnalysisJson = Json.Serialize(meal);
            await db.SaveChangesAsync(ct);
            return new AiRun<MealDraftResponse>(await BuildDraftAsync(userId, meal, EntryMethod.Photo, photo.Id, language, ct), Consumes: true);
        }, ct);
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
            items.Add(await MatchAsync(userId, v, isPhoto, language, ct));
        }

        var notices = new List<string> { Text(language, "values_from_database") };
        if (isPhoto) notices.Add(Text(language, "photo_estimate_uncertain"));
        if (items.Any(i => i.SeparateDish)) notices.Add(Text(language, "separate_dishes"));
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
    private async Task<DraftItem> MatchAsync(Guid userId, ValidatedItem v, bool isEstimate, string language, CancellationToken ct)
    {
        // Search with the English name and, when given, the name in the user's language (matches TACO/Ciqual
        // names directly); keep the best-ranked candidates across both.
        var queries = new List<string> { v.Brand is { } b ? $"{b} {v.Name}" : v.Name };
        if (v.LocalName is { } local) queries.Add(v.Brand is { } b2 ? $"{b2} {local}" : local);
        var found = new Dictionary<Guid, Food>();
        foreach (var q in queries)
        {
            foreach (var f in await foods.SearchFoodsAsync(userId, q, ct, cacheOnlyIfGoodMatch: true)) found.TryAdd(f.Id, f);
        }

        var portuguese = ExplanationText.IsPortuguese(language);
        var ranked = found.Values
            .Select(f => (food: f,
                match: queries.Max(q => FoodService.Match(q, f)),
                score: queries.Max(q => Math.Max(FoodMatcher.Rank(q, f.Name, f.Brand, f.SourceDataType, v.Brand is not null),
                           f.AlternateName is { } alt ? FoodMatcher.Rank(q, alt, f.Brand, f.SourceDataType, v.Brand is not null) : 0))
                       + (f.Source?.IsVerified == true ? 0.01 : 0)
                       + (portuguese && f.SourceDataType == "TACO" || !portuguese && f.SourceDataType == "Ciqual" ? 0.03 : 0)))
            // Source tiers: Europe/Brazil tables and the user's own foods, then Open Food Facts, then USDA.
            // A lower tier is only considered when no higher tier has a relevant match (≥ 0.6).
            .OrderBy(x => x.match >= 0.6 ? Tier(x.food, userId) : 9).ThenByDescending(x => x.score).ThenBy(x => x.food.Name.Length).Take(5).ToList();
        var candidates = ranked.Select(x => FoodService.ToResponse(x.food, language)).ToList();

        DraftItem Item(DraftItemStatus status, FoodResponse? food = null, Guid? portionId = null, double? baseAmount = null, NutritionTotals? n = null) =>
            new(v.Name, v.Quantity, v.Unit, v.PortionDescription, v.CookingMethod, v.Confidence, v.QuantityMin, v.QuantityMax, isEstimate,
                food, portionId, baseAmount, n, candidates, status, v.SeparateDish, v.LocalName);

        if (ranked.Count == 0 || ranked[0].match < 0.6) return Item(DraftItemStatus.ChooseFood);

        var best = await foods.GetFoodAsync(userId, ranked[0].food.Id, ct); // loads standard portions
        var bestResponse = FoodService.ToResponse(best, language);
        // Household measures are matched in both languages ("2 colheres de sopa", "2 tablespoons").
        var other = portuguese ? "en" : "pt-BR";
        var options = bestResponse.Portions.Select(p => new PortionOption(p.Id, p.Description, p.AmountInBaseUnit))
            .Concat(FoodService.PortionsFor(best, other).Where(p => p.IsEstimate).Select(p => new PortionOption(p.Id, p.Description, p.AmountInBaseUnit)))
            .ToList();
        var portion = v.Unit == QuantityUnit.Portion ? PortionCalculator.MatchPortion(options, v.PortionDescription) : null;
        var amount = PortionCalculator.ToBaseAmount(best.BaseUnit, v.Quantity, v.Unit, portion);
        if (amount.BaseAmount is null && v.Unit == QuantityUnit.Portion && portion is null && v.EstimatedGrams is { } grams)
        {
            // No standard portion in the database (Ciqual/TACO have none): use the AI's weight estimate, flagged
            // as an estimate for the user to confirm.
            var unit = best.BaseUnit == BaseUnit.Millilitre ? QuantityUnit.Millilitre : QuantityUnit.Gram;
            var est = v with { Quantity = grams, Unit = unit, PortionDescription = $"{v.Quantity:0.#} × {v.PortionDescription ?? "portion"}" };
            var estimate = new DraftItem(est.Name, est.Quantity, est.Unit, est.PortionDescription, est.CookingMethod, Confidence.Low,
                null, null, true, bestResponse, null, grams, Nutrition(best, grams), candidates, DraftItemStatus.Ready, v.SeparateDish, v.LocalName);
            return estimate;
        }

        if (amount.BaseAmount is not { } baseAmount) return Item(DraftItemStatus.ChoosePortion, bestResponse);

        return Item(DraftItemStatus.Ready, bestResponse, portion?.Id, baseAmount, Nutrition(best, baseAmount));
    }

    private static NutritionTotals Nutrition(Food food, double baseAmount) => new(
        PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.EnergyKcal), baseAmount),
        PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Protein), baseAmount),
        PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Carbohydrate), baseAmount),
        PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Fat), baseAmount),
        PortionCalculator.Scale(FoodService.Nutrient(food, NutrientKind.Fibre), baseAmount));

    private static int Tier(Food f, Guid userId) => f.CreatedByUserId == userId ? 0 : f.Source?.Code switch
    {
        FoodSources.CiqualCode or FoodSources.TacoCode => 0,
        FoodSources.OpenFoodFactsCode => 1,
        _ => 2,
    };

    private static string Text(string language, string key)
    {
        var pt = ExplanationText.IsPortuguese(language);
        return key switch
        {
            "values_from_database" => pt
                ? "As calorias e nutrientes vêm das bases TACO (Brasil) e Ciqual (França), do Open Food Facts para produtos embalados, ou dos seus próprios alimentos — cada item mostra a fonte. A IA apenas identificou os alimentos e as quantidades."
                : "Calories and nutrients come from TACO (Brazil) and Ciqual (France), Open Food Facts for packaged products, or your own foods — each item shows its source. The AI only identified the foods and amounts.",
            "photo_estimate_uncertain" => pt
                ? "As porções estimadas por foto são aproximadas e podem variar bastante. Confira e ajuste cada item."
                : "Portions estimated from a photo are approximate and can be quite far off. Please check and adjust each item.",
            "separate_dishes" => pt
                ? "Alguns itens estão em outro prato ou ao fundo. Remova os que não foram seus."
                : "Some items are on another plate or in the background. Remove any that weren't yours.",
            "food_database_busy" => pt
                ? "Uma das bases de alimentos online está ocupada no momento, então alguns itens podem não ter sido encontrados. Tente buscá-los em alguns minutos."
                : "One of the online food databases is busy right now, so some items may not have been found. Try searching for them in a few minutes.",
            "some_items_need_input" => pt
                ? "Alguns itens precisam que você escolha o alimento ou a porção."
                : "Some items need you to choose the food or the portion.",
            _ => pt ? "Nada é salvo até você confirmar." : "Nothing is saved until you confirm.",
        };
    }
}

/// <summary>Deletes meal photo images that were never confirmed, once they expire. The worker also clears expired AI replay results.</summary>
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
                await scope.ServiceProvider.GetRequiredService<AiUsageService>().PurgeReplaysAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Photo retention run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

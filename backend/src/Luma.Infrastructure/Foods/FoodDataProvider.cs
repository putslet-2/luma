using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Luma.Infrastructure.Data;
using Luma.Nutrition.FoodLogging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Foods;

public sealed record ExternalPortion(string Description, double AmountInBaseUnit);

public sealed record ExternalFood(
    string SourceCode, string SourceFoodId, string? DataType, string Name, string? Brand, BaseUnit BaseUnit, string? Barcode,
    double? ServingSize, string? ServingDescription, IReadOnlyDictionary<NutrientKind, double> NutrientsPer100,
    IReadOnlyList<ExternalPortion> Portions)
{
    public string? AlternateName { get; init; }
}

/// <summary>A reliable, identifiable nutrition database. Mocked in tests.</summary>
public interface IFoodDataProvider
{
    string SourceCode { get; }

    /// <summary>Fallback sources are only queried when nothing else matched well.</summary>
    bool IsFallback => false;
    Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct);

    /// <summary>Standard portions (e.g. "1 cup, sliced = 150 g"). Empty when the source has none.</summary>
    Task<IReadOnlyList<ExternalPortion>> GetPortionsAsync(string sourceFoodId, CancellationToken ct);

    /// <summary>Packaged food by GTIN/UPC/EAN barcode, or null.</summary>
    Task<ExternalFood?> LookupBarcodeAsync(string barcode, CancellationToken ct);
}

public sealed class UsdaOptions
{
    public string BaseUrl { get; set; } = "https://api.nal.usda.gov/fdc/v1/";

    /// <summary>Free key from https://fdc.nal.usda.gov/api-key-signup. "DEMO_KEY" works for development
    /// with low rate limits. Server-side only — never sent to the mobile app.</summary>
    public string ApiKey { get; set; } = "";

    public string DataTypes { get; set; } = "Foundation,SR Legacy,Survey (FNDDS),Branded";
}

/// <summary>
/// USDA FoodData Central. Search results report nutrients per 100 g, or per 100 ml for branded foods
/// whose serving unit is ml. Nutrient numbers: 208 energy (kcal; 957/958 Atwater energy as fallback),
/// 203 protein, 204 total fat, 205 carbohydrate by difference, 291 total dietary fibre. A nutrient USDA
/// doesn't report stays missing — it is never estimated.
/// </summary>
public sealed class UsdaFoodDataCentralClient(HttpClient http, IOptions<UsdaOptions> options, ILogger<UsdaFoodDataCentralClient> log) : IFoodDataProvider
{
    public string SourceCode => FoodSources.UsdaCode;

    /// <summary>USDA is a US database; Luma uses it only when European and Brazilian sources have no match.</summary>
    public bool IsFallback => true;

    private string Key => Uri.EscapeDataString(options.Value.ApiKey);
    private bool Configured
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(options.Value.ApiKey)) return true;
            log.LogWarning("USDA API key not configured; food search limited to cached foods.");
            return false;
        }
    }

    public async Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct)
    {
        if (!Configured) return [];
        var url = $"foods/search?api_key={Key}&query={Uri.EscapeDataString(query)}&pageSize={pageSize}&dataType={Uri.EscapeDataString(options.Value.DataTypes)}";
        var response = await http.GetFromJsonAsync<SearchResponse>(url, ct);
        return response?.Foods?.Select(Map).Where(f => f.NutrientsPer100.ContainsKey(NutrientKind.EnergyKcal)).ToList() ?? [];
    }

    public async Task<IReadOnlyList<ExternalPortion>> GetPortionsAsync(string sourceFoodId, CancellationToken ct)
    {
        if (!Configured || !long.TryParse(sourceFoodId, out var id)) return [];
        var food = await http.GetFromJsonAsync<UsdaFoodDetail>($"food/{id}?api_key={Key}", ct);
        if (food is null) return [];

        var portions = new List<ExternalPortion>();
        foreach (var p in food.FoodPortions ?? [])
        {
            if (p.GramWeight is not > 0) continue;
            var unit = p.MeasureUnit?.Name is { } n && n is not ("undetermined" or "RACC") ? n : null;
            // FNDDS stores numeric codes in "modifier" (e.g. "90000"); they are not descriptions.
            var modifier = string.IsNullOrWhiteSpace(p.Modifier) || p.Modifier.All(char.IsDigit) ? null : p.Modifier;
            var described = !string.IsNullOrWhiteSpace(p.PortionDescription) && p.PortionDescription != "Quantity not specified";
            var description = described
                ? p.PortionDescription!
                : unit is null && modifier is null
                    ? "1 typical portion"
                    : string.Join(' ', new[] { p.Amount is { } a ? a.ToString("0.##") : "1", unit, modifier }.Where(x => !string.IsNullOrWhiteSpace(x)));
            portions.Add(new ExternalPortion(description.Trim(), p.GramWeight.Value));
        }

        return portions;
    }

    public async Task<ExternalFood?> LookupBarcodeAsync(string barcode, CancellationToken ct)
    {
        if (!Configured) return null;
        var url = $"foods/search?api_key={Key}&query={Uri.EscapeDataString(barcode)}&pageSize=10&dataType=Branded";
        var response = await http.GetFromJsonAsync<SearchResponse>(url, ct);
        static string Digits(string? s) => new string((s ?? "").Where(char.IsDigit).ToArray()).TrimStart('0');
        return response?.Foods?.Where(f => Digits(f.GtinUpc) == Digits(barcode) && Digits(barcode).Length > 0).Select(Map).FirstOrDefault();
    }

    private static ExternalFood Map(UsdaFood f)
    {
        var nutrients = new Dictionary<NutrientKind, double>();
        double? atwater = null;
        foreach (var n in f.FoodNutrients ?? [])
        {
            if (n.Value is not { } v) continue;
            var kcal = string.Equals(n.UnitName, "KCAL", StringComparison.OrdinalIgnoreCase);
            switch (n.NutrientNumber)
            {
                case "208" when kcal: nutrients[NutrientKind.EnergyKcal] = v; break;
                case "957" or "958" when kcal: atwater ??= v; break;
                case "203": nutrients[NutrientKind.Protein] = v; break;
                case "204": nutrients[NutrientKind.Fat] = v; break;
                case "205": nutrients[NutrientKind.Carbohydrate] = v; break;
                case "291": nutrients[NutrientKind.Fibre] = v; break;
            }
        }

        if (!nutrients.ContainsKey(NutrientKind.EnergyKcal) && atwater is { } a) nutrients[NutrientKind.EnergyKcal] = a;

        var unit = (f.ServingSizeUnit ?? "").ToLowerInvariant();
        var baseUnit = unit is "ml" or "mlt" ? BaseUnit.Millilitre : BaseUnit.Gram;
        var hasServing = f.ServingSize is > 0 && unit is "g" or "grm" or "ml" or "mlt";
        var portions = hasServing
            ? new[] { new ExternalPortion(f.HouseholdServingFullText is { Length: > 0 } h ? $"1 serving ({h.ToLowerInvariant()})" : "1 serving", f.ServingSize!.Value) }
            : Array.Empty<ExternalPortion>();
        var brand = f.BrandName ?? f.BrandOwner;
        return new ExternalFood(FoodSources.UsdaCode, f.FdcId.ToString(), f.DataType, f.Description ?? "", brand, baseUnit,
            f.GtinUpc, hasServing ? f.ServingSize : null, f.HouseholdServingFullText, nutrients, portions);
    }

    private sealed record SearchResponse([property: JsonPropertyName("foods")] List<UsdaFood>? Foods);

    private sealed record UsdaFood(
        [property: JsonPropertyName("fdcId")] long FdcId,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("dataType")] string? DataType,
        [property: JsonPropertyName("brandOwner")] string? BrandOwner,
        [property: JsonPropertyName("brandName")] string? BrandName,
        [property: JsonPropertyName("gtinUpc")] string? GtinUpc,
        [property: JsonPropertyName("servingSize")] double? ServingSize,
        [property: JsonPropertyName("servingSizeUnit")] string? ServingSizeUnit,
        [property: JsonPropertyName("householdServingFullText")] string? HouseholdServingFullText,
        [property: JsonPropertyName("foodNutrients")] List<UsdaNutrient>? FoodNutrients);

    private sealed record UsdaNutrient(
        [property: JsonPropertyName("nutrientNumber")] string? NutrientNumber,
        [property: JsonPropertyName("unitName")] string? UnitName,
        [property: JsonPropertyName("value")] double? Value);

    private sealed record UsdaFoodDetail([property: JsonPropertyName("foodPortions")] List<UsdaPortion>? FoodPortions);

    private sealed record UsdaPortion(
        [property: JsonPropertyName("gramWeight")] double? GramWeight,
        [property: JsonPropertyName("amount")] double? Amount,
        [property: JsonPropertyName("modifier")] string? Modifier,
        [property: JsonPropertyName("portionDescription")] string? PortionDescription,
        [property: JsonPropertyName("measureUnit")] UsdaMeasureUnit? MeasureUnit);

    private sealed record UsdaMeasureUnit([property: JsonPropertyName("name")] string? Name);
}

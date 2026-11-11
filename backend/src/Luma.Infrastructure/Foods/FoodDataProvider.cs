using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Luma.Infrastructure.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Foods;

public sealed record ExternalFood(
    string Source, string SourceFoodId, string? DataType, string Name, string? Brand,
    double? ServingSizeGrams, string? ServingDescription, IReadOnlyDictionary<NutrientKind, double> NutrientsPer100g);

/// <summary>A reliable, identifiable nutrition database. Mocked in tests.</summary>
public interface IFoodDataProvider
{
    string SourceName { get; }
    Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct);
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
/// USDA FoodData Central search. Search results report nutrients per 100 g.
/// Nutrient numbers: 208 energy (kcal), 203 protein, 204 total fat, 205 carbohydrate by difference,
/// 291 total dietary fibre. If 208 is absent, the USDA Atwater energy values (957 general, 958 specific)
/// are used. A nutrient USDA doesn't report stays missing — it is never estimated.
/// </summary>
public sealed class UsdaFoodDataCentralClient(HttpClient http, IOptions<UsdaOptions> options, ILogger<UsdaFoodDataCentralClient> log) : IFoodDataProvider
{
    public string SourceName => FoodSources.Usda;

    public async Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ApiKey))
        {
            log.LogWarning("USDA API key not configured; food search limited to cached foods.");
            return [];
        }

        var url = $"foods/search?api_key={Uri.EscapeDataString(o.ApiKey)}&query={Uri.EscapeDataString(query)}" +
                  $"&pageSize={pageSize}&dataType={Uri.EscapeDataString(o.DataTypes)}";
        var response = await http.GetFromJsonAsync<SearchResponse>(url, ct);
        return response?.Foods?.Select(Map).Where(f => f.NutrientsPer100g.ContainsKey(NutrientKind.EnergyKcal)).ToList() ?? [];
    }

    private static ExternalFood Map(UsdaFood f)
    {
        var nutrients = new Dictionary<NutrientKind, double>();
        double? atwaterGeneral = null, atwaterSpecific = null;
        foreach (var n in f.FoodNutrients ?? [])
        {
            if (n.Value is not { } v) continue;
            switch (n.NutrientNumber)
            {
                case "208" when string.Equals(n.UnitName, "KCAL", StringComparison.OrdinalIgnoreCase): nutrients[NutrientKind.EnergyKcal] = v; break;
                case "957" when string.Equals(n.UnitName, "KCAL", StringComparison.OrdinalIgnoreCase): atwaterGeneral = v; break;
                case "958" when string.Equals(n.UnitName, "KCAL", StringComparison.OrdinalIgnoreCase): atwaterSpecific = v; break;
                case "203": nutrients[NutrientKind.Protein] = v; break;
                case "204": nutrients[NutrientKind.Fat] = v; break;
                case "205": nutrients[NutrientKind.Carbohydrate] = v; break;
                case "291": nutrients[NutrientKind.Fibre] = v; break;
            }
        }

        if (!nutrients.ContainsKey(NutrientKind.EnergyKcal) && (atwaterGeneral ?? atwaterSpecific) is { } atwater)
        {
            nutrients[NutrientKind.EnergyKcal] = atwater;
        }

        double? servingGrams = string.Equals(f.ServingSizeUnit, "g", StringComparison.OrdinalIgnoreCase) ? f.ServingSize : null;
        return new ExternalFood(FoodSources.Usda, f.FdcId.ToString(), f.DataType, f.Description ?? "", f.BrandOwner,
            servingGrams, f.HouseholdServingFullText, nutrients);
    }

    private sealed record SearchResponse([property: JsonPropertyName("foods")] List<UsdaFood>? Foods);

    private sealed record UsdaFood(
        [property: JsonPropertyName("fdcId")] long FdcId,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("dataType")] string? DataType,
        [property: JsonPropertyName("brandOwner")] string? BrandOwner,
        [property: JsonPropertyName("servingSize")] double? ServingSize,
        [property: JsonPropertyName("servingSizeUnit")] string? ServingSizeUnit,
        [property: JsonPropertyName("householdServingFullText")] string? HouseholdServingFullText,
        [property: JsonPropertyName("foodNutrients")] List<UsdaNutrient>? FoodNutrients);

    private sealed record UsdaNutrient(
        [property: JsonPropertyName("nutrientNumber")] string? NutrientNumber,
        [property: JsonPropertyName("unitName")] string? UnitName,
        [property: JsonPropertyName("value")] double? Value);
}

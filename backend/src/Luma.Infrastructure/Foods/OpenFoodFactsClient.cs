using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Luma.Infrastructure.Data;
using Luma.Nutrition.FoodLogging;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Foods;

public sealed class OpenFoodFactsOptions
{
    public string SearchUrl { get; set; } = "https://search.openfoodfacts.org/";
    public string ProductUrl { get; set; } = "https://world.openfoodfacts.org/";

    /// <summary>Open Food Facts asks clients to identify themselves. Generic; no personal data.</summary>
    public string UserAgent { get; set; } = "Luma/0.1 (development build)";
}

/// <summary>
/// Open Food Facts: crowdsourced packaged products and barcodes, limited here to products sold in Europe or
/// Brazil. Values are label data entered by contributors — always presented as "not verified".
/// Nutriments are per 100 g (or per 100 ml for drinks). For products sold in Europe, label "carbohydrate"
/// excludes fibre (EU Regulation 1169/2011), so fibre is added to match Luma's convention.
/// </summary>
public sealed partial class OpenFoodFactsClient(HttpClient http, IOptions<OpenFoodFactsOptions> options) : IFoodDataProvider
{
    public string SourceCode => FoodSources.OpenFoodFactsCode;

    /// <summary>EU, EEA, UK, Switzerland and other European markets, plus Brazil.</summary>
    public static readonly HashSet<string> EuropeanCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "en:austria", "en:belgium", "en:bulgaria", "en:croatia", "en:cyprus", "en:czech-republic", "en:denmark", "en:estonia",
        "en:finland", "en:france", "en:germany", "en:greece", "en:hungary", "en:ireland", "en:italy", "en:latvia", "en:lithuania",
        "en:luxembourg", "en:malta", "en:netherlands", "en:poland", "en:portugal", "en:romania", "en:slovakia", "en:slovenia",
        "en:spain", "en:sweden", "en:iceland", "en:liechtenstein", "en:norway", "en:switzerland", "en:united-kingdom",
        "en:andorra", "en:monaco", "en:san-marino", "en:serbia", "en:albania", "en:montenegro", "en:north-macedonia",
        "en:bosnia-and-herzegovina", "en:ukraine", "en:moldova",
    };

    public const string Brazil = "en:brazil";

    private const string Fields = "code,product_name,product_name_en,product_name_pt,product_name_fr,brands,quantity,serving_quantity,serving_size,countries_tags,nutriments";

    public async Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct)
    {
        var url = $"{options.Value.SearchUrl.TrimEnd('/')}/search?q={Uri.EscapeDataString(query)}&page_size={Math.Min(100, pageSize * 3)}&fields={Fields}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(options.Value.UserAgent);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("hits", out var hits)) return [];
        return hits.EnumerateArray().Select(Map).OfType<ExternalFood>().Take(pageSize).ToList();
    }

    public Task<IReadOnlyList<ExternalPortion>> GetPortionsAsync(string sourceFoodId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ExternalPortion>>([]); // the serving size, if any, comes with the product

    public async Task<ExternalFood?> LookupBarcodeAsync(string barcode, CancellationToken ct)
    {
        var url = $"{options.Value.ProductUrl.TrimEnd('/')}/api/v2/product/{Uri.EscapeDataString(barcode)}.json?fields={Fields}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(options.Value.UserAgent);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var root = doc.RootElement;
        if (!root.TryGetProperty("status", out var status) || status.GetInt32() != 1 || !root.TryGetProperty("product", out var product)) return null;
        return Map(product);
    }

    /// <summary>Maps a product, or returns null when it isn't sold in Europe/Brazil or lacks energy per 100.</summary>
    public static ExternalFood? Map(JsonElement p)
    {
        var countries = Strings(p, "countries_tags");
        var european = countries.Any(EuropeanCountries.Contains);
        if (!european && !countries.Contains(Brazil)) return null;

        var code = Str(p, "code");
        var name = Str(p, "product_name_en") is { Length: > 0 } en ? en : Str(p, "product_name");
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) return null;
        if (!p.TryGetProperty("nutriments", out var n)) return null;

        var nutrients = new Dictionary<NutrientKind, double>();
        if (Num(n, "energy-kcal_100g") is not { } kcal) return null;
        nutrients[NutrientKind.EnergyKcal] = Math.Round(kcal, 2);
        if (Num(n, "proteins_100g") is { } protein) nutrients[NutrientKind.Protein] = Math.Round(protein, 3);
        if (Num(n, "fat_100g") is { } fat) nutrients[NutrientKind.Fat] = Math.Round(fat, 3);
        var fibre = Num(n, "fiber_100g");
        if (fibre is { } fb) nutrients[NutrientKind.Fibre] = Math.Round(fb, 3);
        if (Num(n, "carbohydrates_100g") is { } carbs)
        {
            // EU labels exclude fibre from carbohydrate; Luma counts carbohydrate including fibre.
            nutrients[NutrientKind.Carbohydrate] = Math.Round(european ? carbs + (fibre ?? 0) : carbs, 3);
        }

        var quantity = Str(p, "quantity") ?? "";
        var liquid = LiquidQuantity().IsMatch(quantity);
        var serving = Num(p, "serving_quantity");
        var servingText = Str(p, "serving_size");
        var portions = serving is > 0 and < 5000
            ? new[] { new ExternalPortion(servingText is { Length: > 0 } st ? $"1 serving ({st})" : "1 serving", serving.Value) }
            : [];
        var brand = p.TryGetProperty("brands", out var b)
            ? b.ValueKind == JsonValueKind.Array ? string.Join(", ", b.EnumerateArray().Select(x => x.GetString())) : b.GetString()
            : null;
        var localName = Str(p, "product_name_pt") ?? Str(p, "product_name_fr") ?? Str(p, "product_name");
        return new ExternalFood(FoodSources.OpenFoodFactsCode, code!, "Open Food Facts", name!.Trim(), string.IsNullOrWhiteSpace(brand) ? null : brand.Trim(),
            liquid ? BaseUnit.Millilitre : BaseUnit.Gram, code, serving, servingText, nutrients, portions)
        { AlternateName = localName is not null && localName != name ? localName.Trim() : null };
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static double? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble() is var d && d >= 0 ? d : null,
            JsonValueKind.String when double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d >= 0 => d,
            _ => null,
        };
    }

    private static List<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];

    [GeneratedRegex(@"\d\s*(ml|cl|dl|l)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LiquidQuantity();
}

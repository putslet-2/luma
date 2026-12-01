using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Luma.Infrastructure.Data;
using Luma.Nutrition.FoodLogging;
using Microsoft.Extensions.Logging;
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
public sealed partial class OpenFoodFactsClient(HttpClient http, IOptions<OpenFoodFactsOptions> options, ILogger<OpenFoodFactsClient> log) : IFoodDataProvider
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

    private const string Fields = "code,product_name,product_name_en,product_name_pt,product_name_fr,brands,quantity,serving_quantity,serving_size,countries_tags,countries,nutriments";

    /// <summary>Products whose nutriments are fetched per search (one product call each, run in parallel).</summary>
    public const int ProductsPerSearch = 8;

    /// <summary>
    /// Two steps. search.openfoodfacts.org finds the most-scanned matching products sold in Europe or Brazil,
    /// but no longer returns nutriments; the product API then supplies them. (The classic full-text search
    /// still has nutriments but allows only ~10 calls a minute per server and answers 503 beyond that.)
    /// </summary>
    public async Task<IReadOnlyList<ExternalFood>> SearchAsync(string query, int pageSize, CancellationToken ct)
    {
        var limit = Math.Min(pageSize, ProductsPerSearch);
        // Exact words first; only when that finds little, allow one typo or missing accent per word
        // (fuzzy matching on every search would turn "toddy" into the more-scanned "teddy").
        var codes = await SearchCodesAsync(SearchQuery(query, fuzzy: false), limit, ct);
        if (codes.Count < 3)
            codes = codes.Concat(await SearchCodesAsync(SearchQuery(query, fuzzy: true), limit, ct)).Distinct().Take(limit).ToList();

        // Two product calls at a time, stopping at the first rate-limit answer: the product API allows about
        // 100 calls a minute per server, and one failed product shouldn't lose the others.
        var found = new List<ExternalFood>();
        foreach (var pair in codes.Chunk(2))
        {
            var results = await Task.WhenAll(pair.Select(code => TryProductAsync(code, ct)));
            found.AddRange(results.Select(r => r.Food).OfType<ExternalFood>());
            if (results.Any(r => r.RateLimited)) break;
        }

        return found;
    }

    private async Task<List<string>> SearchCodesAsync(string? q, int limit, CancellationToken ct)
    {
        if (q is null) return [];
        var url = $"{options.Value.SearchUrl.TrimEnd('/')}/search?q={Uri.EscapeDataString(q)}&sort_by=-unique_scans_n&page_size={limit}&fields=code";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(options.Value.UserAgent);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array) return [];
        return hits.EnumerateArray().Select(h => Str(h, "code")).OfType<string>().Where(c => c.Length > 0).Distinct().Take(limit).ToList();
    }

    private async Task<(ExternalFood? Food, bool RateLimited)> TryProductAsync(string code, CancellationToken ct)
    {
        try
        {
            return (await LookupBarcodeAsync(code, ct), false);
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning("Open Food Facts product {Code} failed: {Status}", code, (int?)ex.StatusCode);
            return (null, ex.StatusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable);
        }
        catch (Exception ex) when (ex is JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning("Open Food Facts product {Code} failed: {Error}", code, ex.GetType().Name);
            return (null, false);
        }
    }

    /// <summary>The search-a-licious query: the user's words (query-syntax characters removed, one typo or
    /// missing accent allowed), limited to products sold in Europe or Brazil. Null when no words are left.</summary>
    public static string? SearchQuery(string query, bool fuzzy = true)
    {
        var words = QuerySyntax().Replace(query, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !w.Equals("AND", StringComparison.Ordinal) && !w.Equals("OR", StringComparison.Ordinal) && !w.Equals("NOT", StringComparison.Ordinal))
            .ToList();
        if (words.Count == 0) return null;
        var countries = string.Join(" OR ", EuropeanCountries.Append(Brazil).Select(c => $"countries:\"{c}\""));
        // "~1" allows one edit per word, so words typed without accents still match ("requeijao" → "Requeijão").
        return $"{string.Join(' ', words.Select(w => fuzzy && w.Length >= 3 ? w + "~1" : w))} AND ({countries})";
    }

    [GeneratedRegex(@"[+\-&|!(){}\[\]^""~*?:\\/<>=]")]
    private static partial Regex QuerySyntax();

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
        // The product API names the field "countries_tags"; the search API (search-a-licious) names it "countries".
        var countries = Strings(p, "countries_tags").Concat(Strings(p, "countries")).ToHashSet();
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

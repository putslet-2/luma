using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luma.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Luma.Infrastructure.Foods;

/// <summary>
/// Loads packaged products sold in Brazil from an Open Food Facts export (see data/food-datasets/README.md),
/// so brand searches don't depend on the Open Food Facts API and its rate limits. Each line of the file is
/// one product with the export's column names; rows go through <see cref="OpenFoodFactsClient.Map"/>, the
/// same rules as products found online. Runs once per <see cref="Version"/>.
/// </summary>
public sealed class OpenFoodFactsDatasetImporter(LumaDbContext db, TimeProvider clock, ILogger<OpenFoodFactsDatasetImporter> log)
{
    public const string FileName = "openfoodfacts_brazil_2026_12_01.jsonl.gz";
    public const string Version = "openfoodfacts-br-2026-12-01";
    private const int BatchSize = 2000;

    public async Task<int> ImportAsync(string path, CancellationToken ct, string version = Version)
    {
        var source = await db.FoodSources.SingleAsync(s => s.Id == FoodSources.OpenFoodFactsId, ct);
        if (source.DatasetVersion == version) return 0;

        // Products already cached from online searches keep their row; only new codes are added.
        var known = (await db.Foods.AsNoTracking().Where(f => f.FoodSourceId == FoodSources.OpenFoodFactsId)
            .Select(f => f.SourceFoodId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var now = clock.GetUtcNow();
        var added = 0;
        var pending = 0;
        foreach (var product in Read(path))
        {
            if (!known.Add(product.SourceFoodId)) continue;
            db.Foods.Add(ToFood(product, now));
            added++;
            if (++pending < BatchSize) continue;
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            pending = 0;
        }

        db.FoodSources.Attach(source);
        source.DatasetVersion = version;
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        log.LogInformation("Imported {Count} Open Food Facts products ({Version}).", added, version);
        return added;
    }

    /// <summary>Products from the export file that pass the same checks as online results.</summary>
    public static IEnumerable<ExternalFood> Read(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            JsonObject row;
            try { row = JsonNode.Parse(line)!.AsObject(); }
            catch (JsonException) { continue; }
            if (Map(row) is { } food) yield return food;
        }
    }

    /// <summary>Turns an export row (flat columns, comma-separated tags) into the API's product shape.</summary>
    public static ExternalFood? Map(JsonObject row)
    {
        string S(string k) => row[k]?.GetValue<string>() ?? "";
        var nutriments = new JsonObject();
        foreach (var k in new[] { "energy-kcal_100g", "proteins_100g", "carbohydrates_100g", "fat_100g", "fiber_100g" })
            if (double.TryParse(S(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) nutriments[k] = v;
        var product = new JsonObject
        {
            ["code"] = S("code"),
            ["product_name"] = S("product_name"),
            ["brands"] = S("brands"),
            ["quantity"] = S("quantity"),
            ["serving_size"] = S("serving_size"),
            ["countries_tags"] = new JsonArray(S("countries_tags").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["nutriments"] = nutriments,
        };
        if (double.TryParse(S("serving_quantity"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var serving))
            product["serving_quantity"] = serving;
        if (S("product_name_pt") is { Length: > 0 } pt) product["product_name_pt"] = pt;
        using var doc = JsonDocument.Parse(product.ToJsonString());
        var food = OpenFoodFactsClient.Map(doc.RootElement);
        // Export rows with absurd values (typing errors on the label data) are left out.
        return food is not null && food.NutrientsPer100.TryGetValue(NutrientKind.EnergyKcal, out var kcal) && kcal is >= 0 and <= 950 ? food : null;
    }

    private static Food ToFood(ExternalFood ext, DateTimeOffset now)
    {
        static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
        var food = new Food
        {
            FoodSourceId = FoodSources.OpenFoodFactsId, SourceFoodId = ext.SourceFoodId, SourceDataType = ext.DataType,
            Name = Cut(ext.Name, 300), AlternateName = ext.AlternateName is { } a ? Cut(a, 300) : null,
            Brand = ext.Brand is { } b ? Cut(b, 200) : null, BaseUnit = ext.BaseUnit,
            Barcode = ext.Barcode is { } bc && bc.Length <= 32 ? bc : null,
            ServingSizeGrams = ext.ServingSize, ServingDescription = ext.ServingDescription,
            RetrievedAt = now, CreatedAt = now, UpdatedAt = now,
            PortionsRetrievedAt = now, // the serving size comes with the product; there is nothing more to fetch
        };
        foreach (var (kind, amount) in ext.NutrientsPer100) food.Nutrients.Add(new FoodNutrient { Nutrient = kind, AmountPer100g = amount });
        foreach (var p in ext.Portions) food.Portions.Add(new FoodPortion { Description = Cut(p.Description, 200), AmountInBaseUnit = p.AmountInBaseUnit });
        return food;
    }
}

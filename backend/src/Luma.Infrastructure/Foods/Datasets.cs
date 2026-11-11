using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Luma.Infrastructure.Data;
using Luma.Nutrition.FoodLogging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Foods;

/// <summary>A food row from an official composition table, per 100 g of edible portion.</summary>
public sealed record DatasetFood(
    string SourceFoodId, string Name, string? AlternateName, string DataType, IReadOnlyDictionary<NutrientKind, double> NutrientsPer100);

public sealed record DatasetValue(double? Value, bool Trace);

/// <summary>Reads cell text from the first-level worksheets of an .xlsx file. Enough for flat data tables.</summary>
public static class XlsxReader
{
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static IEnumerable<Dictionary<string, string>> ReadRows(string path, int sheet = 1)
    {
        using var zip = ZipFile.OpenRead(path);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var s = ss.Open();
            shared.AddRange(XDocument.Load(s).Root!.Elements(M + "si").Select(si => string.Concat(si.Descendants(M + "t").Select(t => t.Value))));
        }

        var entry = zip.GetEntry($"xl/worksheets/sheet{sheet}.xml") ?? throw new InvalidDataException($"Sheet {sheet} not found in {path}.");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream);
        reader.MoveToContent();
        while (!reader.EOF)
        {
            // XNode.ReadFrom leaves the reader ON the next node, so only call Read() when we didn't consume a row;
            // otherwise every second row would be skipped.
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row" || reader.NamespaceURI != M.NamespaceName)
            {
                reader.Read();
                continue;
            }

            var row = new Dictionary<string, string>();
            var rowXml = (XElement)XNode.ReadFrom(reader);
            foreach (var c in rowXml.Elements(M + "c"))
            {
                var column = new string((c.Attribute("r")?.Value ?? "").TakeWhile(char.IsLetter).ToArray());
                var type = c.Attribute("t")?.Value;
                var text = type switch
                {
                    "s" when c.Element(M + "v") is { } v => shared[int.Parse(v.Value, CultureInfo.InvariantCulture)],
                    "inlineStr" => string.Concat(c.Descendants(M + "t").Select(t => t.Value)),
                    _ => c.Element(M + "v")?.Value,
                };
                if (text is not null) row[column] = text;
            }

            yield return row;
        }
    }
}

public static class DatasetParsing
{
    /// <summary>
    /// Parses a composition-table cell. Decimal comma or point. "traces"/"Tr" and "&lt; x" (below the
    /// quantification limit) count as 0 and are flagged as traces. "-", "NA", "*" and blanks are missing
    /// (null) — never estimated.
    /// </summary>
    public static DatasetValue Parse(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0 || s is "-" or "NA" or "*" or "ND") return new(null, false);
        if (s.Equals("traces", StringComparison.OrdinalIgnoreCase) || s.Equals("Tr", StringComparison.OrdinalIgnoreCase) || s.StartsWith('<'))
            return new(0, true);
        return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0
            ? new(v, false)
            : new(null, false);
    }
}

/// <summary>
/// Ciqual 2025 (ANSES). Values come from the .xlsx table (French names); English names from alim.xml.
/// Ciqual "Glucides" is available carbohydrate EXCLUDING fibre (EU convention). Luma's targets count
/// carbohydrate including fibre, so stored carbohydrate = glucides + fibre when both are reported.
/// </summary>
public static class CiqualParser
{
    public const string Version = "2025-11-03";

    public static IEnumerable<DatasetFood> Parse(string xlsxPath, string alimXmlPath)
    {
        var english = XDocument.Load(alimXmlPath).Root!.Elements("ALIM")
            .ToDictionary(a => a.Element("alim_code")!.Value.Trim(), a => a.Element("alim_nom_eng")?.Value.Trim());

        var rows = XlsxReader.ReadRows(xlsxPath).GetEnumerator();
        if (!rows.MoveNext()) yield break;
        var header = rows.Current;
        string Col(string startsWith) => header.First(h => Normalise(h.Value).StartsWith(startsWith, StringComparison.OrdinalIgnoreCase)).Key;
        var cCode = Col("alim_code");
        var cName = Col("alim_nom_fr");
        var cKcal = header.First(h => Normalise(h.Value).StartsWith("Energie, Règlement UE") && h.Value.Contains("kcal")).Key;
        var cProtein = Col("Protéines, N x facteur de Jones");
        var cCarb = Col("Glucides");
        var cFat = Col("Lipides");
        var cFibre = Col("Fibres alimentaires");

        while (rows.MoveNext())
        {
            var r = rows.Current;
            if (!r.TryGetValue(cCode, out var code) || !r.TryGetValue(cName, out var nameFr)) continue;
            code = code.Trim();
            var kcal = DatasetParsing.Parse(r.GetValueOrDefault(cKcal));
            if (kcal.Value is null) continue; // without energy the food is not usable for tracking

            var nutrients = new Dictionary<NutrientKind, double> { [NutrientKind.EnergyKcal] = kcal.Value.Value };
            var protein = DatasetParsing.Parse(r.GetValueOrDefault(cProtein)).Value;
            var fat = DatasetParsing.Parse(r.GetValueOrDefault(cFat)).Value;
            var glucides = DatasetParsing.Parse(r.GetValueOrDefault(cCarb)).Value;
            var fibre = DatasetParsing.Parse(r.GetValueOrDefault(cFibre)).Value;
            if (protein is { } p) nutrients[NutrientKind.Protein] = p;
            if (fat is { } f) nutrients[NutrientKind.Fat] = f;
            if (fibre is { } fb) nutrients[NutrientKind.Fibre] = fb;
            if (glucides is { } g) nutrients[NutrientKind.Carbohydrate] = Math.Round(g + (fibre ?? 0), 3);

            var nameEn = english.GetValueOrDefault(code);
            yield return new DatasetFood(code, string.IsNullOrWhiteSpace(nameEn) ? nameFr.Trim() : nameEn!, nameFr.Trim(), "Ciqual", nutrients);
        }
    }

    private static string Normalise(string s) => string.Join(' ', s.Split(['\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// TACO 4ª edição (NEPA/UNICAMP). Sheet 1, columns: A number, B description, D energy (kcal),
/// F protein, G lipids, I carbohydrate (by difference, includes fibre), J dietary fibre.
/// </summary>
public static class TacoParser
{
    public const string Version = "4a-2011";

    public static IEnumerable<DatasetFood> Parse(string xlsxPath)
    {
        foreach (var r in XlsxReader.ReadRows(xlsxPath))
        {
            if (!r.TryGetValue("A", out var number) || !int.TryParse(number.Trim(), out var id) || !r.TryGetValue("B", out var name)) continue;
            var kcal = DatasetParsing.Parse(r.GetValueOrDefault("D"));
            if (kcal.Value is null) continue;
            var nutrients = new Dictionary<NutrientKind, double> { [NutrientKind.EnergyKcal] = Math.Round(kcal.Value.Value, 2) };
            void Add(string col, NutrientKind kind)
            {
                if (DatasetParsing.Parse(r.GetValueOrDefault(col)).Value is { } v) nutrients[kind] = Math.Round(v, 3);
            }

            Add("F", NutrientKind.Protein);
            Add("G", NutrientKind.Fat);
            Add("I", NutrientKind.Carbohydrate);
            Add("J", NutrientKind.Fibre);
            yield return new DatasetFood(id.ToString(CultureInfo.InvariantCulture), name.Trim(), null, "TACO", nutrients);
        }
    }
}

public sealed class FoodDatasetOptions
{
    /// <summary>Folder with the official dataset files (see backend/data/food-datasets/README.md).</summary>
    public string Path { get; set; } = "../../data/food-datasets";
    public bool ImportOnStartup { get; set; } = true;
}

/// <summary>Loads Ciqual and TACO into the food table once per dataset version.</summary>
public sealed class FoodDatasetImporter(LumaDbContext db, IOptions<FoodDatasetOptions> options, TimeProvider clock, ILogger<FoodDatasetImporter> log)
{
    public async Task ImportAllAsync(string contentRoot, CancellationToken ct)
    {
        var dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(contentRoot, options.Value.Path));
        string F(string name) => System.IO.Path.Combine(dir, name);

        if (File.Exists(F("ciqual_2025_11_03.xlsx")) && File.Exists(F("ciqual_alim_2025_11_03.xml")))
            await ImportAsync(FoodSources.CiqualId, CiqualParser.Version, () => CiqualParser.Parse(F("ciqual_2025_11_03.xlsx"), F("ciqual_alim_2025_11_03.xml")), ct);
        else
            log.LogWarning("Ciqual dataset files not found in {Dir}; skipping.", dir);

        if (File.Exists(F("taco_4a_edicao.xlsx")))
            await ImportAsync(FoodSources.TacoId, TacoParser.Version, () => TacoParser.Parse(F("taco_4a_edicao.xlsx")), ct);
        else
            log.LogWarning("TACO dataset file not found in {Dir}; skipping.", dir);
    }

    public async Task<int> ImportAsync(Guid sourceId, string version, Func<IEnumerable<DatasetFood>> rows, CancellationToken ct)
    {
        var source = await db.FoodSources.SingleAsync(s => s.Id == sourceId, ct);
        if (source.DatasetVersion == version) return 0;

        var existing = await db.Foods.Include(f => f.Nutrients).Where(f => f.FoodSourceId == sourceId).ToDictionaryAsync(f => f.SourceFoodId, ct);
        var now = clock.GetUtcNow();
        var count = 0;
        foreach (var row in rows())
        {
            if (!existing.TryGetValue(row.SourceFoodId, out var food))
            {
                food = new Food { FoodSourceId = sourceId, SourceFoodId = row.SourceFoodId, Name = row.Name };
                db.Foods.Add(food);
                existing[row.SourceFoodId] = food;
            }

            food.Name = Truncate(row.Name, 300);
            food.AlternateName = row.AlternateName is null ? null : Truncate(row.AlternateName, 300);
            food.SourceDataType = row.DataType;
            food.BaseUnit = BaseUnit.Gram;
            food.RetrievedAt = now;
            food.PortionsRetrievedAt = now; // these tables have no standard portions; never query a remote API for them
            foreach (var (kind, amount) in row.NutrientsPer100)
            {
                var n = food.Nutrients.SingleOrDefault(x => x.Nutrient == kind);
                if (n is null) food.Nutrients.Add(new FoodNutrient { Nutrient = kind, AmountPer100g = amount });
                else n.AmountPer100g = amount;
            }

            count++;
        }

        source.DatasetVersion = version;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Imported {Count} foods from {Source} {Version}.", count, source.Name, version);
        return count;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

# Official food composition datasets

The API imports these files into `nutrition.foods` at startup (once per dataset version). They are the
primary, verified nutrition sources for Luma. Packaged products sold in Brazil come from an Open Food Facts
export (below); Open Food Facts is also searched online for other products, and USDA FoodData Central is the
online fallback.

## Ciqual 2025 — France (Europe)

| File | Content |
|---|---|
| `ciqual_2025_11_03.xlsx` | Composition table (French names, all nutrients per 100 g) |
| `ciqual_alim_2025_11_03.xml` | Food list with English names (`alim_nom_eng`) |

- Publisher: Anses (French Agency for Food, Environmental and Occupational Health & Safety)
- Version: Table Ciqual 2025, files dated 2025-11-03, published 2025-11-19
- Source: https://entrepot.recherche.data.gouv.fr/dataset.xhtml?persistentId=doi:10.57745/RDMHWY
- Licence: Licence Ouverte / Open Licence 2.0 (Etalab) — reuse allowed with attribution
- Attribution shown in the app: "Anses. Table de composition nutritionnelle des aliments Ciqual 2025."

## TACO 4ª edição — Brazil

| File | Content |
|---|---|
| `taco_4a_edicao.xlsx` | Composition table, Portuguese names, per 100 g edible portion (sheet 1) |

- Publisher: NEPA — Núcleo de Estudos e Pesquisas em Alimentação, UNICAMP
- Version: Tabela Brasileira de Composição de Alimentos, 4ª edição revisada e ampliada (2011)
- Source: https://www.nepa.unicamp.br/taco/ (file: https://www.nepa.unicamp.br/arquivo/uploads/taco-4a-edicao/taco-4a-edicao-2/)
- Terms: the publication states "É permitida a reprodução total ou parcial do material, desde que seja citada a fonte"
  (reproduction allowed when the source is cited)
- Attribution shown in the app: "NEPA/UNICAMP. Tabela Brasileira de Composição de Alimentos (TACO), 4ª edição."

## Open Food Facts — packaged products sold in Brazil

| File | Content |
|---|---|
| `openfoodfacts_brazil_2026_12_01.jsonl.gz` | One product per line: products whose `countries_tags` include `en:brazil` and that have energy per 100 g |

- Publisher: Open Food Facts (crowdsourced label data — shown in the app as "not verified")
- Version: CSV export `en.openfoodfacts.org.products.csv.gz` of 2026-12-01, filtered for Brazil
- Source: https://world.openfoodfacts.org/data
- Licence: Open Database License (ODbL) for the database; contents under the Database Contents License
- Attribution shown in the app: "Open Food Facts" on every product
- Imported in the background after startup by `OpenFoodFactsDatasetImporter`, once per version; rows go through
  the same checks as online results (Europe/Brazil, energy present) and energy above 950 kcal/100 g is dropped.
- To refresh: download the export, keep rows with `en:brazil` and `energy-kcal_100g`, save with a new date and
  update `OpenFoodFactsDatasetImporter.FileName` and `Version`.

## How values are read

| | Ciqual | TACO |
|---|---|---|
| Energy | "Energie, Règlement UE N° 1169/2011 (kcal/100 g)" | "Energia (kcal)" |
| Protein | "Protéines, N x facteur de Jones" | "Proteína" |
| Fat | "Lipides" | "Lipídeos" |
| Carbohydrate | **"Glucides" + "Fibres alimentaires"** (Glucides excludes fibre) | "Carboidrato" (by difference, includes fibre) |
| Fibre | "Fibres alimentaires" | "Fibra Alimentar" |

- "traces", "Tr" and "< x" (below the quantification limit) are stored as 0.
- "-", "NA", "*" and empty cells are missing and never estimated. Foods without energy are skipped.

## Updating

Replace the files, update the file names and `Version` constants in
`src/Luma.Infrastructure/Foods/Datasets.cs`, and restart the API. The importer reloads a source when its
version changes. Logged meals keep their own nutrient snapshot, so history is unaffected.

# Balanced Macro Personalization Engine — calculation documentation

Spec: *LUMA — Balanced Macro Personalization Engine, Implementation Specification v1.1*.
Engine: `Luma.Nutrition` · calculation version **1.4.0** · rule set **2026.11.4-draft** (not clinically reviewed).

Code: [`MacroCalculator.cs`](../../src/Luma.Nutrition/MacroCalculator.cs) (called by
`NutritionCalculationService` step 10) · rules: [`NutritionRuleSet.cs`](../../src/Luma.Nutrition/NutritionRuleSet.cs) ·
result: `MacroCalculationResult` in [`Models.cs`](../../src/Luma.Nutrition/Models.cs) ·
tests: [`BalancedMacroEngineTests.cs`](../../tests/Luma.Nutrition.Tests/BalancedMacroEngineTests.cs),
[`BalancedMacroApiTests.cs`](../../tests/Luma.Api.IntegrationTests/BalancedMacroApiTests.cs).

The audit that preceded this work is in [01-audit.md](01-audit.md).

## 1. Where macros sit in the pipeline

Energy is calculated first and is **independent of the macro style, exercise type and reference weight**:
validation → safety questionnaire → referral rules → missing data → goal safety → BMR × activity → goal
adjustment → accepted review adjustment → floor → rounding to 10 kcal → range. Only an `Approved` result reaches the
macro step; every other status returns `macros: null`.

## 2. Inputs

| Input | Source | Use |
|---|---|---|
| Daily calories | engine | basis of every share |
| Age | date of birth | older-adult protein increment |
| Current weight, height | profile | BMI, reference weight |
| Reference weight (optional) | profile `measurements.referenceWeightKg` / `referenceWeightLb` | protein basis when given |
| Activity level | profile | energy only (unchanged) |
| Exercise type, sessions/week (optional) | profile `exerciseType`, `exerciseSessionsPerWeek` | protein increment |
| Goal, safety flags | profile | gate before the macro step |
| Macro style (preference) | profile `macroPreference`, default **Balanced** | starting point inside validated ranges |

Preferences never change energy, floors, ranges or safety rules (`Preferences_DoNotChangeEnergyOrSafety`).

## 3. Protein

```
reference weight =
    provided reference weight                         if given (validated, §7)
    current weight                                    if BMI ≤ 30
    w(BMI 25) + 0.25 × (current − w(BMI 25))          if BMI > 30   (adjusted body weight; never current weight)
  rounded to 0.1 kg

factor (g/kg) = preference base, raised to 1.6 for the body recomposition goal
              + 0.2   if age ≥ 65
              + exercise increment if sessions/week ≥ 2:  Endurance 0.1 · Mixed 0.2 · Strength 0.3
applied factor = clamp(factor, 1.2, 2.2)   (maximum 1.6 before 2026.11.4)
protein g      = round(reference weight × applied factor)
```

| Preference | Base g/kg | Fat % energy |
|---|---|---|
| **Balanced (default)** | 2.2 | 30 % |
| Higher protein | 2.2 | 30 % |
| Lower carbohydrate | 2.2 | 35 % |
| Higher carbohydrate | 2.2 | 25 % |

Since rule set 2026.11.2 protein starts at the top of the validated range for everyone (2.2 g/kg since 2026.11.4), so
age and exercise increments no longer raise the applied factor.
With obesity protein remains per kg of the **adjusted** weight, never the current weight.

**Review path above the maximum** (inactive since 2026.11.4, where the review maximum equals the 2.2 maximum; the
item is only produced when `ProteinGramsPerKgMaximumWithReview` is configured above the maximum). If the personalised factor exceeds 1.6 *because of exercise*, the result carries
`proteinReview { suggestedGramsPerKg = min(factor, 2.0), suggestedProteinGrams }` and the flag
`protein_review_available`. The applied factor stays 1.6; nothing above it is applied without professional review.
If the excess comes only from age + preference (no training), protein is limited to 1.6 with
`protein_limited_to_validated_maximum` and no review item.

Stored with every calculation (`macros.proteinBasis`, persisted in `health.nutrition_calculation_history.result_json`):
`referenceWeightKg`, `method` (`CurrentWeight` / `AdjustedBodyWeight` / `Provided`), `baseGramsPerKg`,
`personalisedGramsPerKg`, `appliedGramsPerKg` (grams ÷ reference weight, 2 dp) and `rationale` (explanation codes).

## 4. Fat

```
fat g = round(kcal × fat share / 9)        default share 30 %, validated 20–35 %
```

## 5. Carbohydrate (remainder) and the EFSA reference

```
carb g = round((kcal − 4 × protein g − 9 × fat g) / 4)
carb % = 4 × carb g / kcal                 reference: 45–60 % (EFSA), used as a reference only
```

Bounds in grams: `carbMin = ceil(kcal × 0.45 / 4)`, `carbMax = floor(kcal × 0.60 / 4)`.

| Situation | What happens | `referenceStatus` |
|---|---|---|
| carb inside the reference | nothing | `WithinReference` |
| outside, alternatives allowed (`AllowValidatedAlternativeDistribution = true`) | flag `carbohydrate_below_reference` / `_above_reference`, then **a.** move fat towards the bound, never outside 20–35 %; **b.** if still outside, move protein towards the bound, never outside 1.2–1.6 g/kg. Each step adds `macro_alternative_fat` / `macro_alternative_protein` with from/to values and is listed in `alternativesApplied`. | `AdjustedWithinRules` if now inside |
| still outside, or alternatives disabled | grams kept as computed (never forced into range); `isPrescriptive = false`, `professionalReviewRecommended = true`, flag `professional_review_recommended`, explanation `macros_non_prescriptive`; the app shows "reference only, not targets" and the coach must not present them as targets | `OutsideReference` |

Calories stay `Approved` in all three cases. Example: 1470 kcal with 120 g protein (1.6 g/kg) and 30 % fat leaves
carbohydrate at 37 %; fat moves to 36 g (22 %), carbohydrate becomes 167 g (45.4 %).

## 6. Fibre

`fibre g = 25` per day (`FibreGramsPerDay`), independent of energy and of the three macros. It is reported next to
them and tracked separately. The carbohydrate grams are *total* carbohydrate (US label convention, 4 kcal/g incl.
fibre), so the energy check uses only protein, fat and carbohydrate.

## 7. Validation (no target is produced, `InvalidInput`)

| Field | Code | Rule |
|---|---|---|
| `referenceWeight` | `out_of_range` | not 30–300 kg, or NaN |
| `referenceWeight` | `implausible_for_height` | BMI of the reference weight outside 18.5–30 |
| `referenceWeight` | `must_be_below_current_weight_with_obesity` | BMI > 30 and reference ≥ current weight |
| `exerciseSessionsPerWeek` | `out_of_range` | < 0 or > 14 (the API also returns 400 for this) |
| `exerciseType` | `required_with_exercise_sessions` | sessions > 0 with no type or `None` (unsupported combination) |
| `macroPreference` | `distribution_outside_validated_range` | configured base factor or fat share outside the validated ranges, or incoherent ranges (unsupported combination) |
| `macroPreference` | `no_distribution_configured` | style has no rule |
| `measurements` | `mixed_unit_systems` | `referenceWeightLb` with metric, or `referenceWeightKg` with imperial |

Missing optional inputs (reference weight, exercise) are never guessed: the engine derives the reference weight
and skips the exercise increment (`protein_exercise_frequency_missing` when a type has no frequency).

## 8. Rounding and energy consistency

- Calories: nearest 10 kcal (unchanged).
- Grams: half away from zero (`MacroCalculator.RoundGrams`; 106.5 → 107). Where a bound must hold, the alternative
  steps use floor/ceiling so fat and protein never leave their ranges and carbohydrate lands inside the reference.
- Reference weight 0.1 kg; percentages 0.1 %; g/kg 0.01.
- Because carbohydrate is computed last from the rounded protein and fat grams, `4P + 4C + 9F` is within **±2 kcal**
  of the target for every approved result (tested over 576 profile combinations).

## 9. Versioned rules

All values above live in `NutritionRuleSet` (configuration section `NutritionRules`) and are stored with each
calculation as `ruleSetVersion`.

| Rule | 2026.11.0-draft (calc 1.0.0) | 2026.11.1-draft (calc 1.1.0) |
|---|---|---|
| Protein | 1.0–1.6 g/kg by style, capped at 35 % energy | 1.2–1.6 g/kg validated range; age/exercise personalisation; review path to 2.0 for active users; no energy cap |
| Higher carbohydrate style | 1.0 g/kg, 25 % fat | 1.2 g/kg, 25 % fat |
| Lower carbohydrate style | 1.4 g/kg, 40 % fat, min 100 g carb | 1.4 g/kg, 35 % fat |
| Reference weight | adjusted above BMI 30 (not stored) | same formula, or a validated provided weight; method and value stored |
| Carbohydrate check | ≥ 130 g (fat lowered to ≥ 20 %) | EFSA 45–60 % reference; fat then protein alternatives inside ranges; otherwise non-prescriptive |
| Fibre | 14 g / 1000 kcal, capped at carbohydrate | 25 g/day, separate |
| Gram rounding | banker's | half away from zero |
| Weekly review | ≥ 4 weigh-in days (hard-coded) | `MinimumWeighInDaysForTrend = 4` (configurable) |

**2026.11.2-draft (calc 1.2.0):** protein starts at 1.6 g/kg for Balanced, Higher protein and Lower carbohydrate,
1.4 g/kg for Higher carbohydrate (was 1.2 / 1.6 / 1.4 / 1.2). New goal *body recomposition*: deficit min(7.5 % TDEE,
250 kcal) with all weight-loss safety rules, protein 1.6 g/kg (`RecompositionProteinGramsPerKg`, must sit in the
validated range), and a weekly review that never cuts calories for a steady weight (only adds when losing too fast).
Note: Higher protein (Premium) now starts at the same protein as Balanced — the styles differ only in fat/carbohydrate
until the Premium styles are redesigned.

**2026.11.3-draft (calc 1.3.0):** body recomposition deficit min(10 % TDEE, 300 kcal) — the common "slow weight loss"
setting. Fat minimum 0.5 g/kg reference weight (`FatMinimumGramsPerKg`): fat is raised to it when the share of energy
gives less, and validated alternatives never lower fat below it (protein then moves inside its own range instead).

**2026.11.4-draft (calc 1.4.0):** protein 2.2 g/kg of reference weight for every style and goal
(`ProteinGramsPerKgMaximum` = `ProteinGramsPerKgMaximumWithReview` = `RecompositionProteinGramsPerKg` = 2.2), so the
review path above the maximum no longer appears. Weight-loss deficit min(20 % TDEE, 500 kcal) (was 15 %); floors
unchanged. Effect (survey of 4,200 adult profiles, Balanced, BMI 20–40): at 2.2 g/kg carbohydrate often falls under
45 %, so fat is lowered first (most weight-loss targets show `AdjustedWithinRules`); protein stays ≥ 2.1 g/kg for
70 % of weight-loss targets, 84 % of recomposition and 94–99 % for maintain/gain; under 1.6 g/kg for 5 % of
weight-loss targets. It is lowered most (to 1.3–1.9)
for small, older, sedentary people — mostly women — on low-calorie targets. The protein range is still a draft and
not clinically reviewed. Accounts keep their stored targets until the profile is saved or recalculated.

Results stored before 1.1.0 have no `macros` object; their explanation codes (`macro_split`,
`protein_uses_adjusted_weight`, …) still render. A profile save or a recalculation upgrades them.

## 10. Weekly review and the AI Coach

- The weekly review is unchanged in logic: data quality first (same-day averaging, outliers, consistent weeks),
  a trend needs ≥ 4 weigh-in days and 3 consistent weeks, never a single weigh-in, and nothing changes without the
  user's confirmation. Every proposal is re-run through the engine, so its target carries the new macro split
  (protein follows the reference weight, not calories).
- The coach receives `officialMacros`, a read-only projection of the validated `MacroCalculationResult` (strategy,
  grams, shares, applied g/kg, reference-weight *method*, status, prescriptive flag, flags — not the reference weight
  in kg). Its system prompt forbids recalculating or proposing other amounts, requires non-prescriptive macros to be
  described as references, and allows mentioning the protein review only as something a professional can review.

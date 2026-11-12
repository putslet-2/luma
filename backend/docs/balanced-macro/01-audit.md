# Balanced Macro Personalization Engine (spec v1.1) — audit of the existing engine

Written **before** any implementation, as the spec requires. Baseline: commit `3d4c053`, calculation version
`1.0.0`, rule set `2026.11.0-draft`, review version `1.0.0`.

Goal of the audit: list what already exists, what can be reused unchanged, what must be extended, and what
is missing — so the v1.1 work extends the Nutrition Engine instead of duplicating it.

## 1. What exists

| Component | Where | What it does today |
|---|---|---|
| `INutritionCalculationService` / `NutritionCalculationService` | `Luma.Nutrition/NutritionCalculationService.cs` | Pure, I/O-free pipeline: validate → safety questionnaire → referral flags/age → missing data → goal safety (BMI, target BMI, age) → Mifflin-St Jeor BMR × activity factor → goal deficit/surplus → accepted review adjustment → floor → rounding → range → macros. Returns `NutritionCalculationResult` with status, version, rule-set version, inputs and explanation codes. |
| `MacroCalculator` | `Luma.Nutrition/MacroCalculator.cs` | Protein = g/kg × reference weight (adjusted body weight above BMI 30), capped at 35 % energy; fat = % energy; carbohydrate = remainder computed last from rounded grams; fat lowered (not below 20 %) to reach a 130 g carbohydrate minimum; fibre 14 g/1000 kcal. Returns only four integers (`MacroTargets`). |
| `NutritionRuleSet` | `Luma.Nutrition/NutritionRuleSet.cs` | Versioned, configuration-bound (`NutritionRules` section) thresholds, including `MacroDistributions` per `MacroPreference` and `ClinicallyReviewed` flag. |
| `Models.cs` | `Luma.Nutrition/Models.cs` | `NutritionProfile` (all physiological fields nullable — missing is never guessed), `NutritionCalculationRequest`, `NutritionTargetValues`, `EnergyEstimates`, `NutritionCalculationResult`, `ValidationError`. |
| `Enums.cs` | `Luma.Nutrition/Enums.cs` | `MacroPreference` (Balanced default, HigherProtein, LowerCarbohydrate, HigherCarbohydrate), `SafetyFlag`, `SafetyStatus`, `DietaryPattern`, `ActivityLevel`, `PrimaryGoal`. |
| `ExplanationItem` / `ExplanationText` | `Luma.Nutrition/Explanations.cs` | Language-neutral codes + EN/pt-BR templates; a test enforces that every emitted code has both texts. |
| `UnitConversion` / `MeasurementNormalizer` | `Luma.Nutrition/Units.cs` | Exact lb/kg and in/cm factors, rejects mixed systems and NaN. |
| `WeeklyProgressReviewService` | `Luma.Nutrition/WeeklyProgressReviewService.cs` | Data-quality first (same-day averaging, outlier exclusion, consistent weeks), least-squares trend, ≥3 consistent weeks, wellbeing guard, every proposal re-run through the engine, `RequiresUserConfirmation`. |
| `NutritionTargetService` | `Luma.Api/Application/NutritionTargetService.cs` | Profile → engine → `CalculationHistory` (`InputsJson`, `ResultJson`, versions) → current `NutritionTarget`; `GetCurrentAsync` rebuilds the response from `ResultJson`; `ToResponse` renders explanations. |
| `WeeklyReviewService` (API) | `Luma.Api/Application/WeeklyReviewService.cs` | Stores reviews; accept re-validates with the engine and returns 409 if outdated; reject keeps the target. |
| `CoachService` | `Luma.Api/Application/CoachService.cs` | Builds a minimised, backend-validated `CoachContext` (official targets, remaining today, explanations, latest review) and a system prompt forbidding target changes. |
| Persistence | `Luma.Infrastructure/Data/Entities.cs` | `UserProfile` (no reference weight / exercise fields), `NutritionTarget` (integers), `NutritionCalculationHistory` (encrypted JSON). |

## 2. Reuse decisions

| Spec requirement | Existing support | Decision |
|---|---|---|
| Balanced is the default strategy | `MacroPreference.Balanced` is the enum and profile default | **Reuse.** |
| No fixed macro percentages | Protein is already g/kg; carbohydrate already the remainder; fat is % (spec allows that) | **Reuse the order of operations** in `MacroCalculator`; rewrite its internals. |
| Protein 1.2–1.6 g/kg of a reference weight | Per-preference g/kg (1.0–1.6); adjusted weight above BMI 30 | **Extend:** add validated range (`ProteinGramsPerKgMinimum/Maximum`), personalization (age, exercise), active-user review path above 1.6, user/professional-provided reference weight with validation. HigherCarbohydrate's 1.0 g/kg is below the spec range and must change. |
| Never use current weight with obesity | Adjusted body weight above BMI 30 | **Reuse the formula**; make the method explicit and stored. Reject a provided reference weight equal to (or above) current weight when BMI > 30. |
| Store reference weight, factor, rationale | Only an explanation code `protein_uses_adjusted_weight` | **Extend:** new `ProteinBasis` stored inside the result (→ `CalculationHistory.ResultJson`, no new table). |
| Fat 30 % default, 20–35 % | 30 % default; LowerCarbohydrate uses 40 % (outside range) | **Extend:** validated range on the rule set; LowerCarbohydrate moves to 35 %. |
| Carbohydrate = remainder, validated 45–60 % (EFSA) | Remainder exists; validation is a 130 g minimum | **Replace** the 130 g minimum with an EFSA %-of-energy reference check, flags, bounded alternatives inside the validated ranges, and a non-prescriptive outcome when no alternative fits. Remove silent caps (the 35 % protein cap). |
| Fibre 25 g/day, tracked separately | 14 g/1000 kcal, clipped to carbohydrate | **Replace** with `FibreGramsPerDay = 25`, independent of energy and of the three macros. |
| Personalization inputs | Age, weight, height, activity, goal, flags, preference exist | **Extend** `NutritionProfile`/`UserProfile`/profile API with `ReferenceWeightKg`, `ExerciseType`, `ExerciseSessionsPerWeek`. |
| Preferences must not change physiological requirements | Preferences change protein g/kg outside the range | **Constrain:** preferences only choose a starting point *inside* validated ranges; energy, floors and safety are preference-independent (already true). |
| Weekly review: data quality first, never one weigh-in, confirmation | Already implemented | **Reuse.** Add an explicit minimum number of weigh-in days for a trend and tests; proposals already carry the full engine result, so they now carry the new macros too. |
| Coach consumes validated result, cannot modify targets | Coach reads official integers; prompt forbids changes | **Extend:** pass the validated `MacroCalculationResult` (basis, flags, prescriptive or not) and tell the coach to describe non-prescriptive macros as references only. |
| Versioned rules | `NutritionRuleSet.Version` | **Reuse;** bump to `2026.11.1-draft` and calculation version to `1.1.0`. |
| Unit conversion | `UnitConversion`, `MeasurementNormalizer` | **Reuse;** add reference-weight imperial input. |
| Rounding | `RoundTo` for kcal; banker's rounding for grams | **Fix:** grams use `MidpointRounding.AwayFromZero` consistently. |

## 3. Gaps that are genuinely new

1. `MacroCalculationResult` — a validated, explainable macro result (named by the spec) replacing the bare
   `MacroTargets` tuple. It is a property of `NutritionCalculationResult`, so storage, history and the review
   pipeline carry it without new tables.
2. `ExerciseType` enum and exercise frequency.
3. Rule-set validation of the macro ranges (an out-of-range configuration is an *unsupported combination*,
   reported as a validation error rather than calculated).
4. Carbohydrate reference status: `WithinReference`, `AdjustedWithinRules`, `OutsideReference` (non-prescriptive,
   professional review recommended).
5. Protein review path for active users whose personalised factor would exceed 1.6 g/kg.

## 4. Things deliberately *not* changed

- Energy equations, activity factors, deficits, floors, ranges and all safety/referral rules.
- `NutritionTarget` table and `TargetResponse` integer fields (the app and meal suggestions keep working);
  new information is additive (`macros` object in the response).
- The weekly review's adjustment rules and confirmation flow.

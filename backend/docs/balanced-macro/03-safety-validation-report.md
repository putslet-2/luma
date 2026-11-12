# Balanced Macro Engine — safety validation report

Calculation version **1.1.0** · rule set **2026.11.1-draft** · date 2026-11-12.

> **Status: engineering validation only.** The rule set is **not clinically reviewed** (`ClinicallyReviewed =
> false`); the API returns that with every target and the app marks targets as provisional. A registered dietitian
> or clinician must review §4 before real users receive these targets.

## 1. Test results

| Suite | Before | After | Result |
|---|---|---|---|
| `Luma.Nutrition.Tests` (unit, incl. theory cases) | 358 | 1004 | all pass |
| `Luma.Api.IntegrationTests` (PostgreSQL `luma_test`) | 132 | 140 | all pass |
| `mobile` (`flutter test`) | 135 | 146 | all pass; `flutter analyze` clean |

New tests: `BalancedMacroEngineTests` (unit), two new cases in `WeeklyProgressReviewServiceTests`,
`BalancedMacroApiTests` (integration), and app tests for the reference-only note, the new profile fields and
large-text layouts.

## 2. Spec requirement → control → evidence

| # | Requirement | Control in the engine | Tests |
|---|---|---|---|
| 1 | Balanced is the default; no fixed macro percentages | `MacroPreference.Balanced` default; protein g/kg, fat %, carbohydrate remainder | `Balanced_IsTheDefaultStrategy`, `Carbohydrate_IsTheRemainingEnergy` |
| 2 | Protein 1.2–1.6 g/kg reference weight | clamp to `ProteinGramsPerKgMinimum/Maximum`; config outside the range is rejected | `PreferenceProtein_StaysInsideValidatedRange`, `PreferenceOutsideValidatedRanges_IsRejected`, grid test |
| 3 | Above 1.6 only via a review path for active users | `proteinReview` item + flag; applied factor stays 1.6 | `ActiveUserAboveMaximum_GetsReviewPath_NotHigherProtein`, `ReviewSuggestion_IsCappedAtReviewMaximum`, `InactiveUserAboveMaximum_IsLimited_WithoutReviewPath` |
| 4 | No current weight with obesity | adjusted body weight above BMI 30; provided weight must be < current weight and BMI 18.5–30 | `Obesity_NeverUsesCurrentWeight`, `ObesityThreshold_IsExclusive`, `ReferenceWeightEqualToCurrentWeight_IsRejectedWithObesity`, grid test |
| 5 | Store reference weight, factor, rationale | `macros.proteinBasis` in `CalculationHistory.ResultJson` | `Protein_IsGramsPerKgOfReferenceWeight_AndBasisIsStored`, `Target_IncludesValidatedMacroResult_AndHistoryKeepsIt` |
| 6 | Fat 30 % default, 20–35 % configurable | per-style share validated against the range | `Fat_DefaultsToThirtyPercent`, `Fat_IsConfigurableInsideItsRange`, grid test |
| 7 | Carbohydrate = remainder, EFSA 45–60 % as reference | remainder last; flag; alternatives only inside validated ranges and only if allowed; else non-prescriptive | `CarbohydrateBelowReference_…`, `CarbohydrateAboveReference_…`, `WhenFatIsNotEnough_…`, `NoValidatedAlternative_IsNonPrescriptive_AndValuesAreNotForced`, `AlternativesDisabled_…`, `ExactlyAtReferenceBounds_…` |
| 8 | Never silently force values | every change has a flag, explanation code and `alternativesApplied` entry; out-of-range values are kept and labelled | same as 7; `EveryNewExplanationCode_HasEnglishAndPortugueseText` |
| 9 | Fibre 25 g/day, separate | `FibreGramsPerDay`, not part of the energy check | `Fibre_IsTwentyFiveGramsADay_IndependentOfEnergy` |
| 10 | Personalisation inputs; preferences don't change physiology | energy computed before and independently of style, exercise and reference weight | `Preferences_DoNotChangeEnergyOrSafety`, `Exercise_ChangesProteinOnly_NotEnergy`, `OlderAdult_…`, `Exercise_PersonalisesProtein` |
| 11 | Weekly review: data quality first, never one weigh-in, confirmation | unchanged pipeline + configurable `MinimumWeighInDaysForTrend`; proposals re-run through the engine | `SingleWeighIn_DoesNotTriggerChange`, `FewerWeighInDaysThanRequired_NeverProducesATrend`, `Proposal_IsRevalidatedByTheMacroEngine`, existing confirmation tests |
| 12 | Coach consumes the validated result, cannot modify targets | `officialMacros` projection; prompt rules | `Coach_ReceivesValidatedMacroResult_WithoutReferenceWeight`, existing coach tests |
| 13 | Energy consistency | carbohydrate from rounded grams | grid test: ±2 kcal over 576 combinations |
| 14 | Missing profile data | `InsufficientData`, `macros: null`; optional inputs never guessed | `MissingProfileData_ProducesNoMacros`, `OptionalInputsMissing_StillCalculates`, `ExerciseWithoutFrequency_IsExplained_NotGuessed` |
| 15 | Invalid reference weights | `referenceWeight` validation codes | `InvalidReferenceWeight_IsRejected`, `InvalidReferenceWeight_ReturnsValidationError_NoTarget` |
| 16 | Unit conversion | `referenceWeightLb` → kg with the exact factor; mixed systems rejected | `ImperialReferenceWeight_IsConverted`, `ReferenceWeightInTheOtherUnitSystem_IsRejected`, `ExerciseAndImperialReferenceWeight_…` |
| 17 | Safety restrictions | referral flags, age, questionnaire gate run before macros | `SafetyFlags_BlockMacroTargets`, `UnderMinimumAge_GetsNoMacros`, `SafetyQuestionnaireNotAnswered_GetsNoMacros`, `SafetyFlag_GetsNoMacros` |
| 18 | Rounding | half away from zero; bounded floor/ceil in alternatives | `Grams_RoundHalfAwayFromZero`, `ReferenceWeightAndPercentages_AreRoundedForStorage` |
| 19 | Unsupported combinations | style config outside ranges, incoherent ranges, missing style rule, exercise sessions without a type, implausible frequency | `PreferenceOutsideValidatedRanges_IsRejected`, `IncoherentRuleRanges_AreRejected`, `PreferenceWithoutDistribution_IsRejected`, `InvalidExerciseCombinations_AreRejected`, `ExerciseSessionsWithoutType_IsUnsupported`, `ImplausibleExerciseFrequency_IsRejectedByTheApi` |

## 3. Safety properties that did not change

- Referral flags (pregnancy, breastfeeding, eating-disorder history, diabetes medication, CKD, recent bariatric
  surgery, other) still block **all** automated calories and macros. CKD matters here: a higher-protein style or
  strength training cannot produce a protein target for these users.
- Calorie floors, deficits, ranges and the ±300 kcal review cap are untouched; macro inputs cannot move energy.
- The weekly review still needs user confirmation and re-validation on accept (409 if outdated).

## 4. Open items for clinical review

1. **All numeric defaults** in §3–6 of [02-calculation.md](02-calculation.md): the 1.2–1.6 g/kg range, the
   2.0 g/kg review ceiling, the age (+0.2 from 65) and exercise (+0.1/+0.2/+0.3 at ≥ 2 sessions/week) increments, the
   adjusted-body-weight formula (BMI 25 + 25 % of excess), and the 18.5–30 BMI window for a provided reference weight.
2. **EFSA source wording.** The rule set cites "EFSA Dietary Reference Values (2010), RI 45–60 % energy" and 25 g/day
   fibre (adequate intake). A reviewer should confirm the citation and whether the same reference suits Brazilian
   users (pt-BR is a primary language).
3. **Order of alternatives** (fat first, then protein). A reviewer may prefer a different order or to disable
   alternatives (`AllowValidatedAlternativeDistribution = false`), which makes every out-of-range split
   non-prescriptive.
4. **Lower-carbohydrate style** is now bounded by the 45 % reference, so it lands at the low end of the reference
   rather than being "low carb". This is deliberate (the spec forbids preferences changing physiological
   requirements) but is a visible change for existing users of that style.
5. **Protein review path** currently ends in a flag and an explanation. There is no professional workflow (role,
   approval record) to apply a reviewed value yet; a provided reference weight is the only professional input.

## 5. Rollout notes

- New nullable columns on `health.profiles` (`ReferenceWeightKg`, `ExerciseType`, `ExerciseSessionsPerWeek`), migration
  `20261112084535_BalancedMacroInputs`. Development applies migrations at startup, so the running API picks it up
  on its next restart.
- Existing users keep their stored target until their next profile save or recalculation; then the new rules apply
  (fibre changes from 14 g/1000 kcal to 25 g; carbohydrate and fat may shift; calories do not change).
- `GET /api/nutrition/targets/current` returns `macros: null` for targets calculated before 1.1.0; the app treats
  that as prescriptive (the old behaviour).

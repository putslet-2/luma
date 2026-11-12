# Balanced Macro Engine — example API responses

Real responses from `PUT /api/profile` (the `target` object; `GET /api/nutrition/targets/current` returns the same
shape). They were captured from the integration tests with the test clock at 2026-11-11:

```bash
LUMA_WRITE_EXAMPLES=/some/folder dotnet test tests/Luma.Api.IntegrationTests --filter BalancedMacroApiTests
```

All examples use calculation version `1.1.0` and rule set `2026.11.1-draft` (not clinically reviewed). Ids and
timestamps will differ on your machine.

## 1. Balanced (default) — within the EFSA reference

30-year-old, 180 cm, 80 kg, male equation profile, moderately active, losing weight, no exercise details.

```json
{
  "targetId": "01a1cef3-77bd-7af2-80e3-258b5e4a5177",
  "safetyStatus": "Approved",
  "dailyCalories": 2350,
  "minimumCaloriesInRange": 2230,
  "maximumCaloriesInRange": 2470,
  "proteinGrams": 96,
  "carbohydrateGrams": 316,
  "fatGrams": 78,
  "fibreGrams": 25,
  "estimatedBmrKcal": 1780,
  "estimatedTdeeKcal": 2759,
  "calculationMethod": "MifflinStJeor1990 x ActivityFactor",
  "calculationVersion": "1.1.0",
  "ruleSetVersion": "2026.11.1-draft",
  "ruleSetClinicallyReviewed": false,
  "calculatedAt": "2026-11-11T12:00:00+00:00",
  "effectiveFrom": "2026-11-11",
  "explanation": [
    "Your estimated resting energy use (BMR) is about 1780 kcal/day. This is an estimate of what your body uses at rest — it is not an eating target.",
    "Including your activity level (factor 1.55), your estimated daily energy use is about 2759 kcal/day.",
    "For gradual, sustainable weight loss, the target is about 414 kcal below your estimated daily use.",
    "Anywhere from 2230 to 2470 kcal is a good day. The range is there for flexibility — there's no need to eat more to reach the top of it.",
    "Protein is based on your current weight (80 kg).",
    "Aim for about 25 g of fibre a day from vegetables, fruit, beans and whole grains.",
    "Suggested split (Balanced): protein 96 g (1.2 g/kg of 80 kg), fat 78 g (about 29.9% of energy), carbohydrate 316 g (about 53.8%). You can change the style in settings.",
    "All numbers are estimates from population equations. Your real needs may differ, which is why Luma reviews your trend over several weeks.",
    "These calculation rules are awaiting professional clinical review."
  ],
  "explanationCodes": [
    "bmr_estimate",
    "tdee_estimate",
    "goal_gradual_deficit",
    "range_is_flexibility_not_goal",
    "protein_reference_weight_current",
    "fibre_target",
    "balanced_macro_split",
    "estimates_disclaimer",
    "rules_pending_clinical_review"
  ],
  "missingFields": [],
  "validationErrors": [],
  "macros": {
    "strategy": "Balanced",
    "energyKcal": 2350,
    "proteinGrams": 96,
    "fatGrams": 78,
    "carbohydrateGrams": 316,
    "fibreGrams": 25,
    "macroEnergyKcal": 2350,
    "proteinPercentOfEnergy": 16.3,
    "fatPercentOfEnergy": 29.9,
    "carbohydratePercentOfEnergy": 53.8,
    "proteinBasis": {
      "referenceWeightKg": 80,
      "method": "CurrentWeight",
      "baseGramsPerKg": 1.2,
      "personalisedGramsPerKg": 1.2,
      "appliedGramsPerKg": 1.2,
      "rationale": [
        "protein_reference_weight_current"
      ]
    },
    "configuredFatPercentOfEnergy": 30,
    "carbohydrateReferencePercent": {
      "minimum": 45,
      "maximum": 60,
      "source": "EFSA Dietary Reference Values (2010), RI 45-60 % energy"
    },
    "referenceStatus": "WithinReference",
    "isPrescriptive": true,
    "professionalReviewRecommended": false,
    "flags": [],
    "alternativesApplied": [],
    "proteinReview": null
  }
}
```

## 2. Higher protein + strength training — review path above 1.6 g/kg

5 ft 9 in, 300 lb (BMI 44), provided reference weight 187.4 lb (85 kg), strength training 4×/week. Personalised factor 1.9 g/kg is offered for professional review; 1.6 g/kg is applied.

```json
{
  "safetyStatus": "Approved",
  "dailyCalories": 3080,
  "minimumCaloriesInRange": 2930,
  "maximumCaloriesInRange": 3230,
  "proteinGrams": 136,
  "carbohydrateGrams": 402,
  "fatGrams": 103,
  "fibreGrams": 25,
  "calculationVersion": "1.1.0",
  "ruleSetVersion": "2026.11.1-draft",
  "explanation": [
    "Your estimated resting energy use (BMR) is about 2311 kcal/day. This is an estimate of what your body uses at rest — it is not an eating target.",
    "Including your activity level (factor 1.55), your estimated daily energy use is about 3582 kcal/day.",
    "For gradual, sustainable weight loss, the target is about 500 kcal below your estimated daily use.",
    "Anywhere from 2930 to 3230 kcal is a good day. The range is there for flexibility — there's no need to eat more to reach the top of it.",
    "Protein is based on the reference weight saved in your profile (85 kg).",
    "Protein is a little higher because you do Strength exercise about 4 times a week.",
    "Because you train regularly, up to 1.9 g/kg of protein could suit you. Luma uses 1.6 g/kg unless a professional reviews a higher amount with you.",
    "Aim for about 25 g of fibre a day from vegetables, fruit, beans and whole grains.",
    "Suggested split (HigherProtein): protein 136 g (1.6 g/kg of 85 kg), fat 103 g (about 30.1% of energy), carbohydrate 402 g (about 52.2%). You can change the style in settings.",
    "All numbers are estimates from population equations. Your real needs may differ, which is why Luma reviews your trend over several weeks.",
    "These calculation rules are awaiting professional clinical review."
  ],
  "explanationCodes": [
    "bmr_estimate",
    "tdee_estimate",
    "goal_gradual_deficit",
    "range_is_flexibility_not_goal",
    "protein_reference_weight_provided",
    "protein_exercise",
    "protein_review_active_user",
    "fibre_target",
    "balanced_macro_split",
    "estimates_disclaimer",
    "rules_pending_clinical_review"
  ],
  "validationErrors": [],
  "macros": {
    "strategy": "HigherProtein",
    "energyKcal": 3080,
    "proteinGrams": 136,
    "fatGrams": 103,
    "carbohydrateGrams": 402,
    "fibreGrams": 25,
    "macroEnergyKcal": 3079,
    "proteinPercentOfEnergy": 17.7,
    "fatPercentOfEnergy": 30.1,
    "carbohydratePercentOfEnergy": 52.2,
    "proteinBasis": {
      "referenceWeightKg": 85,
      "method": "Provided",
      "baseGramsPerKg": 1.6,
      "personalisedGramsPerKg": 1.9,
      "appliedGramsPerKg": 1.6,
      "rationale": [
        "protein_reference_weight_provided",
        "protein_exercise",
        "protein_limited_to_validated_maximum"
      ]
    },
    "configuredFatPercentOfEnergy": 30,
    "carbohydrateReferencePercent": {
      "minimum": 45,
      "maximum": 60,
      "source": "EFSA Dietary Reference Values (2010), RI 45-60 % energy"
    },
    "referenceStatus": "WithinReference",
    "isPrescriptive": true,
    "professionalReviewRecommended": false,
    "flags": [
      "protein_review_available"
    ],
    "alternativesApplied": [],
    "proteinReview": {
      "suggestedGramsPerKg": 1.9,
      "suggestedProteinGrams": 162,
      "reasonCode": "protein_review_active_user"
    }
  }
}
```

## 3. Carbohydrate below the reference — validated alternative applied

160 cm, 75 kg, female equation profile, sedentary, losing weight, higher-protein style. At 1470 kcal, 1.6 g/kg protein and 30 % fat would leave carbohydrate at 37 %; fat is lowered to 22 % (inside 20–35 %) and every step is explained.

```json
{
  "safetyStatus": "Approved",
  "dailyCalories": 1470,
  "minimumCaloriesInRange": 1440,
  "maximumCaloriesInRange": 1540,
  "proteinGrams": 120,
  "carbohydrateGrams": 167,
  "fatGrams": 36,
  "fibreGrams": 25,
  "calculationVersion": "1.1.0",
  "ruleSetVersion": "2026.11.1-draft",
  "explanation": [
    "Your estimated resting energy use (BMR) is about 1439 kcal/day. This is an estimate of what your body uses at rest — it is not an eating target.",
    "Including your activity level (factor 1.2), your estimated daily energy use is about 1727 kcal/day.",
    "For gradual, sustainable weight loss, the target is about 259 kcal below your estimated daily use.",
    "Anywhere from 1440 to 1540 kcal is a good day. The range is there for flexibility — there's no need to eat more to reach the top of it.",
    "Protein is based on your current weight (75 kg).",
    "At this calorie level, carbohydrate would be about 37.3% of energy, below the usual reference of 45–60%.",
    "To stay closer to the reference, fat was changed from about 30% to 22% of energy (still within the usual range).",
    "Aim for about 25 g of fibre a day from vegetables, fruit, beans and whole grains.",
    "Suggested split (HigherProtein): protein 120 g (1.6 g/kg of 75 kg), fat 36 g (about 22% of energy), carbohydrate 167 g (about 45.4%). You can change the style in settings.",
    "All numbers are estimates from population equations. Your real needs may differ, which is why Luma reviews your trend over several weeks.",
    "These calculation rules are awaiting professional clinical review."
  ],
  "explanationCodes": [
    "bmr_estimate",
    "tdee_estimate",
    "goal_gradual_deficit",
    "range_is_flexibility_not_goal",
    "protein_reference_weight_current",
    "carbohydrate_below_reference",
    "macro_alternative_fat",
    "fibre_target",
    "balanced_macro_split",
    "estimates_disclaimer",
    "rules_pending_clinical_review"
  ],
  "validationErrors": [],
  "macros": {
    "strategy": "HigherProtein",
    "energyKcal": 1470,
    "proteinGrams": 120,
    "fatGrams": 36,
    "carbohydrateGrams": 167,
    "fibreGrams": 25,
    "macroEnergyKcal": 1472,
    "proteinPercentOfEnergy": 32.7,
    "fatPercentOfEnergy": 22,
    "carbohydratePercentOfEnergy": 45.4,
    "proteinBasis": {
      "referenceWeightKg": 75,
      "method": "CurrentWeight",
      "baseGramsPerKg": 1.6,
      "personalisedGramsPerKg": 1.6,
      "appliedGramsPerKg": 1.6,
      "rationale": [
        "protein_reference_weight_current"
      ]
    },
    "configuredFatPercentOfEnergy": 30,
    "carbohydrateReferencePercent": {
      "minimum": 45,
      "maximum": 60,
      "source": "EFSA Dietary Reference Values (2010), RI 45-60 % energy"
    },
    "referenceStatus": "AdjustedWithinRules",
    "isPrescriptive": true,
    "professionalReviewRecommended": false,
    "flags": [
      "carbohydrate_below_reference"
    ],
    "alternativesApplied": [
      "fat_share_changed"
    ],
    "proteinReview": null
  }
}
```

## 4. Invalid reference weight

180 cm with a reference weight of 120 kg (BMI 37). No target, no macros; the field and code are returned.

```json
{
  "safetyStatus": "InvalidInput",
  "dailyCalories": null,
  "minimumCaloriesInRange": null,
  "maximumCaloriesInRange": null,
  "proteinGrams": null,
  "carbohydrateGrams": null,
  "fatGrams": null,
  "fibreGrams": null,
  "calculationVersion": "1.1.0",
  "ruleSetVersion": "2026.11.1-draft",
  "explanation": [
    "Some of the details entered don't look right, so no target was calculated. Please check the highlighted fields."
  ],
  "explanationCodes": [
    "input_invalid"
  ],
  "validationErrors": [
    {
      "field": "referenceWeight",
      "code": "implausible_for_height"
    }
  ],
  "macros": null
}
```

## 5. Safety flag — no automated targets

Chronic kidney disease flag: no calories and no macros (kidney conditions often need specific protein limits).

```json
{
  "safetyStatus": "ReferralRecommended",
  "dailyCalories": null,
  "minimumCaloriesInRange": null,
  "maximumCaloriesInRange": null,
  "proteinGrams": null,
  "carbohydrateGrams": null,
  "fatGrams": null,
  "fibreGrams": null,
  "calculationVersion": "1.1.0",
  "ruleSetVersion": "2026.11.1-draft",
  "explanation": [
    "Kidney conditions often need specific protein and nutrient limits, so targets should be set with your care team.",
    "You can still use Luma to log meals, notice patterns and build habits. A doctor or registered dietitian can help you set targets that fit you."
  ],
  "explanationCodes": [
    "referral_flag_chronic_kidney_disease",
    "referral_general_guidance"
  ],
  "validationErrors": [],
  "macros": null
}
```

## Non-prescriptive result (shape)

When no validated alternative fits (or `AllowValidatedAlternativeDistribution` is false), calories stay `Approved`
but the macro block says so, and the app shows "reference only, not targets". With the default rules this needs
extreme inputs; the excerpt below comes from a unit test that narrows the carbohydrate reference to 65–70 %:

```json
"macros": {
  "referenceStatus": "OutsideReference",
  "isPrescriptive": false,
  "professionalReviewRecommended": true,
  "flags": ["carbohydrate_below_reference", "professional_review_recommended"],
  "alternativesApplied": ["fat_share_changed", "protein_factor_changed"]
}
```

Covered by `NoValidatedAlternative_IsNonPrescriptive_AndValuesAreNotForced` and `AlternativesDisabled_FlagsAndGoesNonPrescriptive`.

## Coach context

`POST /api/coach/messages` returns `contextUsed.officialMacros`, a read-only projection of the validated result
(no reference weight in kg). Profile: 175 cm, 140 kg, provided reference weight 85 kg, strength training 3×/week
(1.2 + 0.3 = 1.5 g/kg → 128 g):

```json
{
  "strategy": "Balanced",
  "proteinGrams": 128,
  "fatGrams": 105,
  "carbohydrateGrams": 421,
  "fibreGrams": 25,
  "proteinPercentOfEnergy": 16.3,
  "fatPercentOfEnergy": 30.1,
  "carbohydratePercentOfEnergy": 53.6,
  "proteinGramsPerKg": 1.51,
  "referenceWeightMethod": "Provided",
  "referenceStatus": "WithinReference",
  "isPrescriptive": true,
  "professionalReviewRecommended": false,
  "flags": []
}
```

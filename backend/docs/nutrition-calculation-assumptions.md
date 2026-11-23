# Luma nutrition engine — calculation assumptions

Engine: `Luma.Nutrition` · Calculation version **1.4.0** · Rule set **2026.11.4-draft** · Review version **1.0.0**

Macros follow the *Balanced Macro Personalization Engine* spec v1.1 — full details in
[`balanced-macro/`](balanced-macro/): [audit](balanced-macro/01-audit.md), [calculation](balanced-macro/02-calculation.md),
[safety validation report](balanced-macro/03-safety-validation-report.md), [example API responses](balanced-macro/04-example-api-responses.md).

> **Clinical review status: NOT REVIEWED.** Every threshold below is an engineering default taken from
> widely published guidance. A registered dietitian or clinician must review and approve the rule set
> (`NutritionRules` in configuration) before real users receive targets. When that happens, set
> `ClinicallyReviewed`, `ReviewedBy` and `ReviewedOn`, and bump `Version`. The API returns
> `ruleSetClinicallyReviewed` with every target so the app can show that targets are provisional.

All values live in `NutritionRuleSet` / `WeeklyReviewRules` and can be overridden in configuration
without code changes. Every calculation stores its timestamp, calculation version, rule set version,
the exact inputs, and the full result (`health.nutrition_calculation_history`, encrypted at rest).

## 1. Inputs and validation

| Input | Rule |
|---|---|
| Units | Metric or imperial. Imperial is converted with exact factors: 1 lb = 0.45359237 kg, 1 in = 2.54 cm. Fields from the other unit system are rejected (`mixed_unit_systems`). Inches must be 0–11 when feet are given. NaN/∞ rejected. |
| Height | 120–230 cm, otherwise `InvalidInput`. |
| Weight / target weight | 30–300 kg, otherwise `InvalidInput`. |
| Date of birth | Not in the future; age ≤ 120. Age is whole years; a 29 February birthday counts from 1 March in non-leap years (the conservative choice for the minimum-age rule). |
| Target weight vs goal | Must be below current weight for weight loss, above it for weight gain. |
| Reference weight (optional) | 30–300 kg, BMI 18.5–30 for the user's height, and below current weight when BMI > 30. Otherwise `InvalidInput` (`referenceWeight`). Imperial `referenceWeightLb` is converted like other weights. |
| Exercise (optional) | Type `None` / `Endurance` / `Strength` / `Mixed`; 0–14 sessions per week; sessions without a type are rejected. Used only for protein, never for energy. |
| Safety questionnaire | Must be completed. An empty flag list **without** a completed questionnaire is treated as unknown → `InsufficientData`, never as "no risks". |

**Missing data is never invented.** If date of birth, height, weight, physiological calculation profile,
activity level or goal is missing, the engine returns `InsufficientData`, lists the missing fields and
gives non-calorie guidance. In particular the physiological profile (male/female equation constant) is
optional for the user, but without it no calorie estimate is made — the engine does not average the
two constants.

## 2. Safety rules (evaluated before any energy calculation)

No automated calorie target (for any goal) and a referral message (`ReferralRecommended`) when:

- age < 18 (`MinimumAgeYears`);
- any flag in `ReferralFlags`: pregnant, breastfeeding, eating-disorder history, diabetes on glucose-lowering
  medication, chronic kidney disease, recent bariatric surgery, other condition requiring individual care.

Additionally, for the **weight-loss goal only**:

- current BMI < 18.5 (`MinimumBmiForWeightLoss`);
- target weight that would give BMI < 18.5;
- age > 80 (`MaximumAgeForAutomatedWeightLossYears`; Mifflin-St Jeor was derived from adults ~19–78).

## 3. Energy

- **BMR** — Mifflin-St Jeor (Mifflin et al., *Am J Clin Nutr* 1990;51:241–7):
  `10 × kg + 6.25 × cm − 5 × age + s`, s = +5 (male profile) or −161 (female profile).
  BMR is reported as an *estimate of resting energy use* and is never presented as an intake target.
- **TDEE** — BMR × activity factor: sedentary 1.2, lightly active 1.375, moderately active 1.55,
  very active 1.725, extra active 1.9.
- **Goal adjustment**
  - Lose weight: deficit = min(20 % of TDEE, 500 kcal) (15 % before 2026.11.4). The 1200/1500 kcal floors and
    "never below BMR" still apply.
  - Lose fat and build muscle (body recomposition, since 1.2.0): deficit = min(10 % of TDEE, 300 kcal) (7.5 % / 250 kcal in 2026.11.2). Every
    weight-loss safety rule applies (BMI and goal-weight checks, age limit, floors, no deficit at the floor, range
    capped at maintenance). Explanations recommend strength training 2–3×/week and waist measurements over the scale.
  - Gain weight: surplus = min(10 % of TDEE, 300 kcal).
  - Maintain / improve eating habits: no adjustment.
  - Accepted weekly-review adjustments are added, capped at ±300 kcal cumulative.
- **Floors** — target ≥ max(1200 kcal female profile / 1500 kcal male profile, estimated BMR).
  If estimated maintenance is already at or below the floor, a weight-loss user gets a maintenance
  target and a suggestion to seek individual guidance (`no_safe_deficit_available`). The same applies to body
  recomposition.
- **Rounding** — to the nearest 10 kcal.

## 4. Flexible range

- Target −5 % to +5 % (rounded to 10 kcal), never below the floor.
- For weight loss the top of the range is capped at estimated maintenance (TDEE).
- The explanation always states the range is flexibility, not a goal, and there is no need to eat more
  to reach its upper end. "Remaining" on the dashboard is measured against the main target only.

## 5. Macronutrients and fibre

User-selectable style (default **Balanced**). Styles only pick a starting point **inside validated ranges**; they never
change energy, floors or safety rules. Full rules, formulas and version history: [balanced-macro/02-calculation.md](balanced-macro/02-calculation.md).

| Style | Protein (g/kg reference weight) | Fat (% energy) |
|---|---|---|
| Balanced | 2.2 (1.6 in 2026.11.2–3; 1.2 before) | 30 % |
| Higher protein | 2.2 | 30 % |
| Lower carbohydrate | 2.2 | 35 % |
| Higher carbohydrate | 2.2 | 25 % |

- **Protein** = reference weight × factor, factor kept within **1.2–2.2 g/kg** (maximum 1.6 before 2026.11.4). Every
  style starts at 2.2, so age and exercise increments no longer raise it and there is no `proteinReview` item above
  the maximum. When calories are low, validated alternatives may lower protein toward 1.2 so fat stays at its minimum
  and carbohydrate reaches 45 % (see 02-calculation.md, 2026.11.4).
- **Reference weight**: a validated provided weight, else current weight (BMI ≤ 30), else adjusted body weight
  `w(BMI 25) + 0.25 × (actual − w(BMI 25))`. Current weight is never used with obesity. The weight, method, factor
  and rationale are stored with the calculation (`macros.proteinBasis`).
- **Fat** = kcal × share / 9 (validated 20–35 %).
- **Carbohydrate** = remaining energy, computed **last** from the rounded protein and fat grams, so
  `4P + 4C + 9F` is within ±2 kcal of the target. Checked against the EFSA reference of 45–60 % of energy (reference
  only). Outside it: flagged; fat, then protein, may move **only inside their own ranges** (explained step by step);
  if that still doesn't fit, the macros are marked non-prescriptive and professional review is recommended. Values
  are never silently forced.
- **Fibre**: 25 g/day, separate from the three macros. Carbohydrate grams are total carbohydrate (incl. fibre, US
  label convention, 4 kcal/g); fibre is not added on top.
- Grams round half away from zero.

Fat is never below **0.5 g per kg of reference weight** (since 2026.11.3; flag `fat_minimum_applied`, explanation
`fat_minimum_per_kg`), including when validated alternatives lower fat to bring carbohydrate into the reference.

## 6. Weekly progress review

- Window: last 4 weeks, but only data **since the current target took effect**.
- Body recomposition: a steady (or slowly rising) weight is expected and never leads to fewer calories; the only
  proposal is more food when weight drops faster than the weight-loss limit (`review_recomposition_weight_steady`).
- Weigh-ins on the same day are averaged; readings more than 5 % from the window median are excluded as
  unreliable and reported.
- A week is *consistent* with ≥ 2 weigh-ins and ≥ 4 logged diary days (a day counts if ≥ 2 meals are logged
  or the user marked it complete).
- Trend = least-squares slope of daily weights × 7 (kg/week), only with ≥ 4 distinct weigh-in days
  (`MinimumWeighInDaysForTrend`). Single weigh-ins never drive a change.
- No change is considered until **3 consecutive consistent weeks** (configurable, spec range 2–4).
- Rules (step 100 kcal per review):
  - Weight loss: losing > 1 % of body weight per week → +100 kcal. Losing < 25 % of the expected rate
    (expected = (target − TDEE) × 7 / 7700 kg/week) → −100 kcal, **unless** average self-reported wellbeing
    is ≤ 2.5/5, in which case no reduction is suggested.
  - Weight gain: gaining > 0.5 %/week → −100; < 25 % of expected → +100.
  - Maintenance: drift beyond ±0.2 kg/week → ∓100 (no reduction when wellbeing is low).
  - Target weight reached → suggest a goal review, no calorie change.
- Every proposal is re-run through the calculation engine (floors, caps, safety rules). If the engine
  rejects or clamps it, no change is proposed.
- Nothing changes until the user accepts. Acceptance re-validates against the current profile and rules
  and fails with `409` if the proposal is outdated.

## 7. Food data

Sources, in search order (each item in the app shows its source):

1. **Ciqual 2025** (Anses, France — Europe) and **TACO 4ª ed.** (NEPA/UNICAMP — Brazil): official composition
   tables, imported locally, shown as verified. Ciqual names are stored in English with the French name as an
   alternate; TACO names are Portuguese. See `backend/data/food-datasets/README.md` for files and licences.
2. **Open Food Facts**: packaged products and barcodes, restricted to products sold in Europe or Brazil.
   Crowdsourced label data, always shown as "community data — not verified".
3. **USDA FoodData Central**: queried only when nothing above matches well (score < 0.6), and for barcodes
   Open Food Facts doesn't know.

Carbohydrate convention: Luma counts carbohydrate **including** fibre (4 kcal/g). Ciqual "Glucides" and EU
labels exclude fibre, so for Ciqual and for Open Food Facts products sold in Europe, stored carbohydrate =
carbohydrate + fibre. TACO "Carboidrato" and USDA already include fibre. Stated energy values are used as
published (EU energy factors count fibre at 2 kcal/g; the small difference is not recalculated).
Open Food Facts products sold only in Brazil are stored as labelled (assumption to verify against ANVISA
RDC 429/2020 labelling rules).

- Amounts: grams, millilitres (drinks per 100 ml) or standard portions from the source (USDA portions,
  Open Food Facts serving size). Ciqual and TACO have no standard portions, so users enter grams.
  Grams and millilitres are never converted into each other.
- Trace values ("traces", "Tr", "< x") count as 0; missing values ("-", "NA") stay missing and are never estimated.
- User-entered foods and corrections are labelled as such. No AI ever writes food values.

## 7a. AI meal logging

- Text and photos are turned into names, quantities, units, cooking methods and meal type by Claude using a
  JSON schema that has no nutrition fields. Output is validated (`ParsedMealValidator`): max 20 items, names
  1–120 chars, quantity > 0 and ≤ 3000 g/ml or ≤ 20 portions, known units only (kg/oz/lb/l/dl/cl converted),
  photo ranges must satisfy 0 < min ≤ quantity ≤ max. Invalid items are dropped and reported, never repaired.
- Each item is then looked up in the food database (separate step). A match needs a token-overlap score ≥ 0.6;
  otherwise the user must choose a food. Unmatched items have no nutrition values.
- The AI returns an English name and, for Portuguese or French input, a local-language name; both are searched.
- Ranking among matches (`FoodMatcher.Rank`): without a brand, Ciqual and TACO rank first (TACO preferred for
  Portuguese users, Ciqual otherwise), then USDA FNDDS, Foundation and SR Legacy (FNDDS generic "NS as to…"/"NFS"
  entries over specific variants), with unverified Open Food Facts products last; fewer extra descriptive words
  rank higher. Branded foods rank first only when the user named a brand. The user always sees up
  to five candidates and can switch.
- If USDA is unavailable or rate-limited, only cached foods are used and the draft says so.
- Photo estimates are flagged `isEstimate` with confidence and range, and the app states that photo-based
  calorie estimates are approximate. `portionIsEstimate` stays on the saved item unless the user edits the amount.
- Photos: foods on another plate or in the background are flagged `separateDish` ("remove if not yours").
  The user's language is passed to the AI so local names match the right table (TACO for Portuguese).
- Household measures with no standard portion in the table (Ciqual/TACO have none) use the AI's weight
  estimate (`estimatedGrams`), flagged as a low-confidence estimate for the user to confirm.
- Matching (`FoodMatcher`): food words must match; preparation/state words (raw, grilled, cozido, râpé, smoked,
  salted…) only add a bonus, and a clearly different preparation (breaded vs grilled, purée vs raw) is penalised.
  Generic nouns ("carne", "meat", "viande") never count. Accents, plurals and Portuguese/French gender endings are
  normalised. Each wrong match found with real photos is a regression test.

## 8. AI Coach

- Receives only backend-validated context: goal, dietary pattern, preferences, allergies, safety
  *status* (not the flags), official targets (or none), the validated macro result as `officialMacros`
  (grams, shares, g/kg, reference-weight method, prescriptive flag — not the reference weight itself),
  today's totals/remaining, and rendered explanations. No date of birth, weight history or safety flags are sent.
- Non-prescriptive macros must be described as references only; a protein review item may only be mentioned as
  something a professional can review.
- Instructed never to calculate or change targets, diagnose, discuss medication, encourage restriction,
  or use guilt-inducing language. Requires separate `AiCoach` consent. Runs server-side only.

## 9. Intermittent fasting (optional)

Rules version **2026.11.0-draft** (`FastingRules`, not clinically reviewed — same caveat as section 0).

- Schedules offered: 12:12, 14:10 and 16:8 (fast:eating hours). Longest scheduled fast: 16 h
  (`MaximumFastingHours`). 18:6, 20:4, one meal a day and multi-day fasts are not offered.
- Not offered (eligibility `NotRecommended`, with a referral message) for: under 18, over 80, BMI < 18.5, and any
  of the safety flags that block calorie targets (pregnancy, breastfeeding, eating-disorder history, diabetes on
  glucose-lowering medication, kidney disease, recent bariatric surgery, other condition needing individual care).
  An unanswered safety questionnaire or missing date of birth is `InsufficientData`, never "safe".
- Eligibility is re-checked on every fasting action and after every profile update; if the user stops being
  eligible, the plan is switched off and any running fast ends (`SafetyStopped`).
- A running fast ends automatically after 24 h (`HardStopHours`, `AutoStopped`). Users may start a fast up to the
  plan's length in the past ("I started after dinner"), never in the future. Only one fast can run at a time.
- Ending early is always allowed and recorded neutrally ("ended when you chose"), never as a failure.
- Fasting never changes calorie or macro targets. The AI Coach sees the plan only when the user chose one and is
  eligible; otherwise it must not suggest fasting or skipping meals.

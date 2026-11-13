# Luma 1.1, Phase 4 report: portion guide, food comparison and a level-aware Coach

Date: 2026-11-13. Scope: Phase 4 from [luma-1.1-plan.md](luma-1.1-plan.md). Nothing is committed.

## What was built

### Portion guide (Free, sign-in only)
- **Hand guide:**
  - Palm: protein foods, about 100–120 g cooked.
  - Fist: vegetables, about 1 cup.
  - Cupped hand: carbohydrate foods, about half a cup.
  - Thumb: fats, about 1 tablespoon.
  - Each comes with a simple drawn illustration (`lib/ui/hands.dart`, custom-painted, no image files). The part of the hand that measures is filled in. The drawings are hidden from screen readers because the text says the same thing.
- **Spoons, ladles and units:**
  - 32 common foods in 7 groups (grains, beans, protein, dairy, fruit, vegetables, fats and extras), each with every household measure and its typical weight, for example "1 ladle ≈ 100 g". Drinks are shown in ml.
  - The weights aren't copied. Each example is looked up in `HouseholdMeasures`, the table food logging already uses, so the guide and the diary can't disagree. Startup and a test fail if an example stops matching a measure.
- **Labels:** everything is called approximate. A note explains that hands differ in size and that targets still come from the profile. The guide links to the "Portions without a scale" lesson.
- **Review status:** `reviewed: false`, so the app shows "Not yet reviewed by a registered dietitian".
- **Code:**
  - Content: `Luma.Nutrition/FoodLogging/PortionGuide.cs`, in EN and PT.
  - Endpoint: `GET /api/learn/portion-guide`. Like the Academy, it needs no health consent or Premium.

### Food comparison (Free)
- `GET /api/foods/compare?a=&b=&amount=` (amount 1–2000, default 100, in each food's own unit). Uses the same access rules as food search.
- **Values:** both foods are scaled to the same amount: energy, protein, carbohydrate, fat and fibre. A value missing from the source stays `null` and shows as "no value", never 0.
- **Sentences** (`Luma.Nutrition/FoodLogging/FoodComparison.cs`, EN/PT with local number formats):
  - They say which food has *more* of something, never which is "better".
  - Energy within 10 kcal or 10 % is "similar", and grams within 1 g are "similar".
  - They also note missing values, foods you entered yourself (not verified), and a g vs ml difference.
  - Every comparison ends with "No food is good or bad on its own…".
- **Errors:**
  - The same food twice returns 400 `compare_same_food`.
  - An amount out of range returns 400 `compare_amount_invalid`.
  - Another person's food returns 404.
- **App:**
  - Choose a first and second food (a plain search screen), then pick 50 / 100 / 200 g.
  - Results show as a side-by-side table, then "What's different", then the sources.

### Coach
- **Experience level:** the context now includes the person's level, and the system prompt adds a style for it:
  - **Beginner:** everyday words, explained terms, hand and household portions rather than numbers, one small next step.
  - **Intermediate:** plain words with the key numbers.
  - **Advanced:** grams, kcal and the energy split, more concise.
  - The prompt says the level changes only *how* things are explained, never targets or safety rules. The existing target rules are unchanged.
- **Lesson links:**
  - The model gets the 30 lessons as "id: title" in the reader's language. It may end a reply with `LESSONS: id, id`.
  - The server (`CoachLessonLinks`) removes that line and keeps at most 2 ids that exist in the catalogue. It returns them as `lessons: [{id, title, minutes}]`, so a made-up id never reaches the app.
  - The app shows them as chips under the reply, and each chip opens the lesson.
  - Only the text of earlier messages is sent back to the server.
- The quota is unchanged: 2 lifetime interactions on Free, then Premium.

### Where to find it
- **Learn tab:** a "Practical tools" section above the modules, with Portion guide and Compare foods.
- **Food tab:** two buttons above "Mark day as complete".

## Fixed along the way
- **Test fixture shape:** the app's fake comparison sent sentences as plain strings, while the server sends `{code, text}`. The fixture now matches the server.
- **Coach screen:** the lesson chips sat outside the message loop at first, and the analyzer caught it before any test ran.
- **Missing-value wording:** checking against the real local database showed "no carbohydrate, fat value". It now reads "no carbohydrate or fat value" (PT: "carboidrato ou gordura"), with a test.

## Tests
| Suite | Result |
|---|---|
| Backend unit (`Luma.Nutrition.Tests`) | 1080 passed (18 new in `Phase4Tests`) |
| Backend integration (`luma_test`) | 242 passed (8 new in `Phase4ApiTests`) |
| App (`flutter test`) | 286 passed (was 273) |
| `flutter analyze` | no issues |

- **Unit tests:**
  - The hand guide in both languages.
  - Guide examples use the logging weights (beans 100 g ladle, rice 85 g, egg 50 g, milk 200 ml glass…), with ids unique and one default each.
  - The guide's lesson exists.
  - Comparison: scaling, rounding, which-has-more sentences with no "better/worse", similar thresholds, missing values in one and two nutrients, user foods, different units, Portuguese with decimal commas, amount limits.
  - Lesson links: marker removed, made-up ids dropped, formatting variations (`**LESSONS:**`, `Lesson:`, upper case), at most 2, no duplicates, the prompt list in both languages.
- **Integration tests:**
  - The guide needs sign-in only and comes in PT.
  - Comparison values and sentences, the default amount with a database food, Portuguese.
  - Bad amounts, the same food twice, another person's food, missing consent.
  - Coach prompt per level, with the same targets and rules.
  - Lesson links validated and removed from the text; no chips when no lesson fits.
  - `FakeCoach` gained a settable reply for this; the test puts it back afterwards.
- **App tests** (`test/tools_test.dart`, fake in `test/tools_fixture.dart`):
  - Guide: the hands; household measures with ≈ g and ml; the lesson link; the review note.
  - Comparison: choosing two foods, the table with "no value", the sentences, changing the amount re-requests; the same food twice never calls the server.
  - Both screens at 3× text.
  - Coach chips appear and open the lesson, and only text is sent back.
  - The guide and comparison were added to the large-text and contrast checks.

## Checks against the real local API
I made a profile web build and a throwaway local account. When I opened the browser pane, someone was already signed in and using it (it looked like your own local account; a barcode scan was open). Signing in another account would have replaced that session, so **I didn't do the on-screen check this time.** Instead I called the new endpoints on the running API with the throwaway account, then deleted it (204, then 401).
- **Portion guide (PT):** "Palma da mão, Punho fechado, Mão em concha, Polegar", 7 groups, "Arroz cozido: escumadeira 85 g, colher de servir 45 g, colher de sopa 25 g".
- **Comparison:**
  - TACO "Arroz, tipo 1, cozido" vs an Open Food Facts "Feijao", 100 g: 128 vs 163 kcal, "Feijao has 11 g more protein", "10 g more fibre", and a note that the beans have no carbohydrate or fat value in their source (shown as "no value", not 0).
  - In Portuguese at 150 g: "Feijao tem cerca de 53 kcal a mais que Arroz, tipo 1, cozido em 150 g."
- **Coach:** not called for real, because that would send data to the AI provider. Covered by the integration tests with the fake model.

**Not checked:** the new screens on a phone-size screen in the browser (covered by widget tests at 375 × 812, including 3× text), and a real phone.

## Left over / for later
- **On-screen check:** open Learn → Practical tools when the browser pane is free, or on a phone after rebuilding the APK.
- **Dietitian review:** the hand-guide wording and gram ranges, like the Academy lessons.
- **Comparison from a food:** "Compare" could also be offered from a food's detail when logging. Today it starts from Learn or Food.
- **Coach quality:** whether the real model follows the level styles and lesson format well should be checked with a few real (non-personal) questions once you're happy to use the AI key for that.
- Luma 1.1 phases 1–4 are now all done.

# Luma 1.1, Phase 1 review: the beginner experience

Date: 2026-11-13. Reviewed: commit 4468588 on `main`.

**Note:** phases 2–4 are already built and committed, so I reviewed Phase 1 as it works in the current app. Nothing new was started and no code was changed.

**How I tested:**
- A profile web build at phone size (375 × 812), served on a temporary local origin.
- A throwaway account, deleted afterwards.
- I walked through sign-up → consent → profile and level → Home, switched levels in Settings, and tried text sizes, Portuguese and the main Home actions.
- Screenshots are in [review-phase1/](review-phase1/).

## Test results
| Suite | Result |
|---|---|
| `flutter analyze` | no issues |
| App (`flutter test`) | 286 passed |
| Backend unit | 1080 passed |
| Backend integration (`luma_test`) | 242 passed |

All green. However, the large-text tests only fail on overflow *exceptions*. Clipped chip labels and words broken mid-word don't throw, so bugs 2 and 3 below pass today.

## Screens
| # | Screen | Notes |
|---|---|---|
| 01 | Sign-up | Language and text size are chosen before the account exists: good. |
| 02 | Health consent | Clear and short. |
| 03 | Level choice (in the profile form) | Beginner is the default. "This only changes how much Luma explains. Your targets stay exactly the same." |
| 04–05 | Rest of the profile form | Long single page, some jargon (see below). |
| 06 | Targets after an empty save | **Bug 1** |
| 07 | Home with no targets | The next step correctly says "Edit profile". |
| 08–10 | Home, Beginner | Next step → Today so far, with plain-language sentences → bars → "Why does this matter?" → Today's habits → Your progress → Quick actions. |
| 11–12 | "Why does this matter?" sheet → lesson | Opens the right lessons. |
| 13–15 | Add sheet → Record weight → "Weighed today" | Works, and Home updates straight away. |
| 16 | Settings level switch | "Saved. Your targets haven't changed." |
| 17 | Home, Intermediate | The sentences go; the numbers stay. |
| 18 | Home, Advanced | Adds the energy split and a "Remaining" line. |
| 19 | Settings at Extra large | **Bug 2** |
| 20 | Home at Extra large | Fits well. |
| 21 | Home in Portuguese | Reads naturally. |
| 22 | Bottom nav, Portuguese at Extra large | **Bug 3** |
| 23–25 | Food diary, Progress, Learn | For context. |

## Completed and working
- **Onboarding level choice:** three levels with plain labels, Beginner by default, and the reassurance that targets don't change.
- **Level switch in Settings:**
  - It saves at once and confirms.
  - Home changes right away when you go back.
  - The targets are identical at all three levels (1740 kcal, 94 g protein, 211 g carbohydrate, 58 g fat, 25 g fibre), as promised.
- **Explanations by level:**
  - Beginner gets sentences that say what each number means ("Protein keeps you full for longer and helps protect your muscles").
  - Intermediate gets numbers only.
  - Advanced adds the energy split and the remaining grams.
- **Home:**
  - The greeting uses the first name.
  - The next step adapts: "Edit profile" with no targets, "Add food" with targets.
  - The habits strip updates live, for example "Weighed today" right after saving a weight.
- **Navigation:** Home · Food · Add · Progress · Learn, with a raised Add button. The Add sheet holds all 8 entry points.
- **Learning links:** "Why does this matter?" offers 4 related lessons, each opens, and the "not yet reviewed by a dietitian" note shows.
- **Display options:**
  - Portuguese is complete on the screens checked.
  - Extra large text works on Home.
  - Tap targets are padded to 48 dp (`materialTapTargetSize: padded`).

## Bugs
1. **Raw field names shown to the user** (high: the first thing a new user may see).
   - **What happens:**
     - If the profile is saved incomplete, the targets card and Home say "We need … dateOfBirth, height, currentWeight, physiologicalCalculationProfile, activityLevel, primaryGoal".
     - It lists the calculation profile as missing, although "Prefer not to say" is a valid choice that the next sentence says is fine.
     - It happens in Portuguese too.
   - **Where:** `{fields}` in [Explanations.cs:77](../backend/src/Luma.Nutrition/Explanations.cs) is filled with property names.
   - **Also:** the form lets you save with nothing filled in. It only checks the safety questions.
2. **Level chips are clipped at large text** (medium, accessibility).
   - **What happens:** at Extra large, Settings shows "Beginner: explain things s…", "Intermediate: I know the bas…", "Advanced: show me the num…".
   - **Why:** `ChoiceChip` labels are one line ([widgets.dart](../mobile/lib/ui/widgets.dart) `Choice`).
   - **Also affected:** every `Choice` with long labels, including the same choice in onboarding and the activity levels.
3. **The bottom nav breaks words in Portuguese at Extra large** (medium).
   - **What happens:** "Alimentaç/ão" and "Progress/o", and the labels sit at different heights.
   - **Where:** `NavigationBar` in [home.dart](../mobile/lib/screens/home.dart).
4. **Date of birth is free text in `YYYY-MM-DD` only** (medium).
   - **What happens:** "13/05/1990", the usual Brazilian format, is silently dropped and then reported as missing (see bug 1). Nothing tells the user it was rejected.
   - **Where:** [onboarding.dart:167](../mobile/lib/screens/onboarding.dart).

### Fixed (same day)
All four are fixed and checked on screen, in both languages, at Normal and Extra large text. Screenshots: `review-phase1/fixed-*.jpg`.

1. **Field names:**
   - The sentence now reads "To estimate your energy needs, Luma still needs your date of birth, height and main goal" (PT: "…a Luma ainda precisa de: data de nascimento, altura e objetivo principal").
   - The optional calculation profile is no longer listed as missing; its own sentence explains it.
   - `MissingFields` still returns the codes, so the API is unchanged.
2. **Clipped options:**
   - Options that are phrases are now full-width rows with a round check mark (`OptionRow`). They grow with the text and are announced as selected or not.
   - Short options stay chips, and every chip label can now wrap (`ChipText`).
   - The large-text tests now also fail on text that is cut off with a fade, which is how the colour chips, the habits strip and the Compare months chips were found and fixed too.
3. **Nav labels:**
   - Labels grow up to 1.2× and the screens above use the full size.
   - The PT Food tab is now "Diário", matching the "Diário alimentar" screen title.
   - A new test (`nav_labels_test.dart`) measures the labels with real Roboto in both languages at 1×, 1.3×, 2× and 3×.
4. **Date of birth:**
   - Accepts 13/05/1990, 13.05.1990, 13-05-1990 and 1990-05-13, and shows saved dates as 13/05/1990 with the hint DD/MM/YYYY.
   - An impossible date (31/02) says "Please enter a real date, for example 13/05/1990." and saves nothing.
   - A calendar button opens a picker that starts on the year.

Tests after the fixes: 1083 unit, 242 integration and 303 app tests passed; `flutter analyze` is clean.

## Inconsistencies (low)
- **Learn tab:** the "Start here" card's button says "Continue learning" even when no lesson has been started.
- **"Start" weight on Home:**
  - It is 78.0 kg (the profile weight) before the first weigh-in.
  - After the first weigh-in it becomes that weigh-in (77.6 kg), and "Latest" shows the same value.
- **Home progress card for a new user:**
  - It says "This review looked at 1 week(s). 0 recent week(s) had enough weigh-ins and food logs, and your diary covered about 0% of days."
  - That is technical, says "week(s)", and is discouraging on day one. It shows at every level.
- **Progress tab:** "0/5 Days logged" has an unexplained denominator. It counts days so far this week, but nothing says so.
- **Spacing on Learn:** the Portion guide and Compare foods cards touch, while the module cards below have gaps.
- **Record weight dialog:** Cancel is a small text button *above* a full-width Save, rather than side by side as in other dialogs.

## Clarity for someone with no nutrition knowledge
**Good:**
- Home's Beginner sentences.
- The consent text.
- The lesson language ("A calorie (kcal) is a unit of energy…").
- "A rough entry still helps, and you can correct it later."

**Needs work:** a beginner meets these on the profile form, before any of the plain-language help:
- "Reference weight for protein (optional)": the label is cut off and the idea is unclear.
- "Calculation profile… The energy equation uses a different constant for male and female physiology."
- "Macro style" with "Balanced / Higher protein / Lower carbohydrate…", with no explanation of "macro".
- The Beginner Home still shows four gram bars (protein, carbs, fat, fibre) under the sentences, and the kcal number appears four times (ring, "kcal left", two sentences).

## Recommendations (in order)
1. **Fix bug 1:**
   - Map field codes to friendly names in EN and PT: "date of birth, height, weight, activity level, main goal".
   - Don't list the calculation profile as missing.
   - In the form, mark the required fields and point to the first missing one before saving.
2. **Use a date picker for date of birth,** or accept DD/MM/YYYY in PT and MM/DD/YYYY in EN, with an error when the value can't be read.
3. **Let chip labels wrap** (or use a vertical radio list for long options), and add a large-text test that checks for clipped text, not just overflow.
4. **Bottom nav at large text:** use shorter PT labels ("Diário", "Evolução") or keep labels on one line with a smaller maximum scale.
5. **Make the profile form beginner-friendly:**
   - Split it into short steps.
   - Hide "Reference weight", "Macro style" and "Main type of exercise" under "More options" for Beginners.
   - Reword the calculation profile ("Which body type should the estimate use?").
6. **Calm the Beginner Home:**
   - Show the gram bars only for protein and fibre, or move all four bars under "Show details".
   - Drop one of the duplicate kcal mentions.
   - Hide the weekly review sentence until there are 2+ weeks of data.
7. **Small copy fixes:** "Start learning" when no lesson has been started; "Days logged this week"; consistent dialog buttons; the gap on Learn.

## Not checked
- A real phone or screen reader (VoiceOver/TalkBack). Only the widget tests cover semantics.
- High-contrast mode and the other colour themes on screen. These are covered by the contrast tests.
- Food logging, barcode, photo and Coach flows. These are later phases, and Coach would send data to the AI provider.

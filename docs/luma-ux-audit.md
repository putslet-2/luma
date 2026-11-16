# Luma UX audit: beginner-first review

Date: 2026-11-13. App reviewed at a 375 × 812 phone size (web build) against the real local API, as a first-time user
with no nutrition knowledge. "Before" screenshots are in [ux-audit/before/](ux-audit/before/). Fixes and "after"
screenshots are tracked in the **Status** column and in [luma-ux-improvements.md](luma-ux-improvements.md).

## Screen inventory (37)
| Area | Screens |
|---|---|
| Start | Sign in / Create account, Forgot password, Reset password, Health consent, Onboarding (profile form), Targets summary |
| Home | Home dashboard, Add sheet, "Why does this matter?" sheet, Record weight, Record activity, Record habits, Record measurements |
| Food | Food diary, Log a meal (Recent · Search · Ideas · Describe · Photo), Barcode scanner, Review your meal, Change food picker, Edit item, Create your own food, Fasting |
| Progress | Progress, Weekly report, Monthly report, Compare months (Premium), Weight chart, Check-in |
| Learn | Luma Academy, Module, Lesson + quiz, Portion guide, Compare foods |
| Other | Coach, Settings, Edit profile, Delete account, Paywall, AI usage |

## Scenarios (first-time user)
| | Scenario | What happens today | Friction |
|---|---|---|---|
| A | Create account and onboard | Sign-up → consent → **one 5-screen-long form** (21 inputs) → targets card full of numbers | Long; jargon ("calculation profile… constant", "Macro style", "Reference weight for protein"); no progress, no going back; optional fields mixed with required ones; an empty save is allowed |
| B | Understand calories | Learn → "What is a calorie?" (2 taps), or Home → "Why does this matter?" | Works well. The lesson is clear |
| C | Log a first breakfast | Add food → Search → type → pick → choose **Breakfast** → Save (6 taps) | The search screen says "· Dinner" (time-based) with no way to change it there; results are "per 100 g"; Portuguese names in English; database badges; drinks ranked above the food; macros shown before saving; small "Meal saved" bar half covered by a tooltip |
| D | How much protein do I need? | Home sentence "Protein: 0 g of about 94 g…" + Protein lesson | Grams mean little to a beginner; the portion guide (a palm per meal) isn't linked from there |
| E | Check weekly progress | Progress → This week card, See weekly report | Contradicting numbers ("1 of 5 days" vs "0% of days"); "week(s)"; very long page with equal-weight sections |
| F | Back after 3 days away | Home suggests the next meal as if nothing happened | No welcome back; nothing guilt-inducing either (good) |
| G | Correct a wrong weight | **Not possible.** No weight list, no edit, no delete; a second weigh-in on the same day adds another entry | Wrong numbers stay in the trend forever |
| H | API unreachable | "Can't reach Luma right now. Check your connection." + Try again | Clear; shown as plain red text with no icon; already-loaded screens keep their data (good) |

## Findings
Priorities: **Critical** blocks a core task or misleads; **High** causes regular friction for the target audience;
**Medium** is noticeable but has a workaround; **Low** is polish.

| # | Priority | Where | What is wrong | Why it creates friction | Improvement | Benefit | Status |
|---|---|---|---|---|---|---|---|
| 1 | Critical | Progress, weight | A weigh-in can't be corrected or deleted, and same-day weigh-ins pile up (Scenario G) | A typo (87.6 for 78.6) distorts the trend and the weekly review forever | Same-day weigh-in replaces the earlier one; a "Recent weigh-ins" list with delete and Undo | Mistakes are harmless | Fixed |
| 2 | Critical | Onboarding | One long form with 21 inputs, technical terms and no progress | People with little tech confidence give up or guess | Short steps (about you → body → activity & goal → food → safety) with a progress bar, Back without losing answers, autosaved draft, "Optional" shown on optional fields, examples and plain wording | Finishes in about 2 minutes without help | Fixed |
| 3 | High | Onboarding end | Targets card lists numbers and equations (BMR, factor) | Overwhelming right at the start | A plain "Your plan" summary: about X kcal a day, explained as "energy for your day", with 3 simple habits; numbers folded under "How was this worked out?" | The first impression is calm and clear | Fixed |
| 4 | High | Home (Beginner) | The calorie number appears 4 times; 4 gram bars plus 4 sentences; technical weekly review text | Answers "how am I doing?" only after reading a wall of numbers | Home = **How am I doing** (one sentence + ring) → **Next step** → **Progress** snapshot. Beginners see protein and fibre in words; bars and grams behind "See details". Advanced keeps everything | The three key questions are answered at a glance | Fixed |
| 5 | High | Log a meal | Five tabs with cut-off labels ("Recen…", "Describ…"); the meal is fixed by the clock | Unclear what each tab does; breakfast logged at night ends up as "Dinner" until the review screen | Scrollable tabs with full labels; meal chooser at the top, starting from the time of day | Every option is readable; the right meal from the start | Fixed |
| 6 | High | Food search | Results show only "kcal / 100 g", database badges, Portuguese names in English | Beginners don't know what 100 g looks like; badges are noise | Show a typical portion when there is one ("1 unit ≈ 65 g · 64 kcal"); badge only when the food is your own; plain empty state with examples | Choosing a food doesn't need maths | Partly: badges, explanation and empty state fixed; typical portion in results still open |
| 7 | High | Save meal | A small "Meal saved" bar, partly covered by a tooltip; no undo; Save can be tapped twice | "Did it save?"; accidental duplicates | Clear confirmation ("Breakfast: banana added · 64 kcal") with Undo; Save disabled while saving | Confidence and no duplicates | Fixed |
| 8 | High | Review meal | Carbs, fat and fibre on every line for everyone | Beginners are pushed to understand macros before saving | Beginners see kcal per food and the total; the nutrient line is behind "Nutrients" | Logging stays simple | Fixed |
| 9 | High | Progress | Contradicting stats; "week(s)"; the check-in is pre-set to 3/3/3; page is very long | Mixed messages and accidental check-ins | One consistent "This week" summary; review text only with enough data; check-in starts empty with plain labels | Trustworthy, shorter page | Fixed |
| 10 | High | Everywhere | First load shows a blank page with a tiny spinner | Looks broken on slow connections | Skeleton cards in the shape of the page | Feels fast and stable | Fixed |
| 11 | High | Design system | Dark mint look doesn't match Luma's sage / cream / beige / gold / forest identity; spacing and radii are ad hoc | Feels like separate screens, not a calm wellness product | Brand tokens (colour, type, spacing, radius) and a "Sage" default palette; cards, buttons and inputs read from them | Consistent, premium look | Fixed |
| 12 | Medium | Home | No welcome back after a few days away (Scenario F) | A returning person isn't sure where to restart | A gentle "Welcome back, Sam — start with your next meal" when nothing was logged for 3+ days; never a missed-days count | Returning feels easy | Fixed |
| 13 | Medium | Home → protein | Protein target only in grams (Scenario D) | 94 g means nothing to a beginner | "About a palm-sized portion at each meal" with a link to the portion guide | Protein becomes concrete | Fixed |
| 14 | Medium | Errors | Errors are plain red text without an icon or next step | Colour alone carries the meaning | Error panel with icon, plain text and an action | Clear and accessible | Fixed |
| 15 | Medium | Date picker | English uses US conventions (Sunday first, "Mon, Jan 1") while the app is British | Inconsistent with DD/MM fields | `en-GB` locale | Consistent dates | Fixed |
| 16 | Medium | Record weight | Cancel above a full-width Save | Unusual order; Cancel easy to miss | Standard dialog actions | Familiar pattern | Fixed |
| 17 | Medium | Search screen | Raw "Barcode number" field and a data-source paragraph on the first view | Clutter before the main action | Barcode number behind "Type the number instead"; sources moved to the bottom of results | One clear action | Fixed |
| 18 | Low | Learn | "Continue learning" when nothing is started | Small inconsistency | "Start learning" | — | Fixed |
| 19 | Low | Learn | Portion guide and Compare cards touch | Uneven spacing | Same gap as the rest | — | Fixed |
| 20 | Low | Progress | "0/5 Days logged" | Unclear denominator | "Days logged this week" | — | Fixed |
| 21 | Low | Home | "Start" weight switches from profile weight to first weigh-in | Confusing | Keep the profile weight as start | — | Open (product decision) |

## Accessibility findings
- **Fixed today:** clipped option labels at large text, nav labels breaking mid-word, and the large-text tests now catch text that is cut off.
- **Contrast:** checked by the existing palette tests (all palettes, normal and high contrast), including the new Sage palette.
- **Touch targets:** 48 dp minimum (`MaterialTapTargetSize.padded`); option rows are at least 48 dp tall.
- **Screen readers:** nutrient progress and the fasting timer read as sentences; option rows announce their selected state. The meal-saved confirmation should be announced (finding 7).
- **Colour alone:** errors (finding 14) and the selected chip/row state, which also uses a check mark.
- **Not tested here:** a real Android back button, TalkBack/VoiceOver on a device.

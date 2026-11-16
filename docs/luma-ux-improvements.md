# Luma UX improvements: what changed

Date: 2026-11-13. This is the follow-up to the [UX audit](luma-ux-audit.md). Each finding there now has a Status.
Screenshots: [before](ux-audit/before/) and [after](ux-audit/after/), taken at 375 × 812.
- After 01–10 come from the web build against the local API.
- After 11–16 (onboarding) are rendered from a widget test with real Roboto, because the new test account's sign-in could not be used in the browser (see "Not checked").

## Test results
| Suite | Result |
|---|---|
| `flutter analyze` | no issues |
| App (`flutter test`) | 337 passed (was 303) |
| Backend unit | 1091 passed (8 new) |
| Backend integration (`luma_test`) | 245 passed (3 new) |

## Before → after
| Area | Before | After | Finding |
|---|---|---|---|
| First load | Blank page, tiny spinner ([before 01](ux-audit/before/01-home-loading-blank.jpg)) | Skeleton cards in the page's shape, gentle pulse, still when reduced motion is on ([after 01](ux-audit/after/01-home-skeleton.jpg)) | 10 |
| Home, Beginner | kcal shown 4 times, 4 gram bars, technical weekly text ([before 02](ux-audit/before/02-home-beginner.jpg)) | One big "calories left today", one plain sentence, protein as "a palm-sized portion", portion guide link, bars behind "See all nutrients", no Quick actions ([after 02](ux-audit/after/02-home-beginner.jpg)) | 4, 13 |
| Onboarding | One long form, 21 inputs, jargon ([before 13](ux-audit/before/13-onboarding-long-form.jpg), [14](ux-audit/before/14-onboarding-jargon.jpg)) | 5 short steps with a progress bar, "why we ask" lines, examples, required fields pointed out, technical options folded ([after 11–15](ux-audit/after/11-onboarding-step1.png)) | 2 |
| End of onboarding | Numbers and equations | "Your plan": about 1740 calories a day, the good-day range, three habits, the working-out folded ([after 16](ux-audit/after/16-plan-summary.png)) | 3 |
| Add food | Cut-off tabs, meal fixed by the clock ([before 03](ux-audit/before/03-log-meal-search-empty.jpg)) | "Add what you ate", full tab labels, "Which meal?" chooser at the top ([after 03](ux-audit/after/03-add-food-meal-and-tabs.jpg)) | 5 |
| Search | Database badges, barcode field and source paragraph on first view ([before 04](ux-audit/before/04-log-meal-results.jpg)) | No badges for official tables, "per 100 g" explained, barcode number behind a link, sources only with results, a helpful "nothing found" ([after 04](ux-audit/after/04-search-results.jpg)) | 6, 17 |
| Review | Macros on every line ([before 05](ux-audit/before/05-review-meal.jpg)) | Beginners: kcal per food and total, "Nutrients" folded; the meal choice carries over ([after 05](ux-audit/after/05-review-beginner.jpg)) | 8 |
| Save | Small "Meal saved" bar ([before 06](ux-audit/before/06-meal-saved.jpg)) | "Added to Breakfast: banana · 64 kcal · Undo" ([after 06](ux-audit/after/06-meal-saved-undo.jpg)) | 7 |
| Errors | Plain red text ([before 07](ux-audit/before/07-offline-error.jpg)) | Icon + text everywhere, announced to screen readers; page-level panel with "Try again" ([after 08](ux-audit/after/08-error-with-icon.jpg)) | 14 |
| Weight | No way to fix a typo; same-day entries pile up ([before 15](ux-audit/before/15-record-weight.jpg)) | Same-day weigh-in corrects the first, "Today's weight updated to 78.6 kg (was 87.6 kg) · Undo"; Recent weigh-ins have delete + Undo; Cancel and Save side by side ([after 07](ux-audit/after/07-record-weight.jpg), [09](ux-audit/after/09-weight-corrected.jpg)) | 1, 16 |
| Progress | "0/5", contradicting review text, check-in pre-set to 3/3/3 ([before 09](ux-audit/before/09-progress-top.jpg), [11](ux-audit/before/11-progress-review-checkin.jpg)) | "1 of 5 · Days with food logged this week"; the review waits for about two weeks of data; check-in starts empty, explains the scale, Save enabled only when all three are picked ([after 10](ux-audit/after/10-progress-week.jpg)) | 9, 20 |
| Dates | US order ([before 12](ux-audit/before/12-date-picker-us.jpg)) | British English: "Friday 13 November", Monday-first calendar | 15 |

## How each change works
### Onboarding (finding 2, 3)
- **Steps:** About you → Your body → Activity and goal → How you eat → Health check. "Step N of 5" is shown with a progress bar; a screen reader hears "Step 2 of 5. Your body".
- **Back, including the phone's back button:** returns to the previous step with every answer kept.
- **Autosave without storing health data on the phone:**
  - Each Next saves the answers so far to the server, marked as not finished (`safetyQuestionnaireCompleted: false`).
  - On the next launch the session treats that profile as still onboarding (`Session.draftProfile`). The person resumes at the first step that still has a gap.
  - A failed draft save doesn't block anyone. The final save reports any problem.
- **Validation:** date of birth, height and weight ("Luma needs this to work out your plan."), activity and goal ("Please choose one.") and the health check, each shown next to its field.
- **Wording:**
  - "Calculation profile" is now "Which body should the estimate use? (optional)", with a plain explanation.
  - "Macro style" gets "\"Macros\" are protein, carbohydrate and fat. Balanced suits most people." It sits with the reference weight under "More options (optional)".
  - Number fields show examples ("For example 165").
- **Edit profile** keeps the single page, with the same wording.

### Goal weight by age (added after the review)
- **What the person sees:**
  - Under the goal weight field: "For your age and height, a healthy weight is about 53–70 kg."
  - From 60: "…From age 60 the healthy range is a little higher."
  - A goal below the range gets a gentle note: "This goal is below the healthy range for your age and height. A goal of at least 53 kg is safer." When the goal is to gain weight, a goal above the range gets one too.
  - On Home, the same sentence sits under Start · Latest · Goal in "Your progress", so the goal can be compared at a glance. The dashboard works it out from the saved profile (`home.weight.healthyRange`).
  - The note never blocks saving. The existing safety rule still refers anyone whose weight-loss goal is below a BMI of 18.5 to a professional.
- **Where the range comes from:**
  - The server: `POST /api/nutrition/healthy-weight-range` (needs sign-in and health consent).
  - Height and date of birth go in the body, not the address, and nothing is stored.
  - It works in kg and lb, gives no range under 18 (adult ranges don't apply), and updates as the person edits height or date of birth in Edit profile.
- **Rules (`NutritionRuleSet`, configurable):**
  - Adults: BMI 18.5–24.9 (WHO).
  - From 60: BMI 22–27 (Lipschitz 1994, the band Brazil's Ministry of Health / SISVAN uses for older adults).
  - Weights are rounded inwards, so the range never reaches outside the band.
  - Like the rest of the rule set, these values are not yet clinically reviewed.

### Home (finding 4, 10, 12, 13)
- **Order:** Today → Next step → Habits → Progress. Quick actions are hidden for Beginners, since the Add button holds them all.
- **Welcome back:**
  - The backend returns `lastMealDate`, the last earlier day with food.
  - After 3+ days without meals, the next step is "Welcome back · Good to see you. Start wherever feels easy". It never counts missed days.
- **Shared loading and error states:** `LoadState`, `Skeleton` and `ErrorLine` in `widgets.dart`, used by Home, Progress, reports, Learn and tools.

### Food logging (finding 5–8, 17)
- **Tabs:** always scrollable, so labels are never cut.
- **Meal chooser:** above the tabs. The recent and ideas panels reload for the chosen meal, and the review starts on it.
- **Save:**
  - Shows what was added, the calories, and Undo. Undo deletes exactly the added items using the `addedItemIds` the server returns.
  - Double-tap duplicates were already prevented by the idempotency key; that is unchanged.
- **Beginners:** the level is kept on the session when Home loads (`Session.level`). It changes presentation only.

### Weight (finding 1, 16)
- **Backend:** `AddWeightAsync` updates the day's existing entry, keeping its id. It also removes older duplicates from that day and returns `previousWeightKg`.
- **Undo after a correction:** re-saves the earlier value. **Undo after a new weigh-in:** deletes it.
- **Progress, Recent weigh-ins:** each row has a delete button, named for screen readers ("Delete weigh-in, Fri 13 Nov, 78.6 kg"). There is no confirmation dialog because Undo is offered instead.
- **Dialogs:** the theme makes filled buttons full width, which stacked dialog buttons. `dialogAction` gives dialog buttons their normal width, so Cancel and Save sit side by side in all eight dialogs.

## Design system
`mobile/lib/ui/tokens.dart`:
- **Colours:** cream page, paper cards, beige lines, forest actions, sage highlights, soft gold accents, plus dark-mode pairs.
- **Spacing:** 4 / 8 / 12 / 16 / 24 / 32.
- **Radii:** 8 badges, 12 inputs and rows, 14 buttons, 18 cards, 24 sheets.

"Sage" is the default palette. The other palettes, high contrast and large targets still work and are covered by the contrast tests.

**Shared components:**
- `OptionRow` (long choices)
- `ChipText`
- `Folded` (show/hide with expanded state)
- `LoadState` / `Skeleton`
- `ErrorLine` (icon + live region)
- `dialogAction`

## Accessibility
- **Large text:**
  - Every screen is still checked at 2× and 3× with no overflow and no faded text.
  - New in the check: onboarding step 1, the food step with options open, and the plan summary.
  - The 3× check found a weigh-in row overflow, now fixed.
- **Screen readers:** these are announced:
  - errors, the skeleton ("Loading") and the check-in confirmation;
  - the step label, and the expanded/collapsed state of folded sections;
  - the delete buttons' day and value.
- **Colour alone:** errors have an icon, selected options have a check mark, and the check-in confirmation has a tick.
- **Motion:** the skeleton pulse, the step fade and the progress-bar animation stop when the system asks for reduced motion.
- **Android back:** handled in onboarding (previous step) and Log a meal (refreshes on close). It was not tried on a device.

## Remaining issues
| Priority | Issue | Why it's open |
|---|---|---|
| Medium | Search ranking puts drinks first ("Banana nectar" above raw bananas) | Server-side ranking; needs its own change and tests |
| Medium | Search results still show kcal per 100 g, not a typical portion | Portions are only loaded after a food is picked; showing them in results needs the search API to return them |
| Medium | Duplicate warning for the same food in the same meal | Save is idempotent and Undo is offered, but there is no "you already added this today" hint |
| Low | "Start" weight switches from the profile weight to the first weigh-in (finding 21) | Changing what "start" means is a product decision, and an integration test pins today's behaviour |
| Low | Meal chips wrap to two lines at 375 pt ("Snacks" alone on the second row) | Works; a segmented control would look tidier |
| Low | Snackbars with Undo close after 8 seconds | May be short for some people; screen readers keep them open |

## Not checked
- **Onboarding in the browser:**
  - The auto-mode safety check blocked reading the new test account's password, so I didn't sign it in.
  - The onboarding screenshots come from a widget test with the same widgets, theme and Roboto. The flow, autosave and resume are covered by `onboarding_test.dart`.
- **The weigh-in row alignment fix:** made after the browser session ended. It is covered by the 3× text test, but no new screenshot was taken.
- **Devices:** a real phone, TalkBack/VoiceOver and the Android back button on a device.
- **Portuguese on screen:** all new strings have PT versions and the screens were checked in tests only.

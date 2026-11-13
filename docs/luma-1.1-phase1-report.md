# Luma 1.1, Phase 1 report: Home, navigation and experience level

Date: 2026-11-13. Scope: Phase 1 from [luma-1.1-plan.md](luma-1.1-plan.md). Nothing is committed.

## What was built

### Backend
- **Experience level** (`Beginner` / `Intermediate` / `Advanced`) on the profile.
  - Stored as text and used for presentation only.
  - `PUT /api/profile` accepts `experienceLevel` (leaving it out keeps the current value).
  - `PUT /api/profile/experience-level` changes only the level: no recalculation, no new calculation history, and an audit entry `profile.experience_level_changed`.
  - It needs sign-in, health consent and a profile (401 / 403 / 404 otherwise).
- **First name**: optional, up to 50 characters, trimmed.
  - Sent with `PUT /api/profile`: leaving it out keeps it, and `""` removes it.
  - It's included in the data export (part of the profile).
- **Dashboard `home`**: first name, level, units, goal, weight overview, meals logged today, activity minutes today, and whether any activity was recorded.
  - The weight overview has start, latest, target, trend and "weighed today".
  - It reads only the first and latest weigh-ins up to the requested date, not the whole history.
  - Future weigh-ins are ignored.
  - Without weigh-ins, the start weight is the profile weight and the latest is `null`; nothing is invented.
- **Migration** `ExperienceLevelAndFirstName`: existing users get `Intermediate` (today's level of detail), and the first name is nullable. It was applied to the development database when the API restarted.

**Changed from the plan:**
- The first name lives on the profile and is sent with `PUT /api/profile`, not with `PUT /api/account`. There is no account-edit endpoint, and the profile is already the "about you" record that goes into the export.
- The next step is picked in the app, not on the server. It depends on the phone's local time; the app has a pure function with unit tests.

### App
- **Navigation:** Home · Food · Add · Progress · Learn.
  - "Add" is a raised button that opens a menu: add food, scan barcode, take photo, record weight, record activity, ask Coach.
  - Coach moved to Home (quick action) and the Add menu.
  - Settings moved behind the profile button on Home.
- **Home** (`screens/home_dashboard.dart`):
  - A greeting for the time of day, with the first name if one is set, and the date.
  - **Next step:** one suggestion with a reason and a button.
    - Rules in `logic/next_action.dart`: check targets first; then the meal that fits the time; protein below half late in the day; a weigh-in at most once a week, in the morning; a short walk in the afternoon; closing the day in the evening.
    - It never warns and never gives more than one suggestion.
  - **Today so far:** a calorie ring and kcal left.
    - Beginner: plain sentences for calories, what's left, protein, fibre, carbohydrate and fat.
    - Intermediate: the bars.
    - Advanced: the bars plus the energy split by percentage and the grams remaining.
    - Over target, the text says "One day doesn't undo your progress", with no warning colours.
    - "Why does this matter?" opens short topic summaries that lead to Learn.
  - **Today's habits:** meals logged, activity, weighed today.
  - **Your progress:** start, latest and goal weight; change since the start; the trend (or "appears after two weeks of weigh-ins"); the weekly progress lines.
  - **Quick actions** and the fasting card (when a plan is active).
- **Food** tab: the previous Today screen as a diary.
  - It has a compact eaten / target / left line, the meals, fasting set-up and "mark complete".
  - Removing an item now asks for confirmation first.
- **Learn** tab: 8 topics in English and Portuguese (calories, how weight loss works, protein, carbohydrates, fat, fibre, why weight goes up and down, logging without stress).
  - Every topic says "Not yet reviewed by a registered dietitian".
- **Onboarding / Edit profile:** a first name field and "How much do you know about nutrition?". New users start on Beginner; editing keeps the saved level.
- **Settings:** the same question. Changing it saves straight away and says "Your targets haven't changed".
- **Log meal** can open directly on search, photo or the barcode scanner (used by Home and the Add menu).

## Fixed along the way
- **Activity flag bug** (found by a new test): "activity recorded today" was always true, because SQL `SUM` over no rows returns 0, not null. It now groups the rows, so "nothing recorded" stays false.
- **Not-configured screen unreadable in dark mode:** the title and the code used the theme from outside the app (dark text on a dark background). Found during the browser check and fixed, with a regression test (it fails without the fix).
- **Invalid weight/activity said "Something went wrong":** it now says what to fix ("Enter your weight as a number, for example 72.5.").
- **"Add" label:** the existing `addFood` string is just "Add", which is unclear in a menu. The new menu and Home use "Add food".
- **New dialogs at 3× text:** they overflowed, so they're now scrollable (caught by the large-text tests).

## Tests
| Suite | Result |
|---|---|
| Backend unit (`Luma.Nutrition.Tests`) | 1016 passed |
| Backend integration (`luma_test`) | 196 passed (13 new in `ExperienceLevelApiTests`) |
| App (`flutter test`) | 217 passed (was 171) |
| `flutter analyze` | no issues |

**New backend tests:**
- Default level.
- Onboarding stores the level and name.
- Older clients keep the level and name.
- `""` removes the name.
- Invalid level and too-long name are rejected.
- Changing the level never changes targets or calculation history, at every level.
- The same profile gives identical targets at every level.
- 401 / 403 / 404.
- Home data with nothing recorded and with weigh-ins, meals and activity.
- Ownership: another user's data isn't visible.
- Export.

**New app tests** (`test/home_test.dart`, plus additions to `accessibility_test.dart` and `app_config_test.dart`):
- All next-step rules.
- Greeting and default meal by time.
- Learn topics complete in EN and PT.
- Home greeting.
- "Not recorded" weights.
- Change and trend.
- The level changes explanations but never numbers (Beginner / Intermediate / Advanced).
- Advanced percentages.
- "Why does this matter?" to a topic.
- The five tabs, and that Add opens a menu without changing tab.
- Recording a weight (including invalid input).
- Remove confirmation (cancel keeps the item).
- The profile form sends name and level.
- Settings changes the level through the new endpoint only.
- Home, Learn, a topic and both dialogs fit at 2× and 3× text, with and without high contrast.
- The not-configured screen is readable in dark mode.

## UI check (browser at phone size, 375 × 812)
Profile web build against the local API, with a throwaway account (deleted afterwards):
- Sign-in, then Home: greeting with the name, next step, Beginner explanations, habits, progress (78.0 → 77.1 kg, goal 70.0) and quick actions.
- Add menu, then Record weight: the invalid value shows the new message, the valid value saves (POST 200), and Home updated right away ("Weighed today", latest 76.8 kg, change −1.2 kg).
- Learn: list, then a topic with the "not reviewed" note.
- Food: the diary with the compact summary and meals.
- Profile button, then Settings: changed to Advanced, saw "Your targets haven't changed". Home then showed the energy split and grams remaining, with the same 1655 kcal left as Beginner.
- Two layout issues found and fixed: the quick-action buttons were full width (now they wrap), and the Protein and Fat icons looked alike.

Not checked in the browser: Portuguese text on the new screens (covered by the string completeness tests, not visually), the camera and barcode scanner (no camera in the browser), and an iPhone or Android device.

## Left over / for later phases
- **Lesson review:** the 8 Learn topics need a registered dietitian's review before launch (`reviewed: false`).
- **Weekly lines on Home:** the progress card shows the existing weekly-review sentences, which are dry for beginners (e.g. "This review looked at 1 week(s)…"). Phase 3's weekly report is the right place to rewrite them.
- **Removed from Food:** the weekly progress lines and the full nutrient bars. Both are now on Home.
- **Next-step tuning:** the rules are a first pass. With real use it may be worth not repeating a suggestion the person dismissed.
- **APKs:** the APKs on the Desktop are the earlier build. Rebuild them to try Phase 1 on the phone; the tunnel URL stays the same while the tunnel runs.
- Phases 2–4 have not started.

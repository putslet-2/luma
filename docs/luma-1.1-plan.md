# Luma 1.1: Beginner experience, Academy and progress reports. Assessment and plan

Written 2026-11-13 after reading the current app (`mobile/lib`) and API (`backend/src`).

**Status:** Phase 1 done ([report](luma-1.1-phase1-report.md)). The first name ended up on the profile (`PUT /api/profile`) rather than the account, and the next step is chosen in the app. **Phase 2 done** ([report](luma-1.1-phase2-report.md)): Luma Academy, 30 lessons, server-scored quizzes and lesson progress, all Free. **Phase 3 done** ([report](luma-1.1-phase3-report.md)): weekly and monthly reports, weight and measurement charts, manual habits and body measurements, and a Premium monthly PDF (QuestPDF, Community licence). **Phase 4 done** ([report](luma-1.1-phase4-report.md)): portion guide, food comparison, and a Coach that adapts to experience level and links to lessons.

## 1. Current feature inventory

| Area | What exists today | Where |
|---|---|---|
| Navigation | 4 tabs: **Today · Progress · Coach · Settings** | `screens/home.dart` (`HomeShell`) |
| Today (dashboard) | Date, calories eaten/left with a ring, protein/carbs/fat/fibre bars, meals by type with edit/delete, "Add food", fasting card, weekly trend line, ad banner (now off) | `home.dart` (`TodayScreen`), `GET /api/dashboard` |
| Food logging | Search (TACO, Ciqual, Open Food Facts, USDA), barcode, household measures (spoons, cups), recent foods, favourites, repeat, Brazilian meal ideas, AI text, AI photo, voice, user-created foods, review-before-save | `log_meal.dart`, `quick_add.dart`, `suggestions.dart`, `barcode_scanner.dart` |
| Progress | Log weight, weight list, activity (type + minutes), wellbeing (energy/hunger/mood 1–5), weekly review with target-adjustment proposal (accept/reject) | `tabs.dart` (`ProgressScreen`), `WeeklyReviewService` |
| Coach | Chat, AI consent, quota meter, locked state | `tabs.dart` (`CoachScreen`), `CoachService` |
| Settings | Profile edit, language, display (text size, contrast, large targets, colour palette), membership, AI consent, export, delete | `tabs.dart` (`SettingsScreen`) |
| Onboarding | Sign-up → health consent → profile form (measurements, sex for calculation, activity, goal, macro style, diet, allergies, safety questions) → target summary | `auth.dart`, `onboarding.dart` |
| Nutrition engine | BMR/TDEE/targets/macros/safety referrals, explanation codes in EN/PT | `Luma.Nutrition` |
| Weekly progress engine | Weekly summaries (weigh-ins, average weight, logged days, average calories, activity minutes, wellbeing), weight trend from weekly averages (never one weigh-in), diary completeness | `WeeklyProgressReviewService` |
| Accessibility | Text scaling (multiplies the system size), high contrast, large targets, screen-reader labels, contrast tests | `ui/widgets.dart`, `accessibility_test.dart` |
| Membership | Free/Premium, 2 lifetime AI interactions, fair use, Premium macro styles, server-side entitlements | `AiUsageService`, `MembershipService` |

**Not present:** experience level, first name, lessons, water, sleep, steps, habits, body measurements, monthly report, charts (there is no chart library; the trend is text), food comparison, portion guide, PDF.

## 2. Architecture assessment

The base is sound for this work:
- **Calculations live in the backend.** The pure engine sits in `Luma.Nutrition`, and services and controllers are thin. Reports belong there too: a pure `ProgressReportCalculator` with unit tests, and a service that loads only the date range it needs.
- **Every query is scoped by the JWT user.** New tables follow the same pattern: a `UserId` column, an index on `(UserId, Date)`, and cascade delete with the account. They also go into the export.
- **The app only displays what the server returns.** It uses `provider` plus one `Session`, plain screens, and EN/PT strings in `l10n/strings.dart`.
- **Weaknesses to watch:**
  - `tabs.dart` holds Progress, Coach and Settings in one 500-line file. It gets split as those screens change.
  - The Today screen loads the dashboard and fasting separately.
  - There's no chart widget.

## 3. Reusable components and services

| Need | Reuse |
|---|---|
| Daily numbers, remaining, macro progress | `GET /api/dashboard`, `NutrientBar`, calorie ring |
| Weekly averages, weight trend, logging consistency | `WeeklyProgressReviewService` (pure, tested), already "never one weigh-in" |
| Weight, activity, wellbeing entries | `TrackingService`, existing tables |
| Explanations in EN/PT | `ExplanationText` (backend), `strings.dart` (app) |
| Food values for comparison | `FoodService.SearchAsync` / `GetFoodAsync` (verified sources, per 100 g, portions) |
| Portion sizes | `HouseholdMeasures` (spoons, ladles, cups, units with gram weights) |
| Premium checks | `MembershipService.PlanAsync`, `entitlements`, `PremiumFeatureTile`, paywall |
| AI calls | `AiUsageService.RunAsync` (quota, idempotency), `CoachService` context |
| Layout | `AppPage`, `Section`, `Muted`, `Choice`, `ErrorLine`, display controls, palettes |

## 4. Missing functionality (by phase)

- **Phase 1:**
  - Experience level (onboarding and Settings).
  - First name (optional).
  - Dashboard redesign: greeting, next action, quick actions, habits strip, progress card.
  - Beginner explanations and "Why does this matter?".
  - New navigation.
- **Phase 2:**
  - Academy: 6 modules, about 30 lessons in EN and PT.
  - Quizzes.
  - Lesson progress.
- **Phase 3:**
  - Weekly report page and monthly report.
  - Charts.
  - Body measurements.
  - Habits: water, sleep, steps (manual).
  - PDF.
- **Phase 4:**
  - Portion guide.
  - Food comparison.
  - Coach adapted to experience level, with lesson links.

## 5. Database changes (EF migrations)

| Table / column | Purpose |
|---|---|
| `profiles.ExperienceLevel` (Beginner/Intermediate/Advanced, default Intermediate for existing users) | Presentation only, never used by calculations |
| `accounts.FirstName` (optional, ≤ 50 chars) | Greeting |
| `learning.lesson_progress` (UserId, LessonId, CompletedAt, QuizScore, QuizTotal; unique (UserId, LessonId)) | Academy progress. Lesson **content** is not in the database (see 7) |
| `tracking.body_measurements` (UserId, Date, WaistCm, HipsCm, NeckCm, ChestCm, ThighCm, ArmCm, all optional; unique (UserId, Date)) | Measurements, stored in cm and shown in cm or in |
| `tracking.habit_entries` (UserId, Date, WaterMl, SleepMinutes, Steps; unique (UserId, Date)) | Optional daily habits. Meals-logged and activity come from existing tables |

No stored report tables. Reports are calculated on request from the raw data, so they're never stale or contradictory. (`WeeklyReview` stays for the target-proposal flow.)

## 6. API changes

- `PUT /api/profile`: adds `experienceLevel`. `PUT /api/account`: `firstName`.
- `GET /api/dashboard`: adds `nextAction`, `habitsToday`, `latestWeight` and `weightTrend`, all from real data.
- `GET /api/learn/modules` returns modules and lessons with progress. `GET /api/learn/lessons/{id}` returns the content in the request language. `POST /api/learn/lessons/{id}/complete` takes optional quiz answers; the score is checked on the server.
- `GET /api/reports/weekly?weekStart=` and `GET /api/reports/monthly?month=2026-11`, plus `/pdf` if PDF is approved.
- `GET/POST/PUT/DELETE /api/body-measurements`.
- `GET/PUT /api/habits/{date}`.
- `GET /api/foods/compare?a=&b=&grams=`: two foods, same amount, values from the database, plus neutral difference sentences.
- Coach: adds `experienceLevel` to its context. No other endpoint changes; the quota is unchanged.

## 7. Risks

1. **Health education content.**
   - About 30 lessons in two languages: I can write them from mainstream public-health guidance (WHO, EFSA, the Brazilian dietary guidelines), plainly and without medical claims.
   - They still need review by a registered dietitian before launch, like the nutrition rules.
   - They'll be marked `reviewed: false` until then.
2. **Navigation change.**
   - Moving Coach and Settings off the bottom bar changes how existing users find them.
   - Proposal: Coach on Home and as a floating action; Settings as a profile button on Home's top bar.
3. **Visual portion guide.**
   - Real food photos need licensed images that I can't make or source here.
   - Proposal: simple drawn illustrations (hand guide: palm, fist, cupped hand, thumb), the existing household measures and real gram weights, always labelled "approximate".
   - Photos can replace the drawings later if you provide them.
4. **PDF.** Needs a new dependency (backend `QuestPDF`, under its free Community licence for small organisations, or the app-side `pdf` package). The spec says "if this fits"; I suggest it's the last step of Phase 3.
5. **Charts.**
   - A chart library would be a new dependency.
   - Proposal: a small custom line chart (Flutter `CustomPaint`), accessible with a text summary for screen readers.
6. **Encouraging over-tracking.**
   - Reports never call a week a failure, and they show missing data as "not recorded".
   - There are no streaks that punish.
   - Weighing more than once a day gets no extra weight in trends.
7. **Scope.**
   - Four phases is a lot.
   - Each phase ends with tests, a UI check in the browser and a report.
   - I'll stop if something critical fails.
8. **Experience level must not change numbers.** Tests check that targets are identical for all three levels.

## 8. Recommended order and Free/Premium split

| Phase | Contents | Free / Premium |
|---|---|---|
| 1 | Experience level, first name, new Home (greeting, today, next action, quick actions, progress card), beginner explanations, **new navigation: Home · Food · Add · Progress · Learn** (Coach on Home + Add; Settings from Home's top bar) | All Free |
| 2 | Academy: 6 modules / about 30 lessons, quizzes, progress, "Why does this matter?" links into lessons | All Free (the spec says essential education must not be paywalled) |
| 3 | Weekly report, monthly overview, weight and measurement charts, body measurements, habits (water, sleep, steps), PDF last | Free: weekly report, current and previous month, charts, measurements, habits. **Premium ("advanced reports")**: monthly comparisons over 3/6/12 months, macro trend detail, PDF export |
| 4 | Portion guide, food comparison, Coach adapted to level (Beginner: plain words and examples; Advanced: numbers and detail) and linking to lessons | Free: guide, comparison. Coach unchanged: 2 lifetime interactions, then Premium |

Each phase: backend unit and integration tests, app widget tests, `flutter analyze`, a browser check at phone size, then a short report of changed files and anything left over.

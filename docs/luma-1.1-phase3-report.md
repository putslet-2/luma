# Luma 1.1, Phase 3 report: reports, charts, measurements and habits

Date: 2026-11-13. Scope: Phase 3 from [luma-1.1-plan.md](luma-1.1-plan.md). Nothing is committed.

## What was built

### Free and Premium (as agreed)
| Free | Premium ("advanced reports", the existing `AdvancedReports` entitlement) |
|---|---|
| Weekly report (any past week) | Carbohydrate, fat and energy split in reports |
| Monthly report for this month and last month, with the comparison | Older months |
| Weight chart over 30 or 90 days | Weight chart over 180 or 365 days |
| Body measurements and habits, with their charts and averages | 3, 6 and 12 month comparison |
| Lesson links from report highlights | Monthly PDF |

Protein and fibre stay Free everywhere. Locked parts show a lock and open the Premium screen; they never show fake or blurred numbers.

### Backend
- **New data:**
  - `health.body_measurements`: one row per person and day. Waist, hips, neck, chest, thigh and arm, each optional, stored in cm.
  - `health.habit_entries`: one row per person and day. Water (ml), sleep (minutes) and steps, each optional and entered by hand.
  - Migration `HabitsAndBodyMeasurements`. Both tables are included in the data export (`bodyMeasurements`, `habitEntries`) and deleted with the account.
- **Endpoints** (sign-in and health-data consent required):
  - `GET /api/habits?from=&to=` · `GET|PUT /api/habits/{date}`:
    - Limits are water 0–10,000 ml, sleep 0–1,440 min and steps 0–100,000. Anything outside returns 400 `habit_out_of_range` with the fields named.
    - Sending all three values empty deletes the day.
  - `GET /api/body-measurements` · `PUT|DELETE /api/body-measurements/{date}`:
    - Values can be sent in cm or inches. They are checked against sensible ranges, and an empty form returns 400 `measurement_empty`.
  - `GET /api/reports/weekly?weekStart=`:
    - Weeks run Monday to Sunday.
    - The response includes day rows and links to the previous and next week.
    - A future week returns 400.
  - `GET /api/reports/monthly?month=` returns the month with week-by-week rows, the previous month and the change between them.
  - `GET /api/reports/trends?days=30|90|180|365` returns daily weigh-ins, weekly averages, the trend per week and the measurement series.
  - `GET /api/reports/compare?months=3|6|12` (Premium).
  - `GET /api/reports/monthly/pdf?month=` (Premium).
  - For any other period length, or a range a Free user can't open: 400 or 403 `premium_required`.
- **How the reports are calculated:**
  - Reports are calculated when requested (`ProgressReportCalculator` in `Luma.Nutrition`) and never stored.
  - Averages only count days that have a value. A missing value is `null` ("not recorded"), never 0.
  - Averages are rounded half away from zero.
  - Targets are only shown when the current target passed the safety check.
  - The weight trend needs at least 4 weigh-in days across 2 weeks. With less data it says so instead of guessing.
- **Highlights:**
  - Short, kind sentences in English and Portuguese, built from templates in `Explanations.cs`.
  - Topics: days logged, protein and fibre tips, weigh-ins, weight as a trend, activity, sleep, waist going down, lessons.
  - Most highlights link to the matching Academy lesson.
- **PDF:**
  - Built with QuestPDF 2026.9.2 under its free **Community licence** (free for organisations under US$1M a year in revenue; check this before launch).
  - Matches the app look: cream page, forest-green headings.
  - Written in the reader's language and units.
  - Contents: highlights, food, weight, week by week, activity and habits, measurements.
  - Footer: "estimates, not medical advice".
  - Each section stays together on one page.

### App
- **Progress tab (new):**
  - This-week card with the main numbers, two highlights and "See weekly report".
  - Report links: this month, last month, and compare months (Premium).
  - Weight chart with 30 / 90 / 180🔒 / 365🔒 chips. Dots are weigh-ins, the line is the weekly average. Below it: the trend per week, a legend, and a link to the "Why does my weight go up and down?" lesson.
  - Measurements card: latest values with their change, a waist chart, and "+ Add".
  - Habits card: today's water, sleep and steps beside this week's averages, and "Record".
  - The weekly review, check-in and recent weigh-ins from before are kept.
- **Weekly report:**
  - Week navigation.
  - Highlights with "Read the lesson".
  - Food card with a bar per day, and the Premium macro split behind a lock.
  - Weight, activity and habits, and measurements cards.
- **Monthly report:**
  - Comparison with last month and week-by-week rows.
  - PDF via the share sheet for Premium users; the Premium screen for Free users.
  - Older months open a locked view for Free users.
- **Compare months (Premium):** 3, 6 or 12 months, with an average-weight line and rows per month.
- **Recording:**
  - Add menu → "Record habits" and "Record measurements".
  - Short dialogs where every field is optional, with clear range messages.
  - Measurements are entered in the person's units.
- **Home:** the habits strip now shows water, sleep and steps chips once they're recorded today.
- **Premium screen:** "Advanced reports" no longer says "coming soon". The "Always free" line now lists weekly and monthly reports, 30/90-day charts, measurements, habits and the Luma Academy.
- **Charts:** a small chart widget of my own (`lib/ui/charts.dart`). Every chart has a screen-reader summary such as "Weight chart with 9 weigh-in days, from 82.1 kg to 80.5 kg.". No new package.

## Fixed along the way
- **Rounding:** 2012.5 became 2012 (banker's rounding). Now always half away from zero.
- **3× text:** measurement rows overflowed at the largest text size and now wrap.
- **Found in the browser check:**
  - The habits dialog's floating labels ran into the text above them, and the sleep labels were cut off ("Sleep (ho…"). The fields are now spaced, with a "Sleep" heading over short "Hours" / "Minutes" fields. The measurements dialog got the same spacing.
  - "75 min (last month: 0 min)" broke in the middle of the bracket. The "last month" part now goes on its own line.
  - Whole hours of sleep showed as "7 h 00 min". They now show as "7 h", in the app and the PDF.
- **Found in the PDF check:**
  - The Measurements section could split across pages, leaving "Latest: 11/11" alone on page 2. Sections now stay together.
  - The Portuguese title read "Novembro 2026". It now reads "Novembro de 2026".

## Tests
| Suite | Result |
|---|---|
| Backend unit (`Luma.Nutrition.Tests`) | 1062 passed (25 new in `ProgressReportTests`) |
| Backend integration (`luma_test`) | 234 passed (22 new in `ReportsApiTests`) |
| App (`flutter test`) | 273 passed (was 229) |
| `flutter analyze` | no issues |

- **Unit tests:**
  - Week and month boundaries; days elapsed in a partial period.
  - Averages that skip missing days, and null instead of 0.
  - Rounding.
  - Targets only when approved.
  - Trend thresholds; month comparison.
  - Every highlight rule and its lesson link, in both languages.
- **Integration tests:**
  - Habits: save, update, clear, range errors, future dates.
  - Measurements: cm and inches, empty, out of range, delete.
  - Weekly report numbers from real meals, weigh-ins, activity and habits.
  - Free users never receive carbs and fat.
  - Which months Free users can open.
  - Trend lengths, compare lengths, PDF access and a real `%PDF` in Portuguese.
  - Each person sees only their own data; consent is required.
  - Export and account deletion.
- **App tests:**
  - `test/progress_test.dart` (17), using a fake reports API in `test/reports_fixture.dart`:
    - The Progress tab and the locked chips.
    - Weekly navigation and lesson links.
    - Free monthly with the PDF paywall; the Premium PDF; the locked older month.
    - Compare months.
    - Both dialogs: what they send, empty fields as null, server range errors.
  - Home: habit chips, the Add menu items, and the navigation test.
  - Membership: the "Included in your plan" text.
  - Large-text and contrast checks now include Progress, the three report screens and both dialogs.

## UI check (browser at phone size, 375 × 812)
Profile web build against the local API (restarted to apply the migration, and again after the PDF fixes). I used a throwaway local account with 9 weigh-ins over 27 days, 5 days of meals this week, habits Monday to Friday, two measurement days and two activities. It was deleted afterwards (204, then 401).
- **Home:** the habits strip showed "1,750 ml water" and "8,000 steps". After recording 7 hours of sleep, a "7 h 00 min sleep" chip appeared straight away; whole hours now read "7 h".
- **Progress:**
  - This week: 5/5 days, 787 kcal/day, −0.1 kg, two highlights.
  - Weight chart: 9 dots, a weekly line, "Trend: −0.4 kg per week", and 180/365 locked.
  - Measurements: Waist 90.5 cm (−1.5 cm), Hips 103.0 cm (−1.0 cm), with a waist chart.
  - Habits: today's values beside week averages; sleep shows "not recorded" today.
- **Weekly report:**
  - Six highlights, four with "Read the lesson". The protein link opened the Protein lesson.
  - Day bars Monday to Friday, macro split locked.
  - The previous week showed "not recorded" everywhere, with gentle no-food and no-activity highlights.
- **Monthly report (November):** comparison with October, week-by-week rows, all cards. "Download PDF (Premium)" opened the Premium screen, where the outdated "coming soon" wording was found and fixed.
- **Dialogs:**
  - Habits: the layout issues were fixed and checked again after a rebuild. Saving showed "Habits saved" and updated Home.
  - A stray letter showed the range message.
  - The empty measurements form showed "Enter at least one measurement."
- **PDF:**
  - Premium can't be turned on in the local browser (no test accounts are configured, and I didn't change config).
  - Instead I temporarily added a step to the PDF integration test that saved the English and Portuguese PDFs to the scratchpad. I looked at them, then removed the step; the test file is back to its original.

**Not checked:** Premium screens in the browser (covered by app tests with a Premium fake, and by integration tests via the RevenueCat webhook); the Portuguese app screens on screen (covered by the string tables and tests); a real phone.

## Left over / for later
- **QuestPDF licence:** the Community licence fits only while revenue is under its limit. Confirm before launch, or switch to a paid licence.
- **Habits from the phone:** steps and sleep are entered by hand. Health Connect / HealthKit import would be a separate, consent-gated feature.
- **Chart detail:** charts have no tap-to-read values yet; the screen-reader summary and the numbers below cover that for now.
- **Dietitian review:** the report highlight wording should get the same review as the Academy lessons.
- **APKs:** the APKs on the Desktop predate Phase 3.
- Phase 4 hasn't started.

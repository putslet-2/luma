# Luma — personalized nutrition & adaptive goals

| Folder | What |
|---|---|
| `backend/` | ASP.NET Core 10 API, PostgreSQL (EF Core), xUnit tests |
| `backend/src/Luma.Nutrition` | Pure calculation engine: `INutritionCalculationService`, `IWeeklyProgressReviewService`, units, rules, EN/PT explanations; `FoodLogging/` validation of AI output, portion maths, food matching |
| `backend/src/Luma.Infrastructure` | Entities, `LumaDbContext` (schemas `account` / `health` / `nutrition`, encrypted columns), USDA client (search, portions, barcode), Claude coach + meal-understanding clients, encrypted photo store |
| `backend/src/Luma.Api` | Controllers (thin), application services, JWT auth, consent policy, rate limits, GDPR export/delete |
| `backend/docs/nutrition-calculation-assumptions.md` | Every formula, threshold and assumption |
| `backend/docs/balanced-macro/` | Balanced Macro Personalization Engine (spec v1.1): audit, calculation, safety validation report, example API responses |
| `backend/data/food-datasets/` | Official Ciqual (France) and TACO (Brazil) tables, imported at startup; licences in its README |
| `mobile/` | Flutter app (iOS, Android, web), English + Português |

> The nutrition rule set is **not clinically reviewed**. See the assumptions doc before any real-user launch.

## Local setup (this machine)

Installed per-user: Flutter 3.47 (`~/.local/flutter`), .NET 10 SDK (`~/.dotnet`),
PostgreSQL 18 (`~/.local/pgsql-18`, data in `~/.local/share/luma-pgdata`, dev-only `trust` auth on localhost).
None of these were added to your shell `PATH`; add them to `~/.zprofile` if you want them in your own terminal:

```bash
export PATH="$HOME/.dotnet:$HOME/.local/flutter/bin:$HOME/.local/pgsql-18/bin:$PATH"
```

Start PostgreSQL (after a reboot):

```bash
pg_ctl -D ~/.local/share/luma-pgdata -o "-c listen_addresses=localhost -p 5432" -l ~/.local/share/luma-pg.log start
```

### Secrets (never in source; stored with `dotnet user-secrets`)

Already set for development: `Auth:SigningKey` (random), `Usda:ApiKey` = `DEMO_KEY` (low rate limit; USDA is only a fallback now) and your `Anthropic:ApiKey`.
Open Food Facts needs no key.

```bash
cd backend/src/Luma.Api
dotnet user-secrets set "Usda:ApiKey" "<your free key from fdc.nal.usda.gov/api-key-signup>"
dotnet user-secrets set "Anthropic:ApiKey" "<your Anthropic API key>"   # enables the AI Coach, meal text and photo logging
```

### Run

```bash
cd backend && dotnet run --project src/Luma.Api --launch-profile http      # http://localhost:5299
```

```bash
cd mobile && flutter run -d chrome --web-port 8081 --dart-define=API_URL=http://localhost:5299
```

For a phone, use `flutter run` with the device connected and `--dart-define=API_URL=http://<your-mac-ip>:5299`
(start the API with `--urls http://0.0.0.0:5299` so the phone can reach it). iOS builds need CocoaPods.
The web port must be 8081 in development because that is the origin the API allows (CORS).

### App environments (`mobile/lib/config/app_config.dart`)

The app's only configuration is the environment and the API address, set at build time:

| `APP_ENV` | `API_URL` | Allowed in |
|---|---|---|
| `development` (default for debug/profile builds) | defaults to `http://localhost:5299`; `http://` and local-network addresses allowed | debug and profile builds only |
| `staging` | required, `https://`, public host | any build |
| `production` (default for release builds) | required, `https://`, public host | any build |

A release build with `APP_ENV=development`, no `API_URL`, `http://`, or a local/private address (localhost, 10.x,
192.168.x, 172.16–31.x, `.local`, …) shows "Luma isn't set up correctly" instead of contacting any server, so a
development address can't ship by accident. **There is no production URL yet**, so production builds stay blocked
until you have one. Requests time out (20 s, AI 90 s) and an unreachable server shows "Can't reach Luma".

### Android release

1. Create an upload key once and keep it out of the repository (and backed up):
   `keytool -genkeypair -v -keystore ~/luma-upload.jks -alias upload -keyalg RSA -keysize 2048 -validity 10000`
2. Create `mobile/android/key.properties` (git-ignored):
   ```
   storeFile=/Users/<you>/luma-upload.jks
   storePassword=…
   keyAlias=upload
   keyPassword=…
   ```
   Release builds refuse to run without it (they never fall back to the debug key).
3. Build the App Bundle for Google Play:
   ```bash
   cd mobile && APP_ENV=production API_URL=https://<your-api> tool/build_release.sh
   ```
   The script refuses non-https and local addresses, shrinks and obfuscates the code, and writes the symbols for crash
   reports to `build/symbols/android` (keep them, don't ship them). Play then delivers only each phone's own
   architecture and screen density.

Release builds also: never back up or transfer app data (the sign-in token is tied to the phone), and don't request
the advertising ID or Android ad-tracking APIs. The test APK used a *profile* build (development, http allowed).

### Test

```bash
cd backend && dotnet test            # 1080 unit tests + 242 integration tests (uses database luma_test)
```

```bash
cd mobile && flutter analyze && flutter test   # 286 tests, incl. large-text layouts, screen-reader labels, contrast
```

## API

`POST /api/auth/register|login` · `GET/POST /api/consents` · `GET/PUT /api/profile` · `PUT /api/profile/experience-level` ·
`GET /api/nutrition/targets/current` · `POST /api/nutrition/calculate` · `GET /api/nutrition/history` ·
`GET /api/nutrition/weekly-review` · `POST /api/nutrition/weekly-review/{id}/accept|reject` ·
`GET /api/foods/search?q=` (name or brand) · `GET /api/foods/{id}` (with portions) · `GET /api/foods/barcode/{code}` · `POST /api/foods` ·
`POST /api/meals/parse-text` · `POST /api/meals/analyze-photo` (drafts only — nothing saved) ·
`POST /api/meals` (the single save path; send `idempotencyKey`) · `GET /api/meals/daily` · `GET /api/meals/history` ·
`PATCH|DELETE /api/meals/items/{id}` · `PUT /api/meals/days/{date}/complete` ·
`POST|GET /api/weight-entries` · `POST /api/activity-entries` · `POST /api/wellbeing-entries` ·
`GET /api/progress/weekly` · `GET /api/dashboard` · `GET /api/fasting` · `PUT|DELETE /api/fasting/plan` · `POST /api/fasting/start|end` · `GET /api/membership` · `POST /api/webhooks/revenuecat` · `POST /api/coach/messages` · `GET /api/learn/modules` · `GET /api/learn/lessons/{id}` · `POST /api/learn/lessons/{id}/complete` · `GET /api/learn/portion-guide` · `GET /api/foods/compare?a=&b=&amount=` ·
`GET /api/habits` · `GET|PUT /api/habits/{date}` · `GET /api/body-measurements` · `PUT|DELETE /api/body-measurements/{date}` ·
`GET /api/reports/weekly|monthly|trends|compare` · `GET /api/reports/monthly/pdf` (Premium) · `GET /api/me/export` · `DELETE /api/me`

Send `Accept-Language: pt-BR` for Portuguese explanations.

## Luma 1.1, Phase 1: Home, navigation and experience level

- **Navigation:** Home · Food · Add · Progress · Learn. "Add" opens a menu: add food, scan barcode, take photo, record weight, record activity, ask Coach. Coach is also on Home; Settings is behind the profile button on Home.
- **Experience level** (Beginner / Intermediate / Advanced): asked in onboarding (new users start on Beginner), changeable in Settings. It's presentation only. The server never recalculates for it, and tests check that targets are identical at every level. Existing users were migrated to Intermediate.
- **First name** (optional, up to 50 characters): only used in the greeting.
- **Home:**
  - Greeting.
  - One next step, picked in the app from the dashboard data and the local time (`lib/logic/next_action.dart`). A weigh-in is suggested at most once a week.
  - Today's numbers, explained by level: Beginner gets sentences, Advanced gets the energy split and grams remaining.
  - Today's habits and progress. The start, latest and goal weights come from real weigh-ins, and a missing one shows as "not recorded".
  - Quick actions.
  - "Why does this matter?" links to Learn.
- **Learn:** replaced by Luma Academy in Phase 2 (below).
- `GET /api/dashboard` now also returns `home` (first name, level, units, goal, weight overview, meals and activity today).

Report: [docs/luma-1.1-phase1-report.md](docs/luma-1.1-phase1-report.md).

## Luma 1.1, Phase 2: Luma Academy

- **Learn tab = Luma Academy:** 6 modules (Energy basics, Nutrients, Building meals, Tracking well, Everyday habits, Understanding progress), 30 lessons in English and Portuguese. Free on every plan; it needs sign-in only, not health consent or Premium.
- **Content** lives in `backend/src/Luma.Nutrition/Learning/Content/*.json` (embedded in the build) and is checked on startup and by tests: both languages complete, ids unique, quiz answers valid. Every lesson is `reviewed: false` until a registered dietitian reviews it, and the app says so.
- **Quizzes:** 2 questions per lesson, scored on the server. The lesson endpoint never sends the answers; after checking, every question shows the right answer and why. Any score finishes the lesson (practice, not a test), retries are allowed, and the best score is kept.
- **Progress:** `learning.lesson_progress` (one row per person and lesson: first finish date, best and last score, attempts). Included in the data export and deleted with the account.
- **Home → "Why does this matter?"** now lists the matching Academy lessons (calories, protein, fibre, logging) and opens them.

Report: [docs/luma-1.1-phase2-report.md](docs/luma-1.1-phase2-report.md).

## Luma 1.1, Phase 3: reports, charts, measurements and habits

- **Progress tab:** this week at a glance, links to the weekly and monthly reports, a weight chart (dots = weigh-ins, line = weekly average, trend per week), body measurements with a waist chart, and today's habits beside the week's averages.
- **Reports** are calculated on request from your own entries and never stored. Missing values are "not recorded", never 0. Highlights are short, kind sentences (EN/PT) and most link to an Academy lesson.
- **Habits** (water, sleep, steps) and **body measurements** (waist, hips, neck, chest, thigh, arm; cm or inches) are entered by hand from the Add menu. They live in `health.habit_entries` and `health.body_measurements`, are part of the export, and are deleted with the account.
- **Free:** weekly reports, this and last month, 30/90-day charts, measurements, habits, protein and fibre. **Premium (`AdvancedReports`):** carbohydrate/fat/energy split, older months, 180/365-day charts, 3/6/12-month comparison and the monthly PDF.
- **PDF:** generated on the server with [QuestPDF](https://www.questpdf.com) under its free Community licence (`ReportPdf.cs`). That licence only covers organisations under its revenue limit (US$1M a year), so check it before launch.

Report: [docs/luma-1.1-phase3-report.md](docs/luma-1.1-phase3-report.md).

## Luma 1.1, Phase 4: portion guide, food comparison, level-aware Coach

- **Portion guide** (Learn → Practical tools, and the Food tab): hand-size rules of thumb (palm, fist, cupped hand, thumb) with simple drawings, plus 32 common foods with their spoon/ladle/unit weights. The weights come from `HouseholdMeasures`, the same table food logging uses. Everything is labelled approximate and not yet reviewed by a dietitian. Free; sign-in only.
- **Compare foods:** two foods side by side at 50/100/200 g, with values from the food sources (missing = "no value", never 0). The sentences say which has more of something, never which is better. Free.
- **Coach:** explains things to fit the person's experience level (Beginner: plain words and portions; Advanced: grams and detail). Levels never change targets or safety rules. It can suggest up to 2 Academy lessons; the server keeps only real lesson ids, and the app shows them as chips. The quota is unchanged.

Report: [docs/luma-1.1-phase4-report.md](docs/luma-1.1-phase4-report.md).

## Balanced macros (calculation 1.1.0)

Targets carry a `macros` object: protein from 1.2–1.6 g/kg of a **reference weight** (never current weight with
obesity; an optional validated `referenceWeightKg`/`referenceWeightLb` can be saved on the profile), fat 30 % by
default (20–35 %), carbohydrate as the remaining energy checked against the EFSA 45–60 % reference, and 25 g fibre a
day tracked separately. Optional `exerciseType` and `exerciseSessionsPerWeek` on the profile fine-tune protein only;
above 1.6 g/kg active users get a `proteinReview` item, never an automatic increase. When no validated split fits,
the grams are shown as a reference only (`isPrescriptive: false`). The coach gets this validated result read-only.
Details: [`backend/docs/balanced-macro/`](backend/docs/balanced-macro/02-calculation.md).

## Smart food logging (Sprint 2)

Search, describe or photograph a meal → review every item (food, portion, database nutrition, source, estimate
badges) → edit, swap or delete → save once. The AI only names foods and amounts; it has no field for nutrition
values. Nutrition comes from **Ciqual** (France/Europe) and **TACO** (Brazil) first, **Open Food Facts** for packaged
products and barcodes in Europe and Brazil (labelled community data), and **USDA** only as a fallback — every item
shows its source.
Photo portions are shown as estimates with a likely range and confidence, and foods on other plates are flagged.
Photos are checked by their bytes (JPEG/PNG/WebP, max 5 MB), stripped of hidden metadata (EXIF GPS location,
device, time; XMP; IPTC; comments) before they are stored or sent to the AI, encrypted on disk under a random
name, deleted as soon as the meal is saved, and otherwise purged after 24 hours. Saves carry a client-generated idempotency key, so retries and double taps
store the meal once.

## Intermittent fasting

Optional 12:12, 14:10 or 16:8 eating windows with a live timer on the Today screen. Not offered to people the
safety rules exclude (under 18, pregnancy/breastfeeding, eating-disorder history, diabetes medication, low BMI…);
re-checked after every profile change; fasts stop automatically after 24 h; ending early is always fine; calorie
targets are unchanged. Details in the assumptions doc, section 9.

## Membership (Premium) and ads

| | Free | Premium |
|---|---|---|
| AI: Coach, meal descriptions (text), meal photo recognition — and any future AI feature | **2 interactions in total**, for the life of the account, shared by every AI feature | Included, fair use (100 per day, configurable) |
| Custom macro distribution, advanced reports | 🔒 | ✓ (coming soon) |
| Ads | Small non-personalised banner on Today and Progress | None |
| Everything deterministic: targets and calculations, food search and manual logging, barcode, quick add, meal suggestions (TACO, no AI), weight tracking, weekly progress, dashboard, fasting, data export/deletion | ✓ | ✓ |

- One interaction is one **successfully completed** AI request. AI outages, invalid AI output, server errors and
  declined requests consume nothing; invalid uploads are rejected before anything is reserved.
- Every AI call goes through `AiUsageService`, backed by an auditable ledger (`account.ai_interactions`: interaction id,
  feature, request id, status, plan, timestamps). Quota is reserved under a row lock before the AI is called and
  committed only on success, so parallel requests can't exceed it. Send an `Idempotency-Key` header: retries replay the
  result without being charged again.
- When the free interactions are used, AI endpoints return HTTP 402 `AI_QUOTA_EXCEEDED` with `freeLimit`,
  `usedInteractions`, `remainingInteractions` and `upgradeAvailable`. The app shows the remaining interactions, a
  locked state with an upgrade button, and keeps manual logging available. `GET /api/membership` returns `aiUsage` and
  `entitlements`; `GET /api/membership/ai-usage/history` lists the ledger.
- Interactions made while Premium don't touch the free pool: when Premium ends, unused free interactions are still
  there and spent ones stay spent.
- Abuse protection: per-user rate limits, at most 2 AI requests in flight per account, and a daily cap on free
  interactions per network across accounts (keyed hash, never the raw IP). Details: `backend/docs/ai-usage/`.
- Premium is decided **on the server** from RevenueCat webhooks (idempotent by event id, late/older events ignored,
  cancellation keeps access until expiry, `EXPIRATION` ends it, `TRANSFER` moves it). The app only starts purchases.
- Ads are never personalised (`nonPersonalizedAds`), family-safe (`G` rating), never shown during meal logging or on
  safety screens, and never shown to people whose profile says automated targets aren't appropriate (e.g.
  eating-disorder history). No health data is sent to the ad network.
- **Macro styles**: Balanced is free. High Protein, Lower Carb and Higher Carb are Premium, checked on the server
  (`403 premium_required` when a Free account picks one). A style chosen while Premium stays saved; while the account is
  Free its targets are calculated as Balanced (with an explanation), and Premium brings the chosen style back.
- **Test Premium** (`POST /api/membership/test-activate?days=7`, max 31; `days=0` ends it) needs all three: the
  Development or Testing environment, `Membership:AllowTestActivation` (on in `appsettings.Development.json`), and the
  account's email in `Membership:TestAccounts`. Everyone else gets 404, and the API refuses to start if the flag is on
  in any other environment. Add your test account once:
  `dotnet user-secrets set "Membership:TestAccounts:0" "you@example.com"` (in `backend/src/Luma.Api`).
- **Ads are off** (`Membership:AdsEnabled=false`) until the app asks EEA/UK users for ad consent (Google UMP / IAB TCF).
- Behind a load balancer or reverse proxy, list it in `ForwardedHeaders:KnownProxies` (IPs) or
  `ForwardedHeaders:KnownNetworks` (CIDR) so rate limits and the per-network free AI cap see real client addresses.

### To go live (needs your accounts)

1. **App Store Connect / Google Play Console**: create the subscription products (e.g. `luma_premium_monthly`, yearly).
2. **RevenueCat**: create a project, add both apps and products, create an entitlement named **`premium`** attached to
   them, and an offering. Copy the public SDK keys and pass them to the app build:
   `--dart-define=REVENUECAT_APPLE_KEY=appl_… --dart-define=REVENUECAT_GOOGLE_KEY=goog_…`
3. **RevenueCat webhook**: URL `https://<your-api>/api/webhooks/revenuecat`, with an Authorization header value you
   invent (a long random string). Save the same value on the server:
   `dotnet user-secrets set "RevenueCat:WebhookAuthorization" "Bearer <the value>"` (production: your secret store).
4. **AdMob**: create the apps and banner units; replace the test app IDs in `android/app/src/main/AndroidManifest.xml`
   and `ios/Runner/Info.plist`, and pass unit IDs with `--dart-define=ADMOB_BANNER_IOS=… --dart-define=ADMOB_BANNER_ANDROID=…`.
   In AdMob **Blocking controls → Sensitive categories**, block weight loss, diet/supplements, dating, gambling, alcohol.
5. **Store listings**: privacy labels (no tracking; ads non-personalised), subscription terms, and the restore button
   (already in the paywall). iOS builds need CocoaPods installed.

## Faster logging

**Add food → Recent** (the first tab; new users start on Search instead):

- **Same as yesterday**: adds every item from yesterday's meal of the same kind in one tap.
- **Favourites**: tap ☆ on a meal on the Today screen to save it ("My usual breakfast"), then add it whole in one tap.
- **Foods you often log**: the foods logged most in the last 60 days, with last time's amount; **+** adds it.
- Values are copied exactly as logged before (including your own corrections), with no AI and nothing to review.
  Each add shows **Undo** for a few seconds and is safe against double taps and retries.
- **Scan barcode** (Search tab) reads EAN/UPC product barcodes with the camera and looks them up in Open Food Facts.
  The camera image stays on the phone. If the camera isn't allowed or available, people can type the number.

API: `GET /api/meals/recent-foods`, `POST /api/meals/repeat`, `GET/POST /api/favourites`,
`POST /api/favourites/{id}/log`, `DELETE /api/favourites/{id}`. Favourites are included in the data export and deleted
with the account.

## Spoons, ladles and cups (no scale needed)

Most people don't own a kitchen scale, so common foods can be logged in household measures: colher de sopa/chá,
colher de servir, escumadeira, concha, xícara, copo, pote, fatia, pedaço, unidade, folha, filé, bife, punhado.

- When a food is picked, the amount starts at its usual measure (e.g. **1 concha** of beans, **1 escumadeira** of rice,
  **1 unidade** of pão francês). One list switches between grams and the measures; big **−**/**+** buttons change the
  amount by half a measure, so nobody has to type "0.5".
- Weights are typical Brazilian home measures (`HouseholdMeasures` in `Luma.Nutrition`) and are shown as "≈ grams".
  Foods are recognised by name in Portuguese or English; foods with no rule get no measure rather than a guess. Liquids
  in ml always get copo/xícara/colher (standard volumes).
- Meal ideas are given in measures too ("1½ × colher de sopa · Aveia (≈22.5 g)"), and are saved that way, so the
  Today screen shows "1 × concha (100 g)". Changing the number of spoons on Today keeps the same measure.
- Meal descriptions ("2 colheres de sopa de arroz") are matched to these measures as well.
- The weights are approximate and haven't had a clinical review yet.

## Meal ideas (Brazilian)

**Add food → Ideas** suggests everyday Brazilian meals for the meal being logged: pão francês with queijo minas, cuscuz
with egg, tapioca, arroz com feijão with chicken, beef, fish, eggs or tofu, Romeu e Julieta, and more.

- Every food is a TACO food (the Brazilian food composition table), so the numbers are verified, not made up by AI.
- Portions are resized to the user's share of the daily target for that meal (breakfast 25 %, lunch 35 %, dinner 30 %,
  snack 10 %), between 0.7× and 1.5× the usual portion, rounded to 5 g. Coffee and olive oil keep a fixed amount.
  Without a target, usual portions are shown.
- Meals that don't fit the user's eating style (pescatarian, vegetarian, vegan), preferences (lactose free, gluten free,
  halal/no pork) or allergies (gluten, milk, egg, peanut, nuts, fish, honey; English or Portuguese) are left out.
  If an allergy can't be checked automatically, the app asks the user to check the ingredients.
- **Add this meal** adds it with the portions shown, with Undo; amounts can be changed afterwards on the Today screen.
- A different idea comes first each day. The catalog is in `MealSuggestionService.Catalog`.

API: `GET /api/meals/suggestions?mealType=Lunch&date=…`, `POST /api/meals/suggestions/{id}/log`.

## Speak your meal

**Add food → Describe → Speak your meal**: say what you ate ("two slices of bread with cheese and a coffee with milk");
the words appear in the text box as you speak. Check or fix the text, then tap **Find foods** as usual.

- The phone (or browser) turns speech into text, on the phone itself when it can. Luma never receives audio, only the
  text you send, so it works and costs the same as typing a description.
- Listens in English or Brazilian Portuguese, following the app language. Stops after 4 seconds of silence or when you
  tap **Stop listening**. Spoken words are added after anything already typed.
- If the microphone isn't allowed, nothing was heard, or the phone can't recognise speech, the app says so and you can type.
- Permissions: iOS `NSMicrophoneUsageDescription` and `NSSpeechRecognitionUsageDescription`; Android `RECORD_AUDIO`.
  Not yet tried on a real phone.

## Forgot password

Sign in → **Forgot password?** → type your email → Luma emails a one-time link. Opening it (or pasting the code from
the email under **I have a code**, on a phone) lets you choose a new password, and signs you in.

- The link works once, for 30 minutes; asking again replaces the previous link; at most 3 emails per hour per account.
- The answer is the same whether or not the email has an account, so nobody can use it to find out who uses Luma.
- Only a SHA-256 hash of the link is stored. A reset signs out every other device.
- **While running locally, emails aren't sent**: each one is saved as a file in `~/.luma/outbox/` (readable only by you).
  Open the newest `.eml` file to get the link.
- **Before going live**: set up an email provider. `Email:Mode` = `Smtp` with `Email:SmtpHost`, `SmtpPort`, `SmtpUser`,
  `Email:From` and `Email:AppUrl` (your app's address) in configuration, and the password in your secret store
  (`dotnet user-secrets set "Email:SmtpPassword" "…"` locally). Without it, reset emails are not sent and an error is
  logged. On phones, the link needs universal links / app links set up to open the app; until then people paste the code.

## Easier to see and use (accessibility)

Settings → **Display** (text size is also on the first screen, before sign-in):

- **Text size**: Normal / Large (1.3×) / Extra large (1.6×). It multiplies the phone's own text-size setting
  (capped at 3×), so people who already enlarged text on their phone keep that.
- **Colours**: Green (Luma's default), Rose, Lavender, Peach or Ocean (`mobile/lib/ui/palettes.dart`), each in light
  and dark mode. Every palette is tested for readable text (WCAG AA 4.5:1; AAA 7:1 in high contrast).
- **High contrast**: near-black/white backgrounds and strong borders; text meets WCAG AAA (7:1).
- **Bigger buttons**: taller buttons, chips and fields with more space to tap.
- **Screen readers** (VoiceOver/TalkBack): progress bars, the calories-left number and the fasting timer are read as
  one clear sentence (e.g. "Protein: 40 of 100 g"); decorative parts are hidden.

Choices are saved on the device. `mobile/test/accessibility_test.dart` checks every main screen at 2× and 3× text
on a small phone with no overflow, plus the spoken labels and colour contrast.

## Not done yet / before production

- Clinical review of `NutritionRules`, `WeeklyReviewRules` and the household measure weights.
- Production key management (Data Protection keys and JWT key in a vault), refresh tokens, email verification.
- Privacy policy and terms (texts and in-app links), DPA with the AI provider, data-retention schedule, and a DPIA
  (GDPR Art. 35 — health data). Bump `ConsentPolicies.CurrentPolicyVersion` when the policy changes: everyone is asked
  to consent again.
- EEA/UK ad consent (UMP) before turning `Membership:AdsEnabled` on.
- A production API URL (`https://`) for `APP_ENV=production` builds, and the Android upload key.
- Full audit and remaining items: `docs/apk-audit-2026-11-12.md`.
- Push reminders, offline support, app icons/branding, store builds.

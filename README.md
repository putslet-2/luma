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

For a phone, use `flutter run` with the device connected and `--dart-define=API_URL=http://<your-mac-ip>:5299`.
iOS builds also need CocoaPods (`brew install cocoapods` or `sudo gem install cocoapods`), which isn't installed yet.
The web port must be 8081 in development because that is the origin the API allows (CORS).

### Test

```bash
cd backend && dotnet test            # 1004 unit tests + 140 integration tests (uses database luma_test)
```

```bash
cd mobile && flutter analyze && flutter test   # 146 tests, incl. large-text layouts, screen-reader labels, contrast
```

## API

`POST /api/auth/register|login` · `GET/POST /api/consents` · `GET/PUT /api/profile` ·
`GET /api/nutrition/targets/current` · `POST /api/nutrition/calculate` · `GET /api/nutrition/history` ·
`GET /api/nutrition/weekly-review` · `POST /api/nutrition/weekly-review/{id}/accept|reject` ·
`GET /api/foods/search?q=` (name or brand) · `GET /api/foods/{id}` (with portions) · `GET /api/foods/barcode/{code}` · `POST /api/foods` ·
`POST /api/meals/parse-text` · `POST /api/meals/analyze-photo` (drafts only — nothing saved) ·
`POST /api/meals` (the single save path; send `idempotencyKey`) · `GET /api/meals/daily` · `GET /api/meals/history` ·
`PATCH|DELETE /api/meals/items/{id}` · `PUT /api/meals/days/{date}/complete` ·
`POST|GET /api/weight-entries` · `POST /api/activity-entries` · `POST /api/wellbeing-entries` ·
`GET /api/progress/weekly` · `GET /api/dashboard` · `GET /api/fasting` · `PUT|DELETE /api/fasting/plan` · `POST /api/fasting/start|end` · `GET /api/membership` · `POST /api/webhooks/revenuecat` · `POST /api/coach/messages` · `GET /api/me/export` · `DELETE /api/me`

Send `Accept-Language: pt-BR` for Portuguese explanations.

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
| AI photo logging | 3 per week (resets Monday 00:00 UTC) | Unlimited |
| AI Coach | 5 messages per week | Unlimited |
| Ads | Small non-personalised banner on Today and Progress | None |
| Everything else (food logging, meal descriptions, targets, weekly review, fasting, data export/deletion) | ✓ | ✓ |

- Only successful AI results count toward the allowance. Limits return HTTP 402 `premium_required`; the app explains
  when it resets and offers Premium.
- Premium is decided **on the server** from RevenueCat webhooks (idempotent by event id, late/older events ignored,
  cancellation keeps access until expiry, `EXPIRATION` ends it, `TRANSFER` moves it). The app only starts purchases.
- Ads are never personalised (`nonPersonalizedAds`), family-safe (`G` rating), never shown during meal logging or on
  safety screens, and never shown to people whose profile says automated targets aren't appropriate (e.g.
  eating-disorder history). No health data is sent to the ad network.
- Development: `POST /api/membership/test-activate?days=7` (or the "Activate test Premium" button) simulates Premium.
  It is enabled only in `appsettings.Development.json`.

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
- Privacy policy text, DPA with the AI provider, data-retention schedule, and a DPIA (GDPR Art. 35 — health data).
- Push reminders, offline support, app icons/branding, store builds.

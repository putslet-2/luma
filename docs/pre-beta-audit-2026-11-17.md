# Luma pre-beta audit (17 Nov 2026)

This audit covers the app as shipped in `mobile/build/app/outputs/flutter-apk/luma-tester.apk` and the API it talks to. It looks at UX, functionality, security and performance.

**What was tested and how:**
- **Data and backend:** a scripted API run (`audit-e2e`) against the local API. Every check reads the data back from the server.
- **Screens:** the Flutter web build of the same code, run in the browser pane on two throwaway accounts (`audit-ui`, `audit-ui2`) on the same local API. The pane is about 290 CSS px wide, which is narrower than any real phone (360–430 px), so text truncation shown here is a worst case.
- **The APK itself** was not run on a phone. I inspected it as a file.
- **Afterwards:** all three throwaway accounts were deleted through `DELETE /api/me`. A database check found 0 accounts and 0 orphan rows left. `quick-demo@example.test` was not touched.

Screenshots are in [`pre-beta-audit/`](pre-beta-audit/). Files `01`–`48` show the app before the fixes, and files `50`–`57` show it after them.

## Verdict

The core loop works end to end. Every feature listed below was tested and its data persists in the backend. Reports, the PDF and the charts use the real data.

I fixed 11 UX issues and 2 functional bugs: the chart axis and sign-out. Both test suites pass.

**Blockers before a wider or public beta:**
1. **The API that testers reach runs in the `Development` environment, publicly through ngrok.** The OpenAPI document is public, and test Premium activation is switched on for allowlisted emails. Run the beta API with `ASPNETCORE_ENVIRONMENT=Staging`.
2. **There is no privacy policy or terms link in the app** (H4 from the 12 Nov audit, still open). This is legal text the team must supply.
3. **There is no production build path yet.** There is no stable HTTPS API and no upload key (`mobile/android/key.properties` is missing), so a store release build can't be made. I did not fake one.
4. **Food search ranking is poor for the most common case** (see R1). This doesn't block a closed beta, but it will be the first complaint.

## 1. API configuration

| Question | Finding |
|---|---|
| URL in the tester APK | `https://reactive-phosphate-ligament.ngrok-free.dev`, built with `APP_ENV=staging`. The `localhost:5299` string inside the APK is only the development default constant and is not used. |
| Build type | Flutter **profile** build, not release. `kReleaseMode` is false. Because `APP_ENV=staging`, the app still rejects http and localhost URLs. |
| Production rules (app) | `AppConfig` already refused http and localhost in production. **New:** it also refuses temporary tunnel hosts (ngrok, trycloudflare, loca.lt, localtunnel, serveo, localhost.run, pinggy, devtunnels and similar) with `api_url_temporary`. Staging may still use a tunnel for the beta. Tested in `app_config_test.dart`. |
| Production rules (build script) | **New:** `mobile/tool/build_release.sh` exits before building if a production `API_URL` is a tunnel host. I checked that it exits 1 both for the ngrok URL and for `http://localhost`. |
| Release signing | Gradle refuses a release build without `key.properties`. R8 minification and resource shrinking are on for release. |
| Test Premium activation (server) | `POST /api/membership/test-activate` needs all three of: `Membership:AllowTestActivation`, a Development or Testing environment (startup throws in any other environment if the flag is set), and an email on `Membership:TestAccounts`. Otherwise it returns 404. I confirmed the 404 for a normal account. |
| Test Premium activation (app) | The button appears only when the server sends `testActivationAvailable: true`. It was `false` and hidden for the normal accounts tested. In Staging or Production the server can never send `true`. |

## 2. Security findings

| # | Severity | Finding | Status |
|---|---|---|---|
| S1 | **High** | The beta API runs as `Development` and is public via ngrok. `GET /openapi/v1.json` returns 200 through the tunnel, test activation is live for allowlisted emails, and developer exception detail may be returned. | **Open.** Restart the API with `ASPNETCORE_ENVIRONMENT=Staging` at a moment that suits the testers. This audit was told not to restart it. |
| S2 | Info | Every endpoint requires sign-in except the intended public ones: register, login, forgot-password, reset-password, the RevenueCat webhook (which checks its own shared secret), `/health`, and OpenAPI in Development only. | **Verified, and now guarded by a test.** New `AuthorizationCoverageTests` lists every route. It fails if a route lacks `[Authorize]`, and calls every protected route anonymously, expecting 401. Both tests pass. Anonymous `curl` checks also returned 401. |
| S3 | Info | Health endpoints return 403 until Art. 9 consent is given. | Verified by the e2e script. |
| S4 | Medium | The tester APK is a profile build. Its debug manifest allows cleartext traffic, and it includes the Dart VM service. | Acceptable for a closed beta. Store builds must be release builds (see §5). |
| S5 | High | No privacy policy or terms link (H4). | Open. Needs legal text. |
| S6 | Info | Free AI quota (2 interactions) and the Premium gates (PDF, 180/365-day trends, month comparison) are enforced on the server with `403 premium_required`, not only hidden in the UI. | Verified. |

No secrets were printed or typed during the audit.

## 3. Functional test results

The API run had 27 checks. 26 passed. The one failure was the "blocked before consent" check on a re-run of an already-consented account, which is expected. The UI run used a new account. All data shown in the UI was checked against the API.

| Flow | Result | Evidence |
|---|---|---|
| Registration and Art. 9 consent | ✅ | 01, 02 |
| Onboarding (5 steps, validation, plan) | ✅ Saved and read back (height, weight, goal). Targets were calculated (1,610–1,660 kcal). | 03–09, 56, 57 |
| Beginner, Intermediate and Advanced levels | ✅ Each level persists and changes how much Home explains. | 10, 45, 46 |
| Dashboard | ✅ Calories left, macros, next step and progress all match the logged data. | 10–12 |
| Food logging | ✅ Searched "banana", logged 1½ units (85 kcal, saved as 97.5 g), Undo works. The API logged 10 days of meals, and the daily diary sums matched. | 13–16 |
| Weight | ✅ Validation works and the entry persists. | 17, 18 |
| Body measurements | ✅ Waist and hips persist and show on Progress and in the report. | 24, 25 |
| Habits | ✅ Water, sleep and steps persist and appear in the weekly averages. | 26, 27, 51 |
| Weekly report | ✅ Days logged, average kcal, protein, fibre, weigh-ins, habits and lessons all match the data. | 20, 21, 53 |
| Monthly report | ✅ Matches the data (API run: average 78 kcal over 10 days, −1.1 kg). | 29 |
| Monthly PDF | ✅ Premium: a 2-page PDF with real data. ✅ Free: 403, and the UI shows a lock. | 30, 48 |
| 30/90-day charts | ✅ Free users get 30 and 90 days. Premium users get 180 and 365. The chart axis bug is fixed. | 22, 23, 47, 50 |
| Academy and quiz | ✅ The quiz is scored on the server, and completion survives a reload (the count went 0→1). | 32–36, 52 |
| Portion Guide | ✅ Loads, and the categories expand. | 37, 38 |
| AI Coach | ✅ Consent screen, replies with lesson links, Free quota 2→1→0, then the locked state. ✅ Premium has no limit. | 39–44, 54 |
| Free vs Premium | ✅ A Free account sees the gates and the paywall. Premium was set with a membership row on a throwaway account and unlocked the PDF, long ranges and coach. Test activation is hidden and returns 404. | 31, 47, 48 |
| Sign out | ✅ Sign-out now returns to the sign-in screen (it was a bug, now fixed). | 55 |

**Not tested:**
- Barcode scanning, photo logging and speech input. They need a camera and microphone on a device.
- Real store purchases (RevenueCat) and ads.
- iOS.
- The APK on a physical phone.

## 4. UX findings and fixes implemented

These were tested as a 55-year-old beginner. They are fixes only; no features were added.

| # | Problem | Fix | Before → after |
|---|---|---|---|
| U1 | Onboarding: allergy and preference labels were cut off, and the hint showed a raw value (`lactose_free`). | Added a plain helper text, "Separate with commas, for example: peanuts, gluten" (EN and PT). The labels are shortened to "Allergies" and "Other preferences", because the step header already says everything on it is optional. | 05/06 → 56* |
| U2 | Goal and reference weight labels didn't say the unit or that they were optional. | "Goal weight in kg (optional)" and "Reference weight in kg (optional)". The reference weight help now starts "Used only to work out protein." | 06 |
| U3 | **Bug:** "Your plan" opened scrolled to the bottom, keeping step 5's scroll position. | The plan page has its own key, so it opens at the top. | 08 → 57 |
| U4 | Home showed "not recorded" in large bold type as the latest weight. | Shows "–". Screen readers still say "not recorded". | 12 |
| U5 | **Bug:** on the 90-day chart, one weigh-in and its weekly average were drawn at opposite edges. | The chart now uses the period's real start and end (`from`/`to` from the API) for its time axis. | 23 → 50 |
| U6 | Habits dialog: the water helper text and sleep labels were cut off. | The helper text now wraps. Sleep fields show "h" and "min" inside the boxes. | 26 → 51 |
| U7 | Weekly report said "0 min on 0 days" and "on 1 days". | Shows "not recorded" and "on 1 day". | 53 |
| U8 | Quiz radio buttons were too pale to see (low contrast). | Unselected radios use the outline colour. | 34 → 52 |
| U9 | Coach replies showed raw Markdown (`**`, `-`, `#`, `*italic*`). | Replies are rendered as bold, bullets and headings, and the symbols are removed. Plain text and a lone `*` (as in 3 * 4) stay as written. Unit-tested. | 41 → 54 |
| U10 | When the coach limit was reached, the only sign was a grey Send button. | A "Coach is a Premium feature" link under the input opens the paywall. | 43 |
| U11 | **Bug:** signing out from Settings left Settings on screen over the sign-in state. | Pushed screens are closed whenever the session state changes. | 55 |

\*Screenshot 56 was taken just before U1's labels were shortened. The change is covered by the widget tests.

## 5. Performance and APK size

`luma-tester.apk` is **141.4 MB**: a profile build containing all 3 ABIs.

| Part | Size in APK |
|---|---|
| Native libs, arm64-v8a | 31.0 MB |
| Native libs, armeabi-v7a | 27.1 MB |
| Native libs, x86_64 | 33.5 MB |
| Dex (unminified in profile, many `classesN.dex`) | 15.1 MB compressed (39.1 MB raw) |
| Assets (ML Kit barcode models ~0.9 MB, NOTICES) | 1.0 MB |
| Resources | 0.2 MB |

The native libraries are stored uncompressed and page-aligned, which Android needs in order to load them in place.

Findings:
- **No image assets ship in the app,** so there are no duplicate or oversized images.
- **Per ABI:** `libflutter` is about 12.6 MB and `libapp` (profile AOT) about 11.7 MB. `libbarhopper_v3` (ML Kit barcode, used by `mobile_scanner`) is 3.2–5.9 MB, and `libvmservice_snapshot` about 1.7 MB (profile builds only).
- **The large dex** comes mainly from `google_mobile_ads` (play-services-ads) and from the profile build skipping R8.
- **The 3 ABIs are about 75% of the file.** Each phone uses only one of them.

Measured: `flutter build apk --profile --split-per-abi --target-platform android-arm64` produced a **48.0 MB** APK, with the same features. I deleted it afterwards.

Expected, but not measured because there is no signing key: a release AAB from `tool/build_release.sh` should be smaller still. Play serves one ABI per device, R8 shrinks the dex, the VM service is dropped, and release AOT code is smaller than profile.

Recommendations (no functionality removed):
1. **Send testers per-ABI APKs** (`--split-per-abi`, arm64 for almost all current phones), or better, **an AAB through Play internal testing**. This alone takes the download from 141 MB to under 50 MB.
2. **Create the upload key** and run `tool/build_release.sh` so the beta matches what the store will ship (R8, no VM service, no cleartext).
3. **Consider ML Kit's unbundled barcode model** (it downloads through Play services). This saves about 3–6 MB per ABI.
4. **Reconsider ads in the beta.** `play-services-ads` is the largest Java dependency, and ads in a health app also raise the open EEA consent issue (H5).
5. **Food detail takes about 3 s to open with no loading indicator.** Check the API query time for food detail.

## 6. Remaining bugs and incomplete features (not fixed)

| # | Severity | Issue | Where |
|---|---|---|---|
| R1 | **High** | **Food search ranking ignores language and plainness.** Searching "banana" returns banana nectar first and Portuguese TACO names, and raw banana is 12th (14). | `FoodService.SearchFoodsAsync`: after the match score, the tie-breaks are only "verified source" and name length. Needs server work and an API restart. |
| R2 | Medium | Start weight changes from the onboarding weight (84) to the first weigh-in (83.4) (18). This is by design in `DashboardService` but confusing. | Product decision |
| R3 | Medium | The monthly report counts days before sign-up ("1 of 17 days"). | Report service |
| R4 | Medium | Banana "unit ≈ 65 g / 57 kcal" in the food data versus "about 100 kcal" from the coach. The word "unit" is vague. | Needs nutrition review |
| R5 | Medium | The paywall lists "Custom macro distribution (coming soon)", but Settings › Membership says it is "Included in your plan". | Paywall and settings copy |
| R6 | Low | Server text uses "(s)" plurals: "lesson(s)", "day(s)", "week(s)". | `Explanations.cs`, `ReportPdf.cs` |
| R7 | Low | The AI Coach is reachable only from the Add sheet. | Navigation |
| R8 | Low | The habit chips on Home look tappable but aren't. | Home |
| R9 | Low | Home shows the calorie number three times. | Home |
| R10 | Low | The "Aa" text-size label sits apart from its chips on the sign-in screen (55). | Sign-in |
| R11 | Low | The "Describe" tab and the "Goal weight in kg (optional)" label are cut off at very narrow widths (about 290 px; probably fine at 360 px or more). | Add food, onboarding |
| R12 | Low | The coach has no example prompts. | Coach |
| R13 | Low | The profile's `currentWeightKg` isn't updated by weigh-ins. | Profile |
| R14 | Low | The weekly day-bars chart has no target line or scale. | Weekly report |
| R15 | Low | A divider glitch appears in the Portion Guide ExpansionTile. | Portion Guide |
| R16 | Low | In the weekly report, the "needs two weigh-ins" value is aligned differently from the other values. | Weekly report |
| — | — | The clinical rule set and the Academy lessons have not been reviewed by a dietitian. The app says so on the lesson pages. | Content |

## Addendum (20 Nov): connection checks for an Android 13 tester

A tester on Android 13 saw "Não foi possível conectar à Luma". None of her requests reached ngrok, so the problem is somewhere between her phone and the tunnel (DNS, a filter, the phone's clock), not in the API.

**Certificates:** for ECDSA clients, including the app, ngrok serves a Let's Encrypt chain that ends in ISRG Root X2. A Dart client that trusted only ISRG Root X1 still connected, and X1 ships with Android 7.1.1 and later. So the certificate is not the cause on Android 13.

**Fix for Android 7.0:** the app now adds the public ISRG Root X1 and X2 certificates to Android's trust list at start-up (`lib/net/`). This is needed only on Android 7.0, the app's minimum version, which lacks X1. It only adds roots and bypasses nothing. Tested in `test/trusted_roots_test.dart`.

**New tester builds** (per-ABI profile builds, same API URL):
- `luma-tester-arm64.apk`, 48.0 MB
- `luma-tester-armv7.apk`, 44.2 MB

## 7. Tests

| Suite | Result |
|---|---|
| Backend unit (`Luma.Nutrition.Tests`) | **1091 / 1091 passed** |
| Backend integration (`Luma.Api.IntegrationTests`) | **247 / 247 passed**: 245 existing + 2 new authorisation tests |
| App (`flutter test`) | **346 / 346 passed**: 337 existing + 9 new (app config, sign-out, charts, coach formatting, trusted roots) |
| `flutter analyze` | No issues |

The backend tests were built into a separate artifacts folder (`dotnet test --artifacts-path …`, then deleted), so the running API's DLLs were not overwritten.

## Files changed (uncommitted)

**App code** (`mobile/lib/`):
- `config/app_config.dart`
- `main.dart`
- `l10n/strings.dart`
- `api/reports.dart`
- `ui/charts.dart`
- `screens/onboarding.dart`
- `screens/home_dashboard.dart`
- `screens/progress.dart`
- `screens/report_screens.dart`
- `screens/learn.dart`
- `screens/tabs.dart`

**Build script:**
- `mobile/tool/build_release.sh`

**App tests** (`mobile/test/`):
- `app_config_test.dart`
- `home_test.dart`
- `onboarding_test.dart`
- `sign_out_test.dart` (new)
- `charts_test.dart` (new)
- `coach_format_test.dart` (new)

**Backend tests:**
- `backend/tests/Luma.Api.IntegrationTests/AuthorizationCoverageTests.cs` (new)

**Docs:**
- this report
- the screenshots in `docs/pre-beta-audit/`

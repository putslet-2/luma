# AI Usage Limits & Premium Entitlements — audit of the existing code

Written **before** any implementation. Baseline: commit `33afbe4` (calculation 1.1.0, balanced macro engine).

Goal: list what already exists for membership and AI metering, what is reused, what must change and what is
missing, so the new lifetime-quota system extends `MembershipService` instead of growing a parallel one.

## 1. What exists

| Component | Where | What it does today |
|---|---|---|
| `MembershipPlan` (`Free`, `Premium`) | `Luma.Nutrition/Membership/Membership.cs` | Plan enum. |
| `MeteredFeature` (`PhotoAnalysis`, `CoachMessage`) | same | Only two metered features. Text meal parsing is **explicitly free and unlimited** ("Meal description by text is free and unlimited"). |
| `MembershipRules` | same, bound to `MembershipRules` config | `FreePhotoAnalysesPerWeek = 3`, `FreeCoachMessagesPerWeek = 5`. |
| `UsageWeek` / `Allowances` / `FeatureAllowance` | same | Pure weekly allowance maths, ISO week starting Monday 00:00 UTC; Premium = unlimited (`Limit = null`). |
| `AdPolicy` | same | No ads for Premium or for `ReferralRecommended` targets. Unrelated to AI; keep. |
| `MembershipService.PlanAsync` | `Luma.Api/Application/MembershipService.cs` | Premium ⇔ a `Membership` row with `ExpiresAt > now`. Server-side only. |
| `MembershipService.EnsureAllowedAsync` | same | Reads the week's counter and throws `ApiException(402, "premium_required")` when spent. **Check-then-act**: it reads, the AI call runs, then `RecordUseAsync` increments. Two parallel requests with one use left both pass the check → over-allowance. |
| `MembershipService.RecordUseAsync` | same | Atomic `INSERT … ON CONFLICT DO UPDATE SET Count = Count + 1` on `account.ai_usage`. Atomic increment, but no reservation, no request id, no idempotency: a client retry of a successful request is counted again. |
| `MembershipService.OverviewAsync` / `GET /api/membership` | same + `Controllers.cs` | Plan, expiry, store, source, weekly `allowances[]`, `showAds`. |
| `TestActivateAsync` / `POST /api/membership/test-activate` | same | Dev-only (`Membership:AllowTestActivation`, true only in `appsettings.Development.json` and tests). Returns 404 otherwise. |
| RevenueCat webhook | `HandleRevenueCatAsync`, `POST /api/webhooks/revenuecat` | Shared-secret header (constant-time compare); idempotent by event id (`membership_events`); out-of-order events ignored (`LastEventAt`); sandbox ignored unless allowed; cancellation keeps `ExpiresAt`; `EXPIRATION` sets `ExpiresAt = now`; `TRANSFER` moves Premium. **Fully reusable** — the spec's subscription rules are already met. |
| `AiUsage` entity, `account.ai_usage` table | `Luma.Infrastructure/Data/Entities.cs`, `LumaDbContext` | Composite key `(UserId, Feature, WeekStart)` + `Count`. An aggregate counter, **not a ledger**: no interaction id, request id, status or timestamps, so nothing is auditable and nothing can be reserved or refunded. Exported in `/api/me/export` (`aiUsage`). Cascades on account deletion. |

### AI entry points

| Endpoint | Service | Calls AI? | Metered today | Notes |
|---|---|---|---|---|
| `POST /api/coach/messages` | `CoachService.ReplyAsync` | Yes, `ICoachModelClient` (Anthropic) | Yes, `CoachMessage`, 5/week | Requires `AiCoach` consent. Records use **only when the outcome is `Answered`**; `Declined`/`Unavailable` are free. Client errors from the model are mapped to `Unavailable` by the client, never thrown. |
| `POST /api/meals/parse-text` | `MealLoggingService.ParseTextAsync` | Yes, `IMealUnderstandingService.ParseTextAsync` | **No** — free and unlimited | Must become metered (spec: text meal parsing is an AI interaction). |
| `POST /api/meals/analyze-photo` | `MealLoggingService.AnalyzePhotoAsync` | Yes, `IMealUnderstandingService.AnalyzePhotoAsync` | Yes, `PhotoAnalysis`, 3/week | Checks the allowance **before** validating the file; records use after `Unwrap` succeeds but **before** the draft is built, so a later failure still charges. The photo is stored before the AI call. |
| `GET /api/meals/suggestions`, `POST /api/meals/suggestions/{id}/log` | `MealSuggestionService` | **No** — deterministic TACO meals ("no AI") | No | Stays free. Not an AI feature. |
| Quick logging, favourites (`QuickLoggingService`) | — | No | No | The task brief named `QuickLoggingService` for parse-text/analyze-photo; those live in `MealLoggingService`. Quick logging is deterministic and stays free. |
| Weekly review / weekly progress | `WeeklyReviewService`, `WeeklyProgressReviewService` | No — deterministic engine + code-based explanation texts | No | Stays free (basic progress). |
| Dashboard, targets, food search, weight, fasting | various | No | No | Stay free. |

So there are exactly **three real AI calls** today. "AI meal suggestions", "AI weekly explanations" and "AI meal
planning" from the spec **do not exist yet**; the existing suggestions/explanations are deterministic and must
not be metered.

AI clients: `AnthropicCoachModelClient` (`Luma.Infrastructure/Coach`) and `AnthropicMealUnderstandingService`
(`Luma.Infrastructure/Ai`). Both return an outcome instead of throwing (`Answered/Declined/Unavailable`,
`Ok/Declined/Invalid/Unavailable`), with no API key configured they return `Unavailable`. `MealLoggingService.Unwrap`
maps `Declined → 422 ai_declined`, `Invalid → 502 ai_invalid_response`, `Unavailable → 503 ai_unavailable`.
Cancellation (`OperationCanceledException`) propagates.

### Premium-only features named by the spec

- **Custom macro distribution** — does not exist. `MacroPreference` (Balanced / HigherProtein / LowerCarbohydrate /
  HigherCarbohydrate) is a set of validated presets used by the balanced macro engine (commit `33afbe4`, which must
  not change). Presets stay free.
- **Advanced reports** — do not exist (only the free weekly progress review).

### Rate limits and idempotency

- `Program.cs` rate limiter: `auth` (per IP, 10/min), `ai` (per user `sub`, `RateLimits:AiPerMinute`, default 10/min)
  on parse-text and analyze-photo, `coach` (per user, 10/min) on the coach controller. Fixed windows, 429.
- Idempotency already exists for **meal saves**: `CreateMealRequest.IdempotencyKey` (8–64 chars) → `meal_submissions`
  `(UserId, IdempotencyKey)` unique, response JSON replayed; a concurrent duplicate loses the unique-index race and
  replays. Same for repeat / favourite / suggestion logging. No idempotency for AI calls.
- Every AI endpoint requires authentication (`[Authorize]` with the health-data consent policy) and identifies the
  user from the JWT `sub` (`User.UserId()`); the token validator rejects deleted accounts and tokens issued before a
  password reset. Clients never send a user id.
- `ApiException(status, code)` → ProblemDetails with `extensions.code`. There is no way to add other fields
  (needed for `freeLimit`, `usedInteractions`, …).

### Flutter app

- `Session.membership` holds `GET /api/membership`; `isPremium`, `showAds`, `remaining(feature)` read
  `allowances[]`.
- `allowanceText` ("2 of 3 free photo analyses left this week") and `handleLimit` (dialog with the weekly reset
  date and a Premium button) in `screens/log_meal.dart`; used by the photo panel and the coach tab
  (`screens/tabs.dart`). Both catch `ApiException.code == 'premium_required'`. **The text panel has no limit
  handling** (parse-text was free).
- `PaywallScreen` (`screens/paywall.dart`) lists benefits (unlimited photos, unlimited coach, no ads), real store
  prices, restore, and waits for the server to confirm Premium after a purchase. Dev "test Premium" button.
- `Api._handle` parses only `code` from errors; extra problem fields are dropped.
- Tests: `test/membership_test.dart`, `test/accessibility_test.dart` use the `allowances` shape.

## 2. Gaps against the spec

| Spec requirement | Today | Gap |
|---|---|---|
| 2 **lifetime** interactions, shared across all AI features | 3 photos + 5 coach **per week**, separate; text free | Replace the weekly per-feature allowance with one lifetime pool. |
| Text parsing is AI | Unmetered | Meter it. |
| Ledger with UserId, InteractionId, FeatureType, RequestId, Status, CreatedAt, CompletedAt | Aggregate counter | New table. |
| Reserve before the AI call, commit on success, release on failure | Check, call, increment | Reservation inside a transaction holding a row lock on the account. |
| Idempotency keys for AI requests | None | `Idempotency-Key` header, unique `(UserId, RequestId)`, replay of the completed result. |
| Structured `AI_QUOTA_EXCEEDED` error | 402 `premium_required` with only `code` | Extra fields on `ApiException`; keep HTTP 402. |
| Premium fair use | Unlimited | Configurable daily cap. |
| Premium expiry keeps free-use history | Weekly counters reset anyway | Ledger rows remember which plan paid for them; only Free-plan rows consume the free pool. |
| Concurrent requests can't exceed the allowance | Can (check-then-act) | Row lock + count of reserved-or-completed rows. |
| Abuse protection | Per-user rate limits | Add a per-user in-flight cap and a per-network cap on free interactions across accounts. |
| Premium-only custom macros / advanced reports | Features don't exist | Expose entitlement flags; show locked states in the app. Do not lock the existing macro presets. |
| App: remaining free interactions, upgrade prompts, locked states | Weekly per-feature text | Rework to the shared pool; handle the text panel too. |

## 3. Decisions

1. **Extend, don't duplicate.** `MembershipService` keeps plan resolution, overview and webhooks. A new
   `AiUsageService` (in the same folder) owns the ledger and is the *only* way to meter AI; it uses
   `MembershipService.PlanAsync`. `EnsureAllowedAsync` / `RecordUseAsync` are removed so no code path can meter the
   old way.
2. **`MeteredFeature` is replaced by `AiFeature`** (`CoachMessage`, `MealTextParsing`, `MealPhotoRecognition`,
   `MealSuggestion`, `WeeklyExplanation`, `MealPlanning`). The last three are reserved for future AI endpoints; the
   current deterministic suggestions and reviews stay unmetered.
3. **`MembershipRules` becomes the AI usage policy** (`FreeLifetimeInteractions = 2`, Premium fair use, reservation
   timeout, replay window, in-flight and per-network caps), still bound from configuration; the weekly settings go.
4. **Ledger table `account.ai_interactions`** replaces `account.ai_usage`. The migration converts every existing
   weekly counter into that many `Completed` legacy rows (charged to Free), so past usage is kept and audited, then
   drops `ai_usage`. Existing free users who already used 2+ AI features are therefore locked — that is what a
   lifetime limit means.
5. **What counts:** a request counts once the AI returned a valid, usable result and Luma built the response
   (`Completed`). Model unavailable / invalid output / timeouts / server errors → `Failed`, not counted. A coach
   `Declined` or a meal `ai_declined` is recorded as `Declined`, not counted (as today for the coach). Input
   validation (empty file, wrong type, missing consent) happens before any reservation.
6. **Idempotency:** `Idempotency-Key` header (8–64 chars, `[A-Za-z0-9_-]`); the server generates one when absent
   (so each distinct request counts). Same key + same payload: completed → the stored result is replayed without a
   charge or AI call; in progress → 409 `AI_REQUEST_IN_PROGRESS`; failed/declined → retried as the same
   interaction. Same key + different payload or feature → 409 `IDEMPOTENCY_KEY_REUSED`. Replayed results are stored
   encrypted (same Data Protection converter as other health data) and purged after the replay window by the
   existing retention worker.
7. **Enforcement errors:** free quota spent → **HTTP 402**, `code: AI_QUOTA_EXCEEDED`, `freeLimit`, `usedInteractions`,
   `remainingInteractions`, `upgradeAvailable: true` (402 keeps the app's existing paywall routing). Premium fair use
   spent → 429 `AI_FAIR_USE_EXCEEDED` with `resetsAt`.
8. **Webhook / plan logic is reused unchanged.** Expiry returns the user to Free; the free pool is computed from
   Free-plan rows only, so unused free interactions come back and spent ones stay spent.
9. **Abuse protection** without new personal data in clear: rate limits (existing, both AI endpoints and coach),
   at most N in-flight reservations per user, and a cap on Free-plan interactions per network per day across
   accounts, using a keyed hash of the client IP (never the raw IP), deleted with the account. A user who deletes
   their account and registers again gets a new free pool; keeping a marker after erasure would conflict with the
   right to erasure, so it is a documented limitation mitigated by the per-network cap and the auth rate limit.
10. **Premium-only features** are exposed as entitlement flags (`customMacroDistribution`, `advancedReports`) in
    `GET /api/membership`; the app shows them locked for Free. The macro presets stay free (commit `33afbe4`).

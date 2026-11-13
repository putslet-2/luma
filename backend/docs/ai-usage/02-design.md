# AI Usage Limits & Premium Entitlements — design

See `01-audit.md` for what existed and why each decision was made.

## Plans

| | Free | Premium |
|---|---|---|
| AI (coach, meal text parsing, meal photo recognition, and future AI meal suggestions, weekly explanations, meal planning) | **2 interactions per account, lifetime, shared across all AI features** | Included, fair use: `PremiumInteractionsPerDay` (default 100) per UTC day |
| Custom macro distribution, advanced reports | Locked | Entitled (features not built yet; flags are returned) |
| Deterministic calculations, food search and manual logging, barcode, quick add, TACO meal suggestions, weight tracking, weekly progress, dashboard, fasting, data export/deletion | ✓ | ✓ |
| Ads | Non-personalised banner | None |

Premium is decided only on the server (`MembershipService.PlanAsync`: a membership whose `ExpiresAt` is in the future),
set by RevenueCat webhooks. Cancellation keeps `ExpiresAt`, so access lasts until the paid period ends; `EXPIRATION`
ends it; `TRANSFER` moves it.

## Components

| Piece | Where |
|---|---|
| Policy (pure): `AiFeature`, `AiInteractionStatus`, `MembershipRules`, `AiUsagePolicy.Check/Quota`, `AiQuota` | `Luma.Nutrition/Membership/Membership.cs` |
| Ledger entity `AiInteraction` → `account.ai_interactions` | `Luma.Infrastructure/Data/Entities.cs`, migration `AiUsageLedger` |
| `AiUsageService` — the only metering path | `Luma.Api/Application/AiUsageService.cs` |
| Plan, overview, webhooks (unchanged logic) | `Luma.Api/Application/MembershipService.cs` |
| Entry points using it | `CoachService.ReplyAsync`, `MealLoggingService.ParseTextAsync`, `MealLoggingService.AnalyzePhotoAsync` |

A new AI feature must call `AiUsageService.RunAsync(userId, AiFeature.X, payload, run, ct)` around its AI call.
There is no other way to call the AI clients with metering, and no endpoint writes usage.

## Ledger

`account.ai_interactions`, one row per distinct AI request:

| Column | Meaning |
|---|---|
| `Id` | InteractionId (UUID v7) |
| `UserId` | From the JWT `sub`; never from the request |
| `Feature` | `AiFeature` |
| `RequestId` | Idempotency key (`Idempotency-Key` header, or server-generated). Unique per `(UserId, RequestId)` |
| `Fingerprint` | SHA-256 of feature + payload (text and language, image hash, coach conversation) |
| `Status` | `Reserved` → `Completed` / `Failed` / `Declined` |
| `Plan` | Plan charged: only `Free` rows draw on the free pool |
| `NetworkHash` | HMAC-SHA256 of the client IP (IPv6: /64), keyed from the server signing key. The raw IP is never stored |
| `FailureCode` | e.g. `ai_unavailable`, `ai_invalid_response`, `ai_declined`, `cancelled`, `server_error` |
| `Attempts` | Retries of a failed attempt with the same key reuse the row |
| `ResponseJson` | The returned result, encrypted at rest (Data Protection), kept `ReplayWindowHours` (24 h) for replays, then cleared by the retention worker |
| `CreatedAt`, `ReservedAt`, `CompletedAt` | Timestamps |

Rows are kept for the life of the account (audit, and so expiring Premium can't reset free usage), are included in
`GET /api/me/export` (`aiInteractions`, without stored results or network hash) and are deleted with the account.

The migration converts the old weekly counters (`account.ai_usage`) into completed legacy rows (`RequestId`
`legacy-…`): charged to Free for accounts that never had a membership, to Premium otherwise (the old counters don't say
which plan each use was on). Text parsing was not metered before, so it has no legacy rows.

## Request flow

```
validate input & consent ─▶ RESERVE (tx + SELECT … FROM account.accounts FOR UPDATE)
                               ├─ same key, completed ─▶ replay stored result (no AI call, no charge)
                               ├─ same key, in progress ─▶ 409 AI_REQUEST_IN_PROGRESS
                               ├─ same key, other payload ─▶ 409 IDEMPOTENCY_KEY_REUSED
                               ├─ quota check (completed + live reservations) ─▶ 402 / 429
                               └─ insert/refresh Reserved row, commit
                           ─▶ call the AI (outside the transaction)
                           ─▶ valid result & response built ─▶ Completed (consumes 1)
                              AI unavailable / invalid / exception / cancelled ─▶ Failed (consumes 0)
                              AI declined ─▶ Declined (consumes 0)
```

- **Concurrency.** The account row lock serialises reservations per account, and live reservations count as used,
  so N parallel requests with one interaction left yield exactly one success. Reservations older than
  `ReservationTimeoutMinutes` (5) stop counting, so a crash mid-call can't lock an account forever.
- **What consumes.** Only a request whose AI result was valid *and* whose response Luma built. The coach counts only
  `Answered`. Upload/validation errors (empty, too large, not an image), missing consent and bad keys are rejected
  before reserving.
- **Idempotency.** Key format `[A-Za-z0-9_-]{8,64}`; a malformed key is 400 `invalid_idempotency_key`. Without a key
  each request is distinct. Keys are per account. After the replay window a retry of a completed key gets
  409 `AI_REQUEST_ALREADY_COMPLETED` and is still never re-run or re-charged.
- **Abuse protection.** Per-user rate limits (`RateLimits:AiPerMinute`, `RateLimits:CoachPerMinute`), at most
  `MaxInFlightPerUser` (2) running AI requests per account, and at most `FreeInteractionsPerNetworkPerDay` (20) Free
  interactions per network in 24 h across accounts (limits farming with new accounts). Registration is rate limited per
  IP. Known limitation: deleting an account and registering again gives a new free pool; keeping a marker after
  erasure would conflict with the right to erasure.

## Error contract

All errors are RFC 7807 problem responses with `code`.

| Status | `code` | Extra fields | When |
|---|---|---|---|
| 402 | `AI_QUOTA_EXCEEDED` | `freeLimit` (2), `usedInteractions`, `remainingInteractions` (0), `upgradeAvailable` (true) | Free pool used |
| 429 | `AI_FAIR_USE_EXCEEDED` | `fairUseLimit`, `resetsAt` | Premium daily cap |
| 429 | `AI_TOO_MANY_IN_FLIGHT` | | Too many parallel AI requests |
| 429 | `AI_NETWORK_LIMIT` | | Per-network free cap |
| 429 | (rate limiter, empty body) | | Per-minute rate limit |
| 409 | `AI_REQUEST_IN_PROGRESS`, `IDEMPOTENCY_KEY_REUSED`, `AI_REQUEST_ALREADY_COMPLETED` | | Idempotency |
| 400 | `invalid_idempotency_key` | | |
| 401 | `unauthorized` | | No/invalid token |

Example:

```json
HTTP/1.1 402 Payment Required
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.3",
  "title": "AI_QUOTA_EXCEEDED",
  "status": 402,
  "detail": "You have used your free AI interactions.",
  "code": "AI_QUOTA_EXCEEDED",
  "freeLimit": 2,
  "usedInteractions": 2,
  "remainingInteractions": 0,
  "upgradeAvailable": true
}
```

## API

`GET /api/membership`

```json
{
  "plan": "Free",
  "expiresAt": null,
  "store": null,
  "source": null,
  "aiUsage": {
    "plan": "Free", "freeLimit": 2, "usedInteractions": 1, "remainingInteractions": 1,
    "aiAvailable": true, "upgradeAvailable": true,
    "fairUseLimit": 100, "fairUseUsed": null, "fairUseResetsAt": null
  },
  "entitlements": { "ai": true, "customMacroDistribution": false, "advancedReports": false },
  "showAds": true
}
```

For Premium, `fairUseUsed`/`fairUseResetsAt` are set and `remainingInteractions` still shows the unused free pool,
which is what the account returns to if Premium ends.

`GET /api/membership/ai-usage/history?limit=50` — the account's ledger, newest first:
`[{ "interactionId", "feature", "status", "plan", "createdAt", "completedAt" }]`.

AI endpoints accept `Idempotency-Key`: `POST /api/meals/parse-text`, `POST /api/meals/analyze-photo`,
`POST /api/coach/messages`.

## Configuration (`MembershipRules`)

| Key | Default |
|---|---|
| `FreeLifetimeInteractions` | 2 |
| `PremiumInteractionsPerDay` | 100 |
| `MaxInFlightPerUser` | 2 |
| `FreeInteractionsPerNetworkPerDay` | 20 |
| `ReservationTimeoutMinutes` | 5 |
| `ReplayWindowHours` | 24 |

## App

- `Session.aiUsage`, `aiAvailable`, `entitled(feature)`; `Api` sends a new `Idempotency-Key` per user action (the
  describe panel reuses it when the same text is retried after an error) and keeps the problem fields on
  `ApiException.details`.
- `screens/ai_usage.dart`: `AiUsageIndicator` (meter: "1 of 2 free AI interactions left"), `AiLockedCard` (shown in
  place of describe/photo once the pool is spent, with the manual alternative), `handleAiLimit` (upgrade dialog on
  `AI_QUOTA_EXCEEDED`), `PremiumFeatureTile` (locked custom macros / advanced reports).
- The server enforces everything; the app's state is only display.

## Tests

- Unit (`MembershipTests.cs`): free quota maths, first/second allowed and third blocked, reservations count, Premium
  ignores the free pool, fair use, in-flight and network caps, UTC day.
- Integration (`AiUsageApiTests.cs`): first and second free interaction, third blocked before the AI is called with the
  structured error; quota shared across text, photo and coach; deterministic features still work; technical failures
  and declines consume nothing (text, photo, coach); invalid input reserves nothing; duplicate requests replayed
  without a charge or AI call; reused key rejected; retry after failure charged once; keys per account; replay window
  purge; 8 concurrent requests → exactly 2 succeed; concurrent duplicates charged once; Premium on every feature
  without touching the free pool; fair-use cap; expiry restores unused free interactions; expiry with both spent stays
  locked; cancellation keeps Premium until the period ends; unauthenticated and forged-token requests rejected and not
  metered; no endpoint writes counters; per-network cap; history and export.

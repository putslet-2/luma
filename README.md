# Luma — personalized nutrition & adaptive goals

| Folder | What |
|---|---|
| `backend/` | ASP.NET Core 10 API, PostgreSQL (EF Core), xUnit tests |
| `backend/src/Luma.Nutrition` | Pure calculation engine: `INutritionCalculationService`, `IWeeklyProgressReviewService`, units, rules, EN/PT explanations |
| `backend/src/Luma.Infrastructure` | Entities, `LumaDbContext` (schemas `account` / `health` / `nutrition`, encrypted columns), USDA client, Claude coach client |
| `backend/src/Luma.Api` | Controllers (thin), application services, JWT auth, consent policy, rate limits, GDPR export/delete |
| `backend/docs/nutrition-calculation-assumptions.md` | Every formula, threshold and assumption |
| `mobile/` | Expo (React Native) app for iOS, Android and web, English + Português |

> The nutrition rule set is **not clinically reviewed**. See the assumptions doc before any real-user launch.

## Local setup (this machine)

Installed per-user: Node 26 (`~/.local/node-v26.13.0-darwin-arm64`), .NET 10 SDK (`~/.dotnet`),
PostgreSQL 18 (`~/.local/pgsql-18`, data in `~/.local/share/luma-pgdata`, dev-only `trust` auth on localhost).
None of these were added to your shell `PATH`; add them to `~/.zprofile` if you want them in your own terminal:

```bash
export PATH="$HOME/.dotnet:$HOME/.local/node-v26.13.0-darwin-arm64/bin:$HOME/.local/pgsql-18/bin:$PATH"
```

Start PostgreSQL (after a reboot):

```bash
pg_ctl -D ~/.local/share/luma-pgdata -o "-c listen_addresses=localhost -p 5432" -l ~/.local/share/luma-pg.log start
```

### Secrets (never in source; stored with `dotnet user-secrets`)

Already set for development: `Auth:SigningKey` (random) and `Usda:ApiKey` = `DEMO_KEY` (low rate limit).

```bash
cd backend/src/Luma.Api
dotnet user-secrets set "Usda:ApiKey" "<your free key from fdc.nal.usda.gov/api-key-signup>"
dotnet user-secrets set "Anthropic:ApiKey" "<your Anthropic API key>"   # enables the AI Coach
```

### Run

```bash
cd backend && dotnet run --project src/Luma.Api --launch-profile http      # http://localhost:5299
```

```bash
cd mobile && npx expo start          # press i (iOS simulator), a (Android), w (web); scan QR with Expo Go
```

On a physical phone set `EXPO_PUBLIC_API_URL=http://<your-mac-ip>:5299` before `npx expo start`.

### Test

```bash
cd backend && dotnet test            # 211 unit tests + 23 integration tests (uses database luma_test)
```

```bash
cd mobile && npx tsc --noEmit && npx expo lint
```

## API

`POST /api/auth/register|login` · `GET/POST /api/consents` · `GET/PUT /api/profile` ·
`GET /api/nutrition/targets/current` · `POST /api/nutrition/calculate` · `GET /api/nutrition/history` ·
`GET /api/nutrition/weekly-review` · `POST /api/nutrition/weekly-review/{id}/accept|reject` ·
`GET /api/foods/search?q=` · `POST /api/foods` · `POST /api/meals` · `GET /api/meals/daily` · `GET /api/meals/history` ·
`PATCH|DELETE /api/meals/items/{id}` · `PUT /api/meals/days/{date}/complete` ·
`POST|GET /api/weight-entries` · `POST /api/activity-entries` · `POST /api/wellbeing-entries` ·
`GET /api/progress/weekly` · `GET /api/dashboard` · `POST /api/coach/messages` · `GET /api/me/export` · `DELETE /api/me`

Send `Accept-Language: pt-BR` for Portuguese explanations.

## Not done yet / before production

- Clinical review of `NutritionRules` and `WeeklyReviewRules`.
- Production key management (Data Protection keys and JWT key in a vault), refresh tokens, email verification, password reset.
- Privacy policy text, DPA with the AI provider, data-retention schedule, and a DPIA (GDPR Art. 35 — health data).
- Push reminders, offline support, app icons/branding, store builds (EAS).

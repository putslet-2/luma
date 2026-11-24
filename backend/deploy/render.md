# Hosting on Render + Neon (free)

- **API**: Render free web service, built from `backend/Dockerfile` via the `render.yaml` Blueprint at the repo root.
  Free services sleep after 15 minutes without traffic; an UptimeRobot check on `/health` every 5 minutes keeps it
  awake (one service fits in Render's 750 free hours a month).
- **Database**: Neon free Postgres (0.5 GB). Migrations run on startup (`Database__MigrateOnStartup=true`).
- **Encryption keys**: there is no permanent disk, so the data-protection key ring is stored in the database
  (`DataProtection__Store=Postgres`), each key encrypted with `DataProtection__MasterKey` from Render's settings.
  Losing the master key makes encrypted health data unreadable: keep a copy in a password manager.
- **Photos**: meal photos are stored on the service's temporary disk and are lost when it restarts. Acceptable for
  the beta; move to object storage before launch.
- Secrets (`ConnectionStrings__Luma`, `Anthropic__ApiKey`, `Usda__ApiKey`) are entered in Render by a person, never
  committed.

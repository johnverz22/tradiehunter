# TradieHunter — Azure Deployment Guide

Deploys the .NET 10 API, React admin web app, PostgreSQL+PostGIS and Redis on a single Azure VM using Docker Compose, with Caddy for automatic TLS and GoDaddy custom domains (`api.tradiehunter.com` + `admin.tradiehunter.com`).

> **Soft trial launch:** see §0 for the minimal service set. Goal is Azure free tier / pay-as-you-go with near-zero spend; **Google sign-in is out of scope** — leave `GOOGLE_CLIENT_ID` unset and `/api/auth/google` returns a clean 503 ("use email instead"). Everything below still applies; §0 lists the deltas.

> Written for **Azure for Students** ($100 credit / 12 months, no card). Estimated burn for a `Standard_B2s` VM is ~$30/month, so the credit covers ~3 months — well past a 30-day tester window. Verify current prices in the Azure pricing calculator before provisioning.

## 0. Soft trial launch — services needed (free tier / pay-as-you-go)

| Need | Where it runs | Cost at trial scale |
|---|---|---|
| API + SignalR + Hangfire | **Azure VM** (Ubuntu 24.04, Docker) — the only real compute cost | `Standard_B1s` ~$8/mo on PAYG, `Standard_B2s` ~$30/mo. No always-free VM on pay-as-you-go; **deallocate when idle** (portal → Deallocate) to stretch budget. B1s is the 12-month-free size only on new/free-tier subscriptions. |
| PostgreSQL + PostGIS | **container on the VM** (dev compose image `sogis/postgis:16-3.4`) | $0 — beats Azure Database for PostgreSQL Flexible Server (~$15+/mo; its free offer is for new subscriptions only) |
| Redis (SignalR backplane + Hangfire) | **container on the VM** | $0 — Azure Cache for Redis has no free tier (~$16/mo Basic) |
| Blob storage (photos, credentials, payments, disputes) | **Azure Storage account** (hot LRS) | Free amounts cover a trial easily: 5 GB storage + ops/egress free tier. Create account + the four `th-*` containers once; API creates them lazily but the account/key must be real. |
| React admin web | Same VM, nginx/Caddy serves `dist/` (§3) | $0 — or Azure Static Web Apps **free tier** if you'd rather split it off (managed TLS + custom domain, but adds its own config) |
| Email | **External SMTP relay** — no free Azure SMTP exists | Brevo (~300/day free), SendGrid (~100/day), or Amazon SES (~$0.10/1000). MailHog is dev-only; trial users need real delivery. For the trial set `EmailSender__OtpOnly=true` (`EMAIL_OTP_ONLY=true` in `.env`) so **only the sign-up/login OTP sends** — all other comms are in-app + push. |
| Push notifications (FCM) | **Firebase Spark plan** — free | $0, but **required**: `Program.cs` calls `FirebaseApp.Create` at startup and the API will not boot without `GOOGLE_APPLICATION_CREDENTIALS` + `Firebase:ProjectId`. Keep the service-account JSON secret. |
| Google sign-in | **Skip** | Leave `Authentication__Google__ClientId` unset; endpoint returns 503 by design. Mobile app must hide/disable the Google button for the trial build. |
| Address autocomplete | **LINZ API key** (data.linz.govt.nz) | Free |
| TLS + DNS | Caddy (Let's Encrypt) + existing GoDaddy `tradiehunter.com` | $0 |
| Secrets | `.env` on the VM: `JWT_SECRET`, `POSTGRES_PASSWORD`, `AZUREBLOB_*`, `SMTP_*`, `LINZ_API_KEY`, `FIREBASE_PROJECT_ID` + service-account file | $0 |

**Not needed for the trial:** Google OAuth client, Azurite, MailHog, Azure SQL, CDN, Azure Front Door, Container Apps/App Service, managed Postgres/Redis. Total steady-state burn on PAYG is essentially the VM: ~$8–30/mo depending on size, $0 on nights/weekends if deallocated. First 100 GB/mo egress is free, ample for a trial.

**Trial caveats:**
- Hangfire jobs (offer timeouts, reminders, payout batches) only run while the VM is on.
- Firebase Spark is free but still Google — acceptable since push isn't "Google sign-in". If even that must go, `FirebaseApp.Create` in `Program.cs` needs a config-gated skip first.
- `AdminSeed`/`DemoSeed` passwords in `appsettings.json` are dev defaults — override `AdminSeed__Password` in `.env` for the trial.
- Take a nightly `pg_dump` off-box (cron → Blob storage) before real users.

## Architecture

```
GoDaddy DNS
  api.tradiehunter.com ──► VM public IP :443 ──► Caddy ──► api:8080   (.NET API + SignalR + Hangfire)
  admin.tradiehunter.com ─► VM public IP :443 ──► Caddy ──► web:80    (React admin static build)
                                                  │
                                          docker compose
                                            ├── db      (PostGIS 16, volume)
                                            ├── redis   (SignalR backplane, Hangfire, presence)
                                            └── api/web (production images)
```

Mobile (Flutter) is **not** deployed — it runs on devices and points at `API_BASE_URL`.

## Prerequisites

- Azure for Students subscription active ($100 credit).
- GoDaddy access to `tradiehunter.com` DNS.
- Secrets ready: `JWT_SECRET` (generate new — never reuse dev values), Firebase service-account JSON, LINZ API key, SMTP credentials, **real Azure Blob Storage account + key** (Azurite is dev-only). Google OAuth web client ID is **optional** — omit it for the soft trial (§0).
- Git access to the repo from the VM (deploy key or `git clone` over HTTPS).

## Known repo constraints

- `backend/Dockerfile` is a **dev** image (`dotnet watch`, source mount). You must create a production Dockerfile first (§3).
- `web/Dockerfile` is a **dev** Vite server. The web app builds to static files (`dist/`) that Caddy/nginx serves (§3).
- The API does **not** run EF migrations on startup — apply them manually (§7).
- `docker-compose.yml` is dev-oriented (dev Dockerfiles, Azurite, MailHog, source bind mounts). Deploy with a **production override file**, not the dev compose (§4).

## 1. Provision the VM

Azure Portal → **Resource Group** (e.g. `tradiehunter-rg`) → **Virtual Machine**:

| Setting | Value |
|---|---|
| Image | Ubuntu 24.04 LTS |
| Size | `Standard_B2s` (2 vCPU / 4 GiB) — recommended; `Standard_B2ats_v2` (1 GiB) is cheaper but tight for .NET + Postgres + Redis |
| Auth | SSH public key |
| Inbound ports | 22 (restrict to your IP), **80, 443** |

After creation:

1. Note the **public IP** → change it to a **Static** IP (IP configuration → Associate → static) so DNS doesn't break on reboot.
2. Confirm NSG allows inbound TCP 80/443.

Install Docker on the VM:

```bash
ssh <vm-user>@<vm-ip>
sudo apt-get update && sudo apt-get install -y docker.io docker-compose-v2
sudo usermod -aG docker $USER   # log out/in afterwards
```

## 2. DNS (GoDaddy)

Both hostnames point at the same VM; Caddy routes by hostname.

GoDaddy → `tradiehunter.com` → **DNS** → **Add New Record**:

| Type | Name | Value |
|---|---|---|
| A | `api` | `<VM static public IP>` |
| A | `admin` | `<VM static public IP>` |

- TTL default (1 hour) is fine. Propagation is usually minutes.
- These are plain `A` records — no CNAME/ALIAS problem, unlike the apex.
- Don't touch existing MX/SPF/email records.

## 3. Production Dockerfiles (create before deploying)

The committed Dockerfiles are dev-only. Add these two files (they can live next to the dev ones):

**`backend/Dockerfile.prod`** — multi-stage publish:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY *.csproj ./
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "FixoApi.dll"]
```

**`web/Dockerfile.prod`** — build static assets, serve with nginx:

```dockerfile
FROM node:20-alpine AS build
WORKDIR /app
COPY package*.json ./
RUN npm ci
COPY . .
ARG VITE_API_URL
ENV VITE_API_URL=$VITE_API_URL
RUN npm run build

FROM nginx:alpine
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
```

(`VITE_API_URL` is baked in at build time — pass `https://api.tradiehunter.com/api` as a build arg.)

## 4. Production compose override

Create `docker-compose.prod.yml` at repo root. It reuses the dev compose's `db`/`redis` but replaces `api`/`web` and drops dev-only services:

```yaml
services:
  api:
    build:
      context: ./backend
      dockerfile: Dockerfile.prod
    restart: unless-stopped
    environment:
      ASPNETCORE_ENVIRONMENT: Production
      ASPNETCORE_URLS: "http://+:8080"
      ConnectionStrings__DefaultConnection: "Host=db;Port=5432;Database=${POSTGRES_DB:-fixo};Username=${POSTGRES_USER:-fixo};Password=${POSTGRES_PASSWORD:?set in .env}"
      ConnectionStrings__Redis: "redis:6379"
      Jwt__Secret: ${JWT_SECRET:?set in .env}
      Authentication__Google__ClientId: ${GOOGLE_CLIENT_ID:-}
      FIREBASE_PROJECT_ID: ${FIREBASE_PROJECT_ID}
      GOOGLE_APPLICATION_CREDENTIALS: /run/secrets/firebase-sa.json
      AddressResolution__Provider: Linz
      AddressResolution__Linz__ApiKey: ${LINZ_API_KEY:-}
      AzureBlob__ServiceUrl: ${AZUREBLOB_SERVICEURL}
      AzureBlob__AccountName: ${AZUREBLOB_ACCOUNT}
      AzureBlob__AccountKey: ${AZUREBLOB_KEY}
      AzureBlob__PhotosContainer: th-photos
      AzureBlob__CredentialsContainer: th-credentials
      AzureBlob__PaymentsContainer: th-payments
      AzureBlob__DisputesContainer: th-disputes
      Cors__AllowedOrigins__0: https://admin.tradiehunter.com
      Brand__FrontendBaseUrl: https://admin.tradiehunter.com
      DemoSeed__Enabled: "false"
      AdminSeed__Password: ${ADMIN_SEED_PASSWORD:?set a strong password in .env}
      DemoSeed__Password: ${DEMO_SEED_PASSWORD:-Demo1!TH}
      EmailSender__Host: ${SMTP_HOST}
      EmailSender__Port: ${SMTP_PORT:-587}
      EmailSender__Username: ${SMTP_USER}
      EmailSender__Password: ${SMTP_PASS}
      EmailSender__TlsMode: StartTls
      EmailSender__SandboxMode: "false"
      EmailSender__UseTemplates: "true"
      # Trial: set EMAIL_OTP_ONLY=true in .env — only sign-up/login OTP emails send;
      # everything else is in-app + push (backend/Services/OtpOnlyEmailSender.cs).
      EmailSender__OtpOnly: ${EMAIL_OTP_ONLY:-false}
      EmailSender__FromEmail: noreply@tradiehunter.com
      EmailSender__MailDomain: tradiehunter.com
      EmailSender__BounceAddress: bounces@tradiehunter.com
    volumes:
      - firebase-sa:/run/secrets:ro
    depends_on:
      db:
        condition: service_healthy
      redis:
        condition: service_healthy
    # no source bind-mount — production image is self-contained

  web:
    build:
      context: ./web
      dockerfile: Dockerfile.prod
      args:
        VITE_API_URL: https://api.tradiehunter.com/api
    restart: unless-stopped
    depends_on:
      - api

  caddy:
    image: caddy:2-alpine
    restart: unless-stopped
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy_data:/data
      - caddy_config:/config
    depends_on:
      - api
      - web

volumes:
  firebase-sa:
  caddy_data:
  caddy_config:
```

Deploy with both files:

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --build
```

## 5. Caddyfile (automatic HTTPS)

```caddy
api.tradiehunter.com {
    reverse_proxy api:8080
}

admin.tradiehunter.com {
    reverse_proxy web:80
}
```

Caddy obtains and renews Let's Encrypt certificates automatically once DNS resolves. First boot may take a minute while it validates.

## 6. Environment file

On the VM, create `.env` (chmod 600, never commit — it's already gitignored):

```bash
POSTGRES_USER=fixo
POSTGRES_PASSWORD=<strong random>
POSTGRES_DB=fixo
JWT_SECRET=<strong random, 64+ chars>
# Optional — omit entirely to disable Google sign-in (trial):
# GOOGLE_CLIENT_ID=<web OAuth client id>
FIREBASE_PROJECT_ID=<project id>
LINZ_API_KEY=<key>
AZUREBLOB_SERVICEURL=https://<account>.blob.core.windows.net
AZUREBLOB_ACCOUNT=<account>
AZUREBLOB_KEY=<key>
SMTP_HOST=<relay host>
SMTP_PORT=587
SMTP_USER=<user>
SMTP_PASS=<pass>
EMAIL_OTP_ONLY=true
ADMIN_SEED_PASSWORD=<strong random — appsettings.json ships a dev default>
```

Put the Firebase service-account JSON at a path mounted to `/run/secrets/firebase-sa.json` (e.g. `./secrets/firebase-sa.json` via a bind mount — adjust the volume in the override to match).

**Before first boot:** create the real Azure Blob Storage account + containers (`th-photos`, `th-credentials`, `th-payments`, `th-disputes`). The API creates containers lazily, but the account and key must be real.

## 7. Database migrations

The API does not auto-migrate. After first deploy:

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml \
  run --rm --entrypoint /bin/bash api -c "dotnet ef database update"
```

(dotnet-ef isn't in the runtime image — either add `dotnet tool install -g dotnet-ef` in a one-off SDK container pointed at the prod DB, or run migrations from CI. Take a `pg_dump` backup first.)

## 8. Verification checklist

- [ ] `https://api.tradiehunter.com` responds (no Swagger in Production — hit a public endpoint like `/api/config/locale`)
- [ ] `https://admin.tradiehunter.com` loads login
- [ ] Admin login works (secure `__Host-` cookie over HTTPS, same-site subdomains)
- [ ] SignalR connects through Caddy (admin realtime / tradie presence)
- [ ] Photo upload/download works against real Blob storage
- [ ] Email sends via SMTP relay
- [ ] Hangfire dashboard `/hangfire` loads for Superadmin only
- [ ] `docker compose ps` shows api/web/db/redis/caddy all healthy after a VM reboot (`restart: unless-stopped`)

## 9. Cost control & caveats

- **Credit expiry:** $100 / 12 months. Set an Azure **budget alert** (Cost Management → Budgets) at $80 so you're not surprised.
- **Deallocate when idle:** stopping the VM via portal deallocates compute billing (you still pay for the static IP + any disks). For a tester window, deallocating nights/weekends stretches the credit.
- **Hangfire requires the VM on** — scheduled jobs (offer timeouts, payment expiry, reminders) don't run while the VM is off. That's fine for testing; remember it before demoing.
- **One VM = single point of failure.** Acceptable for a pilot; move to Container Apps/App Service + Flexible Postgres later if it graduates.
- **Domain mismatch:** repo config still uses `tradiehunter.nz` for emails/legal links. Reconcile `Brand`/`Locale`/`EmailSender` once live (docs-sync).
- **Backups:** add a cron `pg_dump` to Blob storage or enable Azure Backup for the disk before real users.

## 10. Upgrade path (post-pilot)

If this graduates beyond testing, the same app splits cleanly onto PaaS:

| Piece | Azure service |
|---|---|
| API | Container Apps or App Service (Linux container) |
| Postgres+PostGIS | Azure Database for PostgreSQL Flexible Server (PostGIS extension supported) |
| Redis | Azure Cache for Redis Basic, or keep Redis container |
| Web | Azure Static Web Apps (free tier, managed cert + custom domain) |

That path costs roughly $40–60/month always-on — revisit only when the pilot proves out.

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
- `appsettings.json` ships no passwords: set `ADMIN_SEED_PASSWORD` in `.env` for the first boot.
- Take a nightly `pg_dump` off-box (cron → Blob storage) before real users.

**Payments for this launch:** Direct payment mode with the free period on. The homeowner pays the tradie, and the platform collects no fee. It is a database setting, not an environment variable: turn it on after the first deploy (§5.1).

## Architecture

```
GoDaddy DNS
  api.tradiehunter.com ──► VM public IP :443 ──► Caddy ──► api:8080   (.NET API + SignalR + Hangfire)
  admin.tradiehunter.com ─► VM public IP :443 ──► Caddy ──► web:8080  (React admin static build)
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

- `docker-compose.yml` is for development only (dev Dockerfiles, Azurite, MailHog, source mounts, seeded demo accounts). Production uses `docker-compose.prod.yml` **on its own**: never pass both with `-f`.
- The API does **not** run EF migrations on startup — apply them with the `migrate` service (§5).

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

## 3. Production files (committed)

| File | Purpose |
|---|---|
| `docker-compose.prod.yml` | db, redis (password), api, web, caddy, one-off `migrate`. Only Caddy publishes ports (80, 443). |
| `backend/Dockerfile.prod` | Published API, runs as a non-root user. |
| `web/Dockerfile.prod`, `web/nginx.conf` | Static build on `nginx-unprivileged` (port 8080). `VITE_API_URL` is baked in from `API_DOMAIN`. |
| `Caddyfile` | TLS, admin security headers and CSP, token redaction in logs. |
| `.env.prod.example` | Every value the stack reads. |

## 4. Environment and secrets

```bash
cp .env.prod.example .env && chmod 600 .env      # fill it in
mkdir -p secrets                                  # git-ignored
# copy the Firebase service-account JSON to secrets/firebase-sa.json, then let the
# API's non-root user (group of $APP_UID in the aspnet image, 1654) read it:
sudo chown root:1654 secrets/firebase-sa.json && sudo chmod 640 secrets/firebase-sa.json
```

Generate passwords and `JWT_SECRET` fresh (`openssl rand -hex 32`); never reuse dev values. `OTP_PEPPER` is optional (derived from `JWT_SECRET` when unset).

**Back up the Data Protection key directory together with the database.** Bank account numbers are encrypted with it, and a database restored without those keys cannot read them. Once the API has started on a build that encrypts them, rolling back to an older build shows encrypted text as account numbers: restore the pre-deploy `pg_dump` instead.

Create the real Azure Blob Storage account and the containers `th-photos`, `th-credentials`, `th-payments`, `th-disputes` first. Uploading malware scanning is a Defender for Storage setting on that account.

## 5. Deploy and migrate

```bash
alias prod='docker compose -f docker-compose.prod.yml'
prod config --quiet                      # fails on any missing value
prod up -d db redis
prod run --rm --build migrate            # take a pg_dump first when the database has data
prod up -d --build
```

After the first boot, remove `ADMIN_SEED_PASSWORD` from `.env`.

Moving a VM that ran the old `-f` layering: the `fixo-pgdata` and `fixo-redisdata` volumes are reused, so `POSTGRES_PASSWORD` must match the password the database was created with. Stop the old stack first (`docker compose down`, without `-v`).

## 5.1 Turn on Direct payment with the free period

Do this **after the first deploy and before anyone posts a job**. Each job keeps the payment mode, free-period flag and fee percentages that applied when it was posted.

> SPECS §15 says to keep `Payments.Mode` on `Platform` until QA §7a passes. Confirm that check has passed before doing this on the live site.

**Before you start**

- Migrations are applied (§5). Direct mode needs the `P13…` migrations.
- `JobFlow:Version` is `2`. This is the default in `appsettings.json`; do not override it. Otherwise saving fails with `409 flow_version_required`.
- No `.env` or compose change is needed.

**Steps**

1. Sign in to `https://admin.tradiehunter.com` as Staff or Superadmin.
2. Open **Settings → Payments**.
3. Set **Payment mode** to **Direct (homeowner pays the tradie)**. The fee settings appear.
4. Check that **Free period** is **on** (it is on by default).
5. Leave the other values at their defaults unless the owner has decided otherwise: homeowner fee 1%, tradie fee 1%, statement closes Monday, 3 days to pay, auto-confirm after 72 hours.
6. **Fee account name**, **number** and **reference format** can stay blank during the free period. Fill them in before ending it.
7. Click **Save payment settings**.

**Confirm it worked**

- **Audit Logs** shows `settings.payments.update`.
- `GET /api/config/payments` (signed in) returns mode `Direct` with the trial flag on.
- The menu shows **Fee statements** and **Fee ledger**.

**Tell tradies:** they must add their bank account name and number to their profile. Without both they get no direct-payment jobs.

**Ending the free period later:** enter the real fee account details first, then switch **Free period** off and save. Only jobs posted afterwards are charged.

**Rolling back:** set **Payment mode** to **Platform** and save. Jobs already posted stay Direct and finish that way. Before new Platform jobs reach payment, set real platform bank details.

## 6. Caddy and certificates

Caddy obtains and renews Let's Encrypt certificates once DNS resolves. It has the fixed address `172.30.0.250`, which is the only proxy the API believes for client IP and scheme. If that subnet clashes with the host network, change it in both places in the compose file.

## 7. Backups and firewall

- Nightly, off the box: `docker compose -f docker-compose.prod.yml exec -T db pg_dump -U fixo fixo | gzip > fixo-$(date +%F).sql.gz`, then upload to Blob storage. Restore one before trusting it.
- Keep the `fixo-dpkeys` volume: losing it signs staff out and breaks pending invites.
- NSG inbound: 22 (your IP only), 80, 443. Nothing else.

## 8. Verification checklist

- [ ] `https://api.tradiehunter.com` responds (no Swagger in Production — hit a public endpoint like `/api/config/locale`)
- [ ] `https://admin.tradiehunter.com` loads login
- [ ] Admin login works: the emailed code arrives (set the SMTP relay first; staff addresses must be real mailboxes) and the cookie is the secure `__Host-` one over HTTPS
- [ ] A staff account is refused at `/api/auth/login`
- [ ] SignalR connects through Caddy (admin realtime / tradie presence)
- [ ] Photo upload/download works against real Blob storage
- [ ] Email sends via SMTP relay
- [ ] Hangfire dashboard `/hangfire` loads for Superadmin only
- [ ] `docker compose -f docker-compose.prod.yml ps` shows api/web/db/redis/caddy running after a VM reboot, and only caddy has published ports
- [ ] `curl -I https://admin.tradiehunter.com` shows `content-security-policy`, `strict-transport-security` and `x-frame-options`
- [ ] The browser console shows no CSP violations on photo, receipt and credential screens
- [ ] A scan from outside shows only 22, 80, 443
- [ ] Settings → Payments shows **Direct** with **Free period** on (§5.1)
- [ ] A test job runs end to end: tradie with bank details accepts, homeowner approves (no fee line), uploads a receipt, tradie confirms, job is **Completed**
- [ ] The Fee ledger shows that job as waived with no fee, and no fee statement is created
- [ ] Before using Platform mode: platform bank account details are real, not the `00-0000-0000000-00` placeholder
- [ ] The last `pg_dump` restores

## 8.1 Before launch

Do these in order, starting with the secrets.

- [ ] **Secrets:** rotate `JWT_SECRET` (signs everyone out) and any exposed OAuth secret, rotate or delete the seeded accounts, and revoke the pasted GitHub token ([task 17](todos/17_security_remediation_tasks.md) O0.1 to O0.3).
- [ ] **Company details:** add the NZBN, registered office and postal address to the Terms and Privacy pages.
- [ ] **Legal links:** https://tradiehunter.com/terms/ and https://tradiehunter.com/privacy/ load, and no production setting still points to `.nz`.
- [ ] **Payment window:** nothing in the production environment overrides the 24-hour window (`PaymentInstructions__WindowHours`).

## 9. Cost control & caveats

- **Credit expiry:** $100 / 12 months. Set an Azure **budget alert** (Cost Management → Budgets) at $80 so you're not surprised.
- **Deallocate when idle:** stopping the VM via portal deallocates compute billing (you still pay for the static IP + any disks). For a tester window, deallocating nights/weekends stretches the credit.
- **Hangfire requires the VM on** — scheduled jobs (offer timeouts, payment expiry, reminders, receipt auto-confirm, weekly fee statements) don't run while the VM is off. That's fine for testing; remember it before demoing.
- **One VM = single point of failure.** Acceptable for a pilot; move to Container Apps/App Service + Flexible Postgres later if it graduates.
- **Domain:** emails and legal links use `tradiehunter.com`. The seeded admin login default stays `admin@tradiehunter.nz`; set `ADMIN_SEED_EMAIL` before the first deploy to change it.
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

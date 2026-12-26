# 17 — Implementation tasks: security remediation (re-audit v2)

> **Source:** security re-audit v2 of `a18c310` (2026-12-23): backend (BE), web (WEB), mobile (MOB) and repo-level (XC) findings. The reports are not in the repo.
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (say why).
> **Rules for every task:** backend `dotnet` runs in the `api` container, every status change goes through `IJobStatusService`, Platform payment mode keeps working, no new dependency without sign-off (marked **[dep]**). After behaviour changes run skill `docs-sync`.
> **Watch:** lines marked **Watch** are places where the obvious fix, or the audit's suggested snippet, breaks something or does not work.
> **Testing:** backend tests use the EF InMemory provider, which does not support `ExecuteUpdateAsync` and has no `xmin`. Check BE-07, BE-13 and BE-14 against Postgres.

## Phase 0 — owner actions (no code, do first)
- [ ] O0.1 (BE-01) The fallback signing secret in `docker-compose.yml` is public and in history since the first commit. If Google issued it, reset that OAuth client secret. Set a new random `JWT_SECRET` in every environment built from this compose file (signs everyone out).
- [ ] O0.2 (BE-05) In every deployed environment, rotate or delete the seeded Superadmin and demo accounts.
- [ ] O0.3 (XC-03) Revoke the GitHub token that was pasted into the audit chat; use short-lived read-only tokens.
- [~] O0.4 Decided: no two-person approval; auto-confirm cap NZ$500 (BE-21); staff sign-in with a short-lived emailed code (WEB-02); no certificate pinning or root detection (MOB-04). Still open: the other auto-verification rules (BE-20) and each **[dep]** below.

## Phase 1 — stop the immediate exposure
Done when: no default secret or password reaches a running non-dev app, `npm audit` shows no critical, and dev services listen on loopback only.
- [x] P1.1 (WEB-01) `npm audit fix` in `web/` (vite 8.4.6, axios 1.23.0, react-router 7.18.8, playwright 1.66.1). Lint, unit tests, build and design checks pass. The Playwright suite has not been run (needs the API); run `npx playwright install` first.
- [x] P1.2 (WEB-01) Zod 4.6.7; `npm audit` reports 0. **Note:** a schema-level `error` also replaces default check messages, so limit it to the type error (see `cancellationSettingsSchema.ts`). Default messages for checks without their own text now use Zod 4 wording.
- [x] P1.3 (BE-16, WEB-01) `docker-compose.yml`: publish db, redis, azurite, mailhog, web and api on `127.0.0.1`. **Watch:** physical-device testing uses the LAN IP, so make the API bind address an env var with a loopback default.
- [x] P1.4 (BE-01) Replace the `Jwt__Secret` fallback with `${JWT_SECRET:?…}`; document it in `.env.example`; in `Program.cs` reject secrets under 32 bytes or starting `GOCSPX-`. **Watch:** `e2e-mobile.yml`, `dev.sh` and `dev.ps1` set no secret today and would stop working; generate one in each.
- [x] P1.5 (BE-05) Remove the admin and demo passwords from `appsettings.json` and the code fallbacks in `AdminSeedService` and `DemoSeedService` (skip seeding when unset); set `DemoSeed:Enabled=false` there and refuse to start if it is true outside Development. **Watch:** a clean clone and CI have no `appsettings.Development.json`, so pass dev values through compose env or the seed, dev and e2e scripts fail to log in.

## Phase 2 — access control and sessions
Done when: tests show a third user gets 404 on another job's dispute and reviews, and a deactivated account is rejected on REST, admin cookie and hubs.
- [x] P2.1 (BE-02) `GET /api/disputes/{id}`: pass the caller to `DisputeService.GetDisputeAsync`; 404 unless homeowner or matched tradie. Remove the dead `[Authorize(Roles = "Admin")]` list action. Staff already use `/api/admin/disputes/{jobId}`.
- [x] P2.2 (BE-03) Same party check on both evidence endpoints; refuse when the dispute is `Resolved`; cap file count, size and text length; server-chosen blob key (no client file name). Uses P3.1. **Watch:** the app sends these files without an explicit content type, so detect the type from the bytes and test an upload from a phone.
- [x] P2.3 (BE-06) Apply `VisibleAt(DateTime.UtcNow)` in `GetReviewsForUserAsync`; add the party check to `GET /api/jobs/{id}/reviews`; shorten reviewer names on the public list.
- [x] P2.4 (BE-12) `GET /api/profile/{id}`: require sign-in, return active tradies only, shorten the last name. The app already sends its token and only asks for tradies.
- [x] P2.5 (MOB-07) **Before P2.6:** sign out only on 401/403 from refresh, not on timeouts or offline; drop the hand-set `Authorization` headers in repositories.
- [x] P2.6 (BE-04) Re-check `IsActive`, lockout and role in the cookie's `OnValidatePrincipal` and JWT `OnTokenValidated`; cap the admin cookie at 8 h; JWT lifetime 15 min. **Watch:** add to the existing `JwtBearerEvents` (keep `OnMessageReceived`), register `AddMemoryCache()` if caching, and close already-open hub connections on deactivation, since a connect-time check does not drop them.
- [x] P2.7 (BE-10) Only Superadmin may deactivate, suspend, reactivate or warn staff; `PUT /api/admin/settings` becomes Superadmin-only, validated and persisted through `IPlatformSettings`; hide the form from Staff in web.

## Phase 3 — uploads, auth hardening, money integrity
Done when: spoofed files are refused, auth endpoints return 429 under load, and parallel money actions give one success and one 409.
- [x] P3.1 (BE-11) One `FileUploadValidator` (size, magic bytes, server-chosen extension and content type, sanitised name) for job photos, payment, Direct and fee receipts and dispute evidence; serve as attachment with `nosniff`; strip photo GPS data **[dep if a library is needed]** (JPEG/PNG EXIF stripped in pure C#; no new dep); enable malware scanning in production (ops/Defender for Storage). Include HEIC.
- [x] P3.2 (BE-15) Forwarded headers (trusted proxy only), HSTS, security headers, real `AllowedHosts`, persisted Data Protection keys **[dep: Redis key store package]**. **Watch:** scope `default-src 'none'` to `/api`, or Swagger and the Hangfire dashboard break. (Keys persisted to a directory, `DataProtection:KeysPath`, so no Redis package. Keys are not encrypted at rest. Not yet built or run.)
- [x] P3.3 (BE-07, WEB-02) After P3.2: rate limits on login, register, google, refresh, verify-email, resend-otp, admin-login, set-password and complete-registration, plus a per-user limit on uploads; count OTP attempts atomically and throttle per email. **Watch:** do not limit the whole `AuthController` (the web calls `admin-me` constantly); make limits configurable so e2e runs do not hit 429. (Built-in rate limiter; per-email counts are in memory, per instance. Not yet built or run.)
- [x] P3.4 (WEB-02) Emailed 6-digit code (10 min, 5 attempts) for Staff and Superadmin sign-in, and again before refunds, payouts and invites when the last code is over 10 minutes old; no authenticator app and so no recovery codes. Staff passwords 12+ and checked against Have I Been Pwned. Staff get no mobile/API token outside Development, so the code cannot be bypassed. **Owner:** every staff address, including the seeded Superadmin, must receive email before deploying; existing admin sessions end. (Web lint, unit tests and build run. Backend not yet built or run; e2e not run.)
- [x] P3.5 (BE-08) Re-registering an unverified email replaces the password, revokes tokens and sends a new OTP. (Not yet built or run.)
- [x] P3.6 (BE-09) Check the password before reporting verified, active or role state; one generic admin-login error; `resend-otp` always 200; equalise timing. Keep the pending-invite message (plan 12 D6) and decide whether the Google-only and "Email already exists" messages stay. (Google-only, "Email already exists" and lockout 429 messages kept; change if the owner wants them generic. Not yet built or run.)
- [x] P3.7 (BE-13) Atomic refresh-token consume, revoke all on reuse, require an active user; no `stub-refresh-token` from set-password. **Watch:** a lost refresh response followed by a retry now signs the user out; test with P2.5. (Not yet built or run.)
- [x] P3.8 (BE-14) `xmin` concurrency token on Payment, Payout, PayoutBatch, Refund, Dispute, Job, EmailOtp, RefreshToken, DirectPaymentReceipt, FeeStatement, FeeStatementReceipt and UserWarning; map conflicts to 409; transactions around multi-row money writes; Hangfire jobs must handle the conflict. Inspect the generated migration before applying. (The migration is hand-written and empty; run `dotnet ef migrations has-pending-model-changes`. Not yet built or run.)

## Phase 4 — deployment, web and mobile release
Done when: the production compose publishes only Caddy's 80 and 443, headers are present, and a release build is signed with the release key and uses HTTPS.
- [x] P4.1 (BE-16, XC-04) Commit `backend/Dockerfile.prod` (non-root), `web/Dockerfile.prod`, a **standalone** `docker-compose.prod.yml` (no `-f` layering) with a Redis password, and a `Caddyfile`; update `RUNBOOK-AZURE.md`; confirm backups and firewall rules. **Watch:** add `backend/.dockerignore` and `web/.dockerignore` first; the root one does not apply to those build contexts, so local secret files would be copied into images. `nginx-unprivileged` listens on 8080, not 80. (Compose config validated; images not yet built or deployed. Backups and firewall rules are documented in the runbook for the owner to confirm.)
- [x] P4.2 (WEB-03) CSP with `frame-ancestors 'none'`, HSTS, `nosniff`, referrer and permissions policy; move the inline theme script to a file; allow the API over `https` and `wss` and blob images. (Headers in `Caddyfile`; checked with a local Caddy 2.6 and nginx: login page renders with no CSP violation. Signed-in screens not checked.)
- [x] P4.3 (WEB-04) Require `X-Requested-With` on unsafe cookie-authenticated requests and send it from axios. **Watch:** place the middleware after `UseAuthorization` (before it, the cookie user is not set and nothing is enforced); SignalR's negotiate is a POST, so give the hub connection the same header. (Keyed on the presence of the admin cookie, so it does not depend on which scheme authenticated. Backend not yet built.)
- [x] P4.4 (WEB-10, BE-17) `Origin` allow-list for `/hubs/*`; remove tradies from job groups when an offer ends; chat rate limit; redact `access_token` in proxy logs. (Group membership is now limited to a pending offer or open quote; chat limit is in memory, per instance. Backend not yet built.)
- [~] P4.5 (MOB-01, MOB-14) Release signing from an ignored `key.properties`, R8, fail the release build if it is missing (debug builds unaffected); register the release SHA-1/256; remove or restrict old app-ID registrations; check the Google client IDs match the backend. (Code written, not built. Parked on owner actions: create the key, register its SHA-1/256, clean up old app IDs, check Google client IDs; see OPERATIONS §3. Also check iOS: the URL scheme in `Info.plist` does not match `iosClientId` in `firebase_options.dart`.)
- [x] P4.6 (MOB-02) One `resolveBaseUrl()` for Dio and SignalR; release requires an `https` `API_BASE_URL` and skips the emulator rewrite. (Release also refuses cleartext through the Android network security config. Not yet built or run.)
- [x] P4.7 (MOB-03) `allowBackup="false"` and data extraction rules. (Not yet built.)
- [x] P4.8 (MOB-12) `aps-environment` set per build configuration. (Debug and Profile `development`, Release `production`. Not yet built.)

## Phase 5 — remaining hardening
Done when: every item is done or parked with a reason.
- [~] P5.1 (BE-20) Per O0.4: conditions for auto-verification, no auto-verify after a staff rejection. **Watch:** `/api/config/verification` already requires sign-in and the app reads `adminEnabled`; do not just remove the field. (O0.4: no second person for overrides or payout-account approval.) (Done: after a staff rejection that credential type waits for staff; the backfill needs an active account with a confirmed email; certifications and other documents need a file. Parked: any further auto-verification conditions, which O0.4 leaves open. Not yet built or run.)
- [~] P5.2 (BE-21) Payment reference on transfers, soft duplicate signal **[dep]**, auto-confirm cap of NZ$500, generic duplicate message. (Done: cap of NZ$500 per job with a one-off staff alert above it; bank reference shown to the tradie; one duplicate message. Parked: the soft duplicate signal, which needs sign-off for an image library. Not yet built or run.)
- [x] P5.3 (BE-22) A changed bank account name also resets `BankAccountVerified`. (Not yet built or run.)
- [x] P5.4 (BE-18) Encrypt bank account numbers (backfill rows, mask in staff UI); HMAC OTPs with a server pepper. **Watch:** only after P3.2 persists Data Protection keys, or a restart makes the numbers unreadable. (Encryption in an EF converter, one-time backfill at startup; staff screens already masked the number. OTP pepper is `Security:OtpPepper`, else derived from the JWT secret. Codes pending at deploy stop working. Not yet built or run.)
- [x] P5.5 (BE-19) Stop logging FCM tokens; SMTP TLS by default; move `userId` and `registrationToken` to the body (server accepts both until old app builds are gone); Hangfire filter authenticates the admin cookie; fix the duplicated `JobStatus.Requested` condition. (Deploy the API before the new app build. Remove the query parameters on `complete-registration` once old builds are gone. Not yet built or run.)
- [ ] P5.6 (WEB-05) `safeHref()` for every server-supplied link; lint `target="_blank"`.
- [ ] P5.7 (WEB-06, WEB-07, WEB-08) Role-aware routes and buttons; production build fails without an `https` `VITE_API_URL`; generic unreachable-server message; 15 min idle logout that ignores background polling.
- [ ] P5.8 (WEB-09) Delete `web/pwdebug.mjs`; e2e credentials from env only; remove `jwt-decode`.
- [ ] P5.9 (MOB-04) `FLAG_SECURE` and app-switcher blur on payment and credential screens (platform channel). (O0.4: no pinning or root detection.)
- [ ] P5.10 (MOB-05, MOB-06) Move notification feed and address history to secure storage, cap and clear on logout; one configured storage instance; clear it on first run after reinstall; test upgrade from a v9 storage build.
- [ ] P5.11 (MOB-08, MOB-09) `https` only for external links and photos in release (dev photos are `http` Azurite); do not persist signed photo URLs, refetch on 403.
- [ ] P5.12 (MOB-10) Obfuscate and keep symbols; run `osv-scanner` on `pubspec.lock`; restrict Firebase API keys and enable App Check **[dep]**; delete `mobile/firepit-log.txt`.
- [ ] P5.13 (MOB-11) Replace `debugPrint` of exceptions with a logger that is silent in release.
- [ ] P5.14 (MOB-13) Validate `jobId` as digits before routing; private lock-screen visibility; full-screen alert only for an available tradie; Play justification.

## Phase 6 — CI and repo hygiene
Done when: a new high advisory or a committed secret fails the build.
- [ ] P6.1 (XC-02) Security job: gitleaks, `dotnet list package --vulnerable` (fail on output), `npm audit --audit-level=high` (after P1.2), OSV-Scanner, CodeQL; `permissions:` blocks; actions pinned to SHAs; `dependabot.yml`; branch protection on `main`.
- [ ] P6.2 (XC-01) Replace the three committed MCP configs with `*.example` files and ignore the real ones; remove the database tool auto-approval.

## Verification
- [ ] V.1 Backend tests: dispute and review access, deactivation, upload spoofing, concurrent confirm; Postgres smoke for 429, OTP parallel attempts and refresh reuse.
- [ ] V.2 `npm audit --audit-level=high` clean; `curl -I` shows CSP, HSTS and framing headers.
- [ ] V.3 `apksigner verify --print-certs` shows the release key; `docker compose -f docker-compose.prod.yml config` publishes only Caddy; outside scan shows only 22, 80, 443.

# TradieHunter — Running Tests

Two halves: **automated layers** (everything down to "Regression gate") and a **hands-on manual testing guide** (sections 8–13 at the end). The manual release checklist by actor is [QA.md](QA.md); this file says *how to set up, drive and judge* a manual run, and holds the scripted cases for the offer lifecycle, presence, incoming-request alert, notifications, chat and photo work (QA fix plan P0–P3) and the latest mobile onboarding/profile changes. Commands assume macOS + OrbStack, Flutter on the host, `dotnet` only inside the `api` container.

**Contents:** Prerequisites · Unit/widget · Flutter integration · Admin web · Verification scripts · Seed data · State needed · CI · Regression gate · **Manual testing guide** (setup, rules, cases MT-01…MT-14, device matrix, troubleshooting, sign-off)

## Prerequisites

| What | Check |
|---|---|
| Stack up | `docker compose ps`: api, db, redis, azurite healthy |
| Flutter SDK | `flutter --version` |
| Node ≥ 20 | `node --version` |
| Playwright | `ls web/node_modules/@playwright/test` |
| `integration_test` | `grep integration_test mobile/pubspec.yaml` |

**1. Credentials bundle (fresh clone):** unzip `qa-credentials.zip` into `<repo-root>/qa-credentials/` (so `qa-credentials/.env`, `qa-credentials/backend/firebase-service-account.json`, `qa-credentials/backend/appsettings.Development.json`, `qa-credentials/mobile/.env.json`, `qa-credentials/mobile/android/app/google-services.json`, `qa-credentials/mobile/ios/Runner/GoogleService-Info.plist`, `qa-credentials/web/.env`, etc. are present; gitignored). `dev.sh qa` / `dev.ps1 qa` copies them to their respective paths automatically.

**2. Stack and accounts:**

```sh
# macOS / Linux:
./dev.sh qa --fresh                              # copy qa-credentials/, wipe volumes, start Docker, wait for API/MailHog, seed all
```

```powershell
# Windows (PowerShell):
.\dev.ps1 qa -Fresh                              # copy qa-credentials\, wipe volumes, start Docker, wait for API/MailHog, seed all
```

Omit `--fresh`/`-Fresh` to keep existing DB data; add `--build`/`-Build` to rebuild images, `--personas`/`-Personas` to also provision `qa+<runid>-*` accounts. Or run the steps individually against an already-running stack:

```sh
bash scripts/seed-test-accounts.sh
python3 scripts/e2e-credentials.py --keep
```

**3. Launch mobile & web clients:**

```sh
# macOS / Linux (dev.sh) or Windows PowerShell (dev.ps1 for Android/Web):
./dev.sh android          # .\dev.ps1 android   — single Android emulator
./dev.sh android2         # .\dev.ps1 android2  — two Android emulators in parallel (HO + TR)
./dev.sh android-attach   # .\dev.ps1 android-attach — attach 2nd terminal to 2nd Android emulator
./dev.sh ios              # macOS only — single iOS simulator
./dev.sh ios2             # macOS only — two iOS simulators in parallel (HO + TR; ios2-rebuild to rebuild native/env)
./dev.sh web              # .\dev.ps1 web       — Flutter app in Chrome
# Admin web dashboard: http://localhost:3000 (started automatically by Docker)
```

## Unit and widget tests

```sh
docker compose run --rm --entrypoint /bin/bash api -c "dotnet build && dotnet test"   # backend
cd mobile && flutter analyze && flutter test --reporter expanded                      # mobile
cd web && npx tsc -b && npx oxlint                                                    # web types + lint
```

Backend suites include `JobFlowTransitionTests` (one test per v2 edge), `JobMoneyTests`, `JobValidatorTests`, the email renderer/golden tests, **`P0QaFixesTests`** (§7a timeout guard, §7b decline notification, §7d offer-expiry accept guard, §4 photo URL signing — 5 tests), **`P1OfferLifecycleTests`** (§2A withdraw, atomic accept, sibling `Superseded`/`JobClosed`, §2B re-contact policy), **`P2IncomingOfferTests`** (pending-offers query, FCM channel/time-sensitive config), and **`P3PresenceAndChatTests`** (§1 effective-online truth table, `TradiePresenceService`, `tradie_unreachable` on offline tradie, §6 FCM collapse key/tag). Other suites worth knowing: `OpenBoardTests` (open project board gating), `AdminUserManagementTests` and `AccountFlagServiceTests` (warn/suspend/resolve flags, deactivate/reactivate), `MatchingAccountGateTests` (inactive accounts excluded from matching), `PlatformSettingsTests` (quote windows, `Presence.GraceMinutes`), `JobHubAccessTests`, and the `Notification*` / `Email*` suites. Last recorded backend baseline (2026-11-28, after P3): **251/251** passing. Mobile: `flutter analyze` clean (0 issues); targeted P1/P2/P3/chat/tradie-home tests passing at that baseline. Mobile P-series files: `p1_offer_lifecycle_test` (offer event parsing incl. withdrawn/superseded/closed, error-code copy, "Withdraw request" label), `p2_incoming_offer_test` (offer queue ordering, server-clock offset, expiry pruning, countdown label, push → full-screen route, channel selection), `p3_presence_chat_test` ("Online now" / "Active N min ago" label). Also `tradie_onboarding_test`, `ui/phase3_shared_test` (settings/profile), `ui/phase4_ho_home_test`, `ui/phase5_tr_home_test`, `ui/phase5_tr_onboarding_test`. Web `tsc --noEmit` clean. **These figures are the last recorded baseline; they were not re-run when this file was revised.** **v1.7 has not been run through CI yet**; do that before flipping `JobFlow:Version`.

Mocked-font widget tests do not prove actual-font, golden, device, route or live-flow acceptance.

## Unified E2E flows (`scripts/e2e/run.py`)

One entry point for the recordable, per-feature flows (plan: `docs/todos/12_e2e_flow_unification_plan.md`). Each flow provisions or reuses its own minimal persona fabric, plays on iOS simulators (homeowner and tradie) and a headed Chromium (admin), then asserts through the API.

```sh
python3 scripts/e2e/run.py --list                       # every flow, actors, persona needs, parked ones marked
python3 scripts/e2e/run.py booking_hourly               # one flow, alone
python3 scripts/e2e/run.py booking_hourly chat          # several, in the order given
python3 scripts/e2e/run.py --all --fail-fast            # every non-parked flow
python3 scripts/e2e/run.py --tour --only a,b --skip c   # the demo tour, in contract order
python3 scripts/e2e/run.py --only-preflight             # check the environment, change nothing
```

Other flags: `--record`, `--capture-sims`, `--pace`, `--theme`, `--manifest PATH`, `--keep-accounts`, `--cleanup`, `--retry N`, `--timeout S`, `--build-timeout S`, `--homeowner-udid`, `--tradie-udid` (see `run.py --help`). Needs the local stack and MailHog (`docker compose up -d`), Flutter, one or two booted iOS simulators depending on the flow, and Playwright Chromium for admin scenes (`cd web && npm ci && npx playwright install chromium`). Local stack only; reports and logs go to `$TMPDIR/fixo-e2e/<run>/`.

Layout: `scripts/e2e/flows/<id>.py` (descriptor, pre-roll, post-asserts), `scripts/e2e/lib/` (stage, sims, fabric, api, asserts, report), `mobile/integration_test/flow_runner_test.dart` plus `scenes/` (selected by `--dart-define=FLOW=<id>`; run it through `run.py`, not by hand), `web/e2e/flows/` (admin scenes). Self-tests that need no stack: `cd scripts && python3 -m unittest discover -s e2e/tests -t .`.

Known native gaps (documented, not worked around): photo and credential uploads go through the API (the native picker can't be driven), Google login. Parked flows: `booking_no_show` (15-minute post-start gate) and `booking_dispute_refund` (refund outcomes not supported yet).

**Out of scope for flows (capture suites, unchanged):** `screenshots_test.dart`, `screenshots_device_test.dart`, `screenshots_fixup_test.dart`, `screenshots_variants_test.dart`, `scripts/run-shots.sh`, `run-device-sweep.sh`, `mk-*-fixtures`, `compare-shots.py`, `check-*.py`, `web/e2e/admin-shots.mjs`, the `p3`/`p4`/`p12` smoke scripts. **Kept checks:** `web/e2e/checks/responsive.spec.ts` (layout, not a flow).

CI: `.github/workflows/e2e-mobile.yml` is a manual (`workflow_dispatch`) macOS job that runs `run.py --all --fail-fast`. Untested on CI; no nightly until it has run green once.

## Flutter integration tests (simulator)

```sh
cd mobile
python3 scripts/e2e/run.py --list                      # flows run through run.py, not flutter test directly
```

| Define | Purpose |
|---|---|
| `FIXO_API_URL` | API base (default `http://localhost:5000`; Android emulator `http://10.0.2.2:5000`) |
| `FIXO_PERSONA=homeowner\|tradie` | Which role runs in two-device suites |
| `FIXO_DISABLE_PUSH=true` | Skip the iOS notification prompt so it can't stall tests or screenshots |

**Per-feature suites are gone.** `cancellation`, `dispute`, `job_lifecycle`, `job_request`, `live_chat`, `matching`, `payment`, `v2_flows`, `persona_fabric`, `demo_tour` and `auth` were absorbed by flows (plan 12, U7.2; `auth` by `signin_session`, `signup_*`) and deleted; see the flow list above. What is left in `mobile/integration_test/`: the four `screenshots_*_test.dart` capture suites, `flow_runner_test.dart` and `scenes/`.

**Retired (plan 12, U7.5):** `scripts/run-e2e.sh` and `scripts/e2e-journey.py` are gone; every journey scenario is absorbed by a flow (`quote-settings` by `admin_ops` and `booking_project`). Use `python3 scripts/e2e/run.py`. `scripts/e2e-demo.py` stays as a shim for `--tour` for one release.

**Persona fabric:** `scripts/e2e-personas.py` provisions fresh `qa+<runid>-<role>-<n>@fixo.test` accounts via real signup + MailHog OTP + staff-approved credentials and writes `manifest.json` (`personas[]`, `jobs[]`). `run.py` uses it through `scripts/e2e/lib/fabric.py`; `scripts/e2e/run.py` supports `--fail-fast`, `--retry N`, `--timeout S`, `--cleanup`, `--repeat N` (the same flows N times on one fabric with no cleanup between, to prove they do not collide) and `--runtime-budget S` (default 480; flows over it are flagged, opt-in flows exempt). Each run writes `summary.md` / `summary.json` (runtime per flow, native gaps once per flow) next to the per-flow `timeline.md`.

**Payment mode pinning & Direct flows (plan 15):** Every money flow declares `payment_mode` (`"Platform"` or `"Direct"`), pins `Payments.Mode` in `pre_roll` via `scripts/e2e/lib/settings.py`, and restores the original settings in `cleanup` even on failure. Preflight and report headers print `Payments.Mode` and `Fees.TrialActive`. The Direct block (`direct_payment_happy`, `direct_payment_part_and_reject`, `direct_payment_waived`, `direct_mode_stamping`, `admin_direct_ops`) sits at the end of `--tour`, or can be run directly:
```sh
python3 scripts/e2e/run.py direct_payment_happy direct_payment_part_and_reject direct_payment_waived direct_mode_stamping admin_direct_ops
```
Time-gated Direct flows (`direct_payment_auto_confirm` — 1h `Fees.AutoConfirmHours` minimum; `direct_fee_statement` — weekly `Fees.PeriodDay` job; `direct_fee_freeze` — 1d `Fees.DueDays` overdue sweep) are `opt_in` because no dev-only Hangfire trigger exists; pass `--all --only <id>` or name them explicitly.

Helpers: `test_config.dart` (URL, accounts, timeouts), `auth_helper.dart`, `api_helper.dart`, `fixture_helper.dart` (used by `api_helper`), `manifest_helper.dart`, `demo_helper.dart`, plus `exception_log.dart` and `shot_env.dart` for the capture suites.

**Other device drivers:** `.maestro/` was retired with `signin_session` (plan 12, U7.3). `scripts/run-device-sweep.sh` and `scripts/run-shots.sh` are screenshot sweeps, not pass/fail gates. The old `run-live-chat.sh` is replaced by the `chat` flow.

**Gaps:** No automated mobile tests exist for P10 features (availability, blind reviews, bank details, photo limits), and none drive the **full-screen incoming alert, OS notifications, sound/haptics, or background/killed/locked delivery**: those are manual only (MT-08, MT-09). The offer-lifecycle UI (back-press withdraw prompt, tradie screen clearing on `superseded`/`closed`) has widget-level coverage only; the two-device behaviour is manual (MT-04–MT-06). `screenshots_test.dart` drivers also live in `integration_test/`; do not sweep the directory with `flutter test integration_test/`: `flow_runner_test.dart` needs the dart-defines `run.py` passes.

## Admin web (Playwright)

```sh
cd web
# accounts come from the environment only (values: the staff account from scripts/seed-test-accounts.sh)
export E2E_STAFF_EMAIL=… E2E_STAFF_PASSWORD=…
npm run test:e2e              # headless, starts Vite
npm run test:e2e:ui           # interactive
npx playwright test e2e/checks
npm run test:e2e:report
```

Playwright specs are kept only as non-flow checks in `web/e2e/checks/` (`responsive`, `job-progress`; plan 12 O6), outside `run.py` and the tour. Every other admin spec was absorbed by flows and deleted (plan 12, U7.3): `auth`, `payments`, `payouts`, `refunds`, `users`, `credentials`, `admin-quotes-settings*`, `disputes`, `persona-fabric`. Login state is saved once by `e2e/fixtures/auth.setup.ts` (staff account) to `e2e/.auth/staff.json` (gitignored; delete if the token expires). `web/e2e/admin-shots.mjs` needs the same two variables. The web flow scenes read the superadmin from `FIXO_ADMIN_EMAIL` / `FIXO_ADMIN_PASSWORD`, which `run.py` sets for them. On CI set `VITE_API_URL=http://localhost:5000/api`. The admin user page's online/last-seen row and the warn/suspend/resolve-flags actions have API/backend coverage but no dedicated Playwright assertion yet; check them by hand (MT-13).

## Verification scripts

| Script | Verifies | Needs |
|---|---|---|
| `scripts/web/render-probe.py` | A React page's rendered HTML against a JSON fixture (19 fixtures passing at last run) | `web/node_modules`, node |
| `scripts/e2e-credentials.py` | Credential-review API end to end incl. DB state; cleans up after itself (`--inspect`, `--keep`) | stack up |
| `scripts/e2e/run.py` | Recordable flows on the persona fabric (`--list`, `--all`, `--tour`; `e2e-demo.py` is a deprecated shim for `--tour`) | stack + MailHog, 1-2 iOS sims, Playwright Chromium |
| `scripts/p3-smoke.sh`, `p4-smoke.sh` | Offer flows; payment data seeding (manual exploration only) | stack |
| `scripts/p12-smoke.sh` | Full v2 flow: post → pick → accept → in progress → adjust → complete → approve → pay → verify → payout | stack, `JobFlow:Version=2` |
| `scripts/address-resolution-tests`, `flutter test test/address_resolution_test.dart` | LINZ resolver contract and client behaviour | LINZ key (server) |
| `scripts/e2e/api_project_money_test.py` | Project pricing models (Fixed, HourlyWithCap, EstimateRange) end-to-end money/commission/payout | stack up |
| `scripts/e2e/api_posting_accepting_test.py` | Posting & accepting negatives (withdrawn, declined re-ask, other tradie, concurrent accept, 4th quote cap) | stack up |
| `scripts/e2e/api_chat_test.py` | Chat paging (`beforeId`), REST & SignalR hub limits (2000/2001 chars, 30/min), closed-chat 409, project chat | stack up, `web/node_modules` |
| `scripts/e2e/api_direct_payment_matrix_test.py` | Direct project matrix (Trial on/off), mid-flight trial stamping, Platform commission under trial, over-balance/part/double-confirm | stack up |

New unified E2E flows (see `python3 scripts/e2e/run.py --list`): `booking_urgent_direct` (native post-job form for High-urgency hourly ~20m window + project form) and `booking_project_complete` (Fixed project check-out → approve → pay → admin verify → `Completed`). Use `--allow-fallbacks` when recording demos if you want API fallbacks not to fail a flow.

`render-probe` renders a page with React, React Query and a `MemoryRouter` via `vite build --ssr`, stubs `localStorage` and the axios adapter, seeds the query cache under the page's own query key (`prefetch`), and asserts `expect` needles against the HTML (React's `<!-- -->` separators stripped). Example: `python3 scripts/web/render-probe.py --page features/credentials/pages/CredentialQueue --fixture scripts/web/fixtures/credentials/multi-page.json`. `--keep` leaves `web/.probe/` for debugging. Exit code is non-zero on failure, so it is CI-safe. `scripts/one-off/` holds spent helper scripts kept for provenance only.

## Seed data and accounts (dev only)

Auto-seeded on API startup in Development (`DemoSeedService`, `AdminSeedService`; credentials in `appsettings.Development.json`):

| Email | Password | Role |
|---|---|---|
| `homeowner@tradiehunter.nz` | `Demo1!TH` | Homeowner "Sarah Mitchell" with jobs, chat, reviews |
| `tradie@tradiehunter.nz` | `Demo1!TH` | Tradie "James Ruru" / Ruru Plumbing Ltd, verified, Auckland CBD |
| `admin@tradiehunter.nz` | `Admin1!TH` | Superadmin |

From `seed-test-accounts.sh` (password `Test1234!`, except `staff@fixo.test`: `Staff-dev-only-2026!`): `homeowner-a@fixo.test` (verified), `tradie-verified@fixo.test` (verified, approved licence, $85.50/hr, **no bank details**), `unverified@fixo.test` (OTP gate), `staff@fixo.test`. Web admin sign-in also asks for the emailed code (read it in MailHog). A dev database seeded before this change still has the old staff password: reset it with `./dev.sh qa --fresh`. Create by hand: a paused tradie (`POST /api/profile/availability {"available": false}`), and bank details via `PUT /api/profile` for payout tests. The `@fixo.*` domains are test identifiers and stay.

### Demo request set: 1 homeowner + 2 nearby tradies (default 25 km radius)

For demoing a direct request end to end, use three accounts whose locations are a few km apart in Auckland, so both tradies are comfortably inside the **default service radius of 25 km** (`TradieProfile.ServiceRadiusKm`, default `25`; do not set it per account). All use password `Test1234!`. Coordinates are approximate and only matter to the tradies; the homeowner's location is the **job address** you pick when posting.

| Label | Email | Role / state | Location (approx.) | Rate |
|---|---|---|---|---|
| **HO** | `homeowner-demo@fixo.test` | Homeowner, email verified | Post the job at **8 Ponsonby Road, Ponsonby, Auckland 1011** (≈ -36.858, 174.745) | n/a |
| **TR1** | `tradie-verified@fixo.test` (from `seed-test-accounts.sh`) | Verified, Plumbing, approved licence, available | Auckland CBD (-36.8485, 174.7633), ≈ 2 km from the job | $85.50/hr |
| **TR2** | `tradie-demo-2@fixo.test` | Verified, Plumbing, approved licence, available | Mt Eden (-36.8760, 174.7640), ≈ 3 km from the job | $90.00/hr |

Create HO and TR2 (TR1 already exists after `seed-test-accounts.sh`). Coordinates are sent **without** an address on purpose: when `address` is present the server geocodes it through the LINZ resolver and ignores latitude/longitude, which leaves the location empty on a stack with no LINZ key. The address text is then set directly.

```sh
API=http://localhost:5000/api; PASS='Test1234!'
psql_run() { docker compose exec -T db psql -U fixo -d fixo -tA -c "$1"; }
register() { curl -s -o /dev/null -X POST $API/auth/register -H 'Content-Type: application/json' \
  -d "{\"firstName\":\"$2\",\"lastName\":\"$3\",\"email\":\"$1\",\"password\":\"$PASS\",\"role\":$4}"; \
  psql_run "UPDATE \"AspNetUsers\" SET \"EmailVerified\"=true, \"EmailVerifiedAtUtc\"=now() WHERE \"Email\"='$1';"; }
login() { curl -s -X POST $API/auth/login -H 'Content-Type: application/json' \
  -d "{\"email\":\"$1\",\"password\":\"$PASS\"}" | python3 -c "import sys,json;print(json.load(sys.stdin)['token'])"; }

register homeowner-demo@fixo.test Demo Homeowner 0
register tradie-demo-2@fixo.test  Demo Tradie2   1

T=$(login tradie-demo-2@fixo.test)
curl -s -o /dev/null -X PUT $API/profile -H 'Content-Type: application/json' -H "Authorization: Bearer $T" \
  -d '{"firstName":"Demo","lastName":"Tradie2","phone":"+6421000002","latitude":-36.8760,"longitude":174.7640,"tradeCategory":"Plumbing"}'
UID2="(SELECT \"Id\" FROM \"AspNetUsers\" WHERE \"Email\"='tradie-demo-2@fixo.test')"
psql_run "UPDATE \"TradieProfiles\" SET \"Address\"='Mt Eden Road, Mt Eden, Auckland 1024', \"IsVerified\"=true, \"IsAvailable\"=true WHERE \"UserId\"=$UID2;"
PID=$(psql_run "SELECT \"Id\" FROM \"TradieProfiles\" WHERE \"UserId\"=$UID2;")
psql_run "INSERT INTO \"TradieCredentials\" (\"TradieProfileId\",\"Type\",\"FileKey\",\"OriginalFileName\",\"Status\") VALUES ($PID,'License','seed/tradie-demo-2-license.pdf','license.pdf','Approved');"
psql_run "INSERT INTO \"TradieRates\" (\"TradieProfileId\",\"ServiceId\",\"HourlyRate\") VALUES ($PID,1,90.00);"
```

Verify before the demo (each must hold, otherwise the tradie will not be matched or listed):

```sh
psql_run "SELECT u.\"Email\", t.\"ServiceRadiusKm\", t.\"IsVerified\", t.\"IsAvailable\", t.\"Location\" IS NOT NULL AS has_location
          FROM \"TradieProfiles\" t JOIN \"AspNetUsers\" u ON u.\"Id\"=t.\"UserId\"
          WHERE u.\"Email\" IN ('tradie-verified@fixo.test','tradie-demo-2@fixo.test');"
# expect: 25 | t | t | t for both rows
```

Demo run: log HO in, post a Plumbing job at the Ponsonby address (service 1), open the tradie list, and both TR1 and TR2 should appear (each with their rate and "Online now" while their app is open: presence applies, see MT-03). Request one tradie to demo the offer, or both in turn after a withdraw (MT-04). The job address must be a real search result on a stack with a LINZ key; without one, post through the API with coordinates. The set is also reusable for MT-03 to MT-08, which need two online tradies near one homeowner. A tradie more than 25 km from the job must **not** appear; to demo that, move TR2 to e.g. Hamilton (-37.787, 175.279) and confirm it drops out.

## State each test needs

| Scenario | Required state |
|---|---|
| Credential queue | ≥ 1 Pending credential (`e2e-credentials.py --keep`) |
| Payment queue | ≥ 1 job in `PaymentReview` (v2: reached after homeowner approval) |
| Refund queue | Job cancelled after payment (legacy flow) or dispute resolved for homeowner |
| Disputes | ≥ 1 Open dispute |
| Payout queue | ≥ 1 `Pending` payout (complete a job; tradie needs bank details) |
| Payout batch | Pending payouts, then trigger `PayoutBatchJob` in `/hangfire` or wait for Monday 02:00 UTC |
| Blind reviews | Completed job with only one review submitted |
| Licence matching | Regulated service + tradie with and without an Approved matching credential |
| Offer lifecycle / withdraw | 1 homeowner with a `Requested` job, 2 verified **online** tradies (app open on each) |
| Sibling offer closure | 1 project job, 3 verified online tradies, 3 concurrent `QuoteRequest` offers |
| Presence | 1 verified tradie with `isAvailable=true` and the tradie app on a device; browse list open on the homeowner side |
| Incoming alert | Verified online tradie device; a second client (homeowner device or API) to create requests |
| Photos | Job with 3 photos; homeowner, offered tradie, unrelated tradie, staff |
| Cancellation fee (P4) | **Not built** (plan only, `docs/qa/1.md` §5); v2 cancels are still non-monetary. Do not test or file as bugs |
| P11 purge | Not built; nothing to test |

## CI

GitHub Actions (`.github/workflows/ci.yml`) builds and tests backend and mobile. For Playwright on CI install browsers (`npx playwright install --with-deps chromium`) and set `VITE_API_URL`. A production web build (`npm run build`) fails unless it is an `https` URL.

## Regression gate (design system)

Every PR runs, in CI, the same three checks you should run locally before pushing:

```sh
node docs/design/mobile/tools/build.mjs --check   # tokens, screens, WCAG contrast, stale outputs
cd mobile && dart format --set-exit-if-changed lib test integration_test
cd mobile && flutter analyze --fatal-infos && flutter test
```

Goldens live in `mobile/test/ui/goldens/`. Gallery baselines are Linux renders and are compared only on Linux; on macOS and Windows `gallery_goldens_test.dart` runs the render smoke check only. To refresh them, run the **Update goldens** workflow (Actions tab), download the `goldens` artifact into `mobile/test/ui/goldens/`, review the images by eye and commit. It uses the Flutter version pinned in `.github/workflows/goldens.yml`; keep that pin equal to the one in `ci.yml` (3.47.9). The test tolerates up to 1% differing pixels.

---

# Manual testing guide

For a human with phones, a browser and the stack. [QA.md](QA.md) is the release checklist by actor; this guide covers **setup, ground rules, and scripted cases** for the features automation can't prove: two-device races, presence, the full-screen alert, OS notifications, chat delivery and signed photos. Run it after any change to offers, matching, presence, notifications, chat, photos, tradie onboarding or Profile/Settings.

## 8. Before you start

**Pick the build.** Record the commit SHA (`git rev-parse --short HEAD`), `JobFlow:Version`, API URL, and device + OS in the run notes. v2 is the default path; v1 jobs only for the legacy checks in QA.md §6.

**Stack, credentials, and accounts**

1. **Unzip credentials:** extract `qa-credentials.zip` into `<repo-root>/qa-credentials/` (contains `.env`, `backend/firebase-service-account.json`, `backend/appsettings.Development.json`, `mobile/.env.json`, `mobile/android/app/google-services.json`, `mobile/ios/Runner/GoogleService-Info.plist`, `web/.env`, etc.).
2. **Start Docker + seed:**

```sh
# macOS / Linux:
./dev.sh qa --fresh                              # copies qa-credentials/, wipes volumes, starts Docker, waits for API/MailHog, seeds all
# Windows (PowerShell):
.\dev.ps1 qa -Fresh                              # omit -Fresh to keep existing DB data; add -Build or -Personas as needed
```

Or run the steps individually against an already-running stack:

```sh
docker compose up -d && docker compose ps        # api, db, redis, azurite healthy
bash scripts/seed-test-accounts.sh               # idempotent
python3 scripts/e2e-credentials.py --keep        # credential data for the admin queue
```

3. **Start the apps:**
   - **Android (1 or 2 emulators):** `./dev.sh android` / `./dev.sh android2` (Windows: `.\dev.ps1 android` / `.\dev.ps1 android2`, or `.\dev.ps1 android-attach` in a 2nd window). Start emulators first via Android Studio or `flutter emulators --launch <id>`.
   - **iOS (macOS only, 1 or 2 simulators):** `./dev.sh ios` / `./dev.sh ios2` (use `./dev.sh ios2-rebuild` after `.env.json` or native changes; press `R` for hot restart).
   - **Flutter Web (Chrome):** `./dev.sh web` (Windows: `.\dev.ps1 web`).
   - **Admin Web:** `http://localhost:3000` (running in Docker).

MailHog (OTP emails) and Hangfire (`/hangfire`, Superadmin) are the two dashboards you will use constantly. For a clean run, prefer **fresh persona accounts**: `python3 scripts/e2e-personas.py` writes a `manifest.json` of `qa+<runid>-<role>-<n>@fixo.test` accounts (real signup, MailHog OTP, staff-approved credentials), so no leftover offers, flags or blocks from earlier runs. Seeded accounts and passwords are in "Seed data and accounts" above.

**Devices you need**

| Label | What | Notes |
|---|---|---|
| **HO** | Homeowner app (simulator or phone) | `homeowner-a@fixo.test`, or `homeowner-demo@fixo.test` for the nearby-tradies demo |
| **TR1** | Tradie app, verified tradie | `tradie-verified@fixo.test`; needs bank details for payout cases |
| **TR2 / TR3** | Second and third verified tradies | TR2 is `tradie-demo-2@fixo.test` (see "Demo request set"); TR3 from the persona manifest; each on its own device or simulator |
| **ADMIN** | Web admin in a browser | Staff and Superadmin sessions in separate profiles |
| **API** | `curl` / Hangfire / DB | The "second client" when you lack a second device |

Two simultaneous iOS simulator builds share `mobile/build`: start the first, wait for "Xcode build done", then the second with a different device id. Physical Android devices reach the host API via LAN IP; the emulator uses `http://10.0.2.2:5000`. Set `AzureBlob:ExternalServiceUrl` so phones can read Azurite photo URLs.

**API helper** for the "second client" role:

```sh
API=http://localhost:5000/api
login() { curl -sf -X POST $API/auth/login -H 'Content-Type: application/json' \
  -d "{\"email\":\"$1\",\"password\":\"$2\"}" | python3 -c "import json,sys;print(json.load(sys.stdin)['token'])"; }
HT=$(login homeowner-a@fixo.test 'Test1234!')    # then: curl -H "Authorization: Bearer $HT" $API/...
```

Never paste tokens or passwords into bug reports.

## 9. Ground rules for every case

1. **Assert the state-change triple** on each transition: SignalR event received on the other device, a `JobStatusHistory` row with `ActorRole` (+ reason code), and the correct new status. A missing leg is a bug even when the UI looks right.
2. **Judge both sides.** Every offer-lifecycle case has a homeowner outcome and a tradie outcome; check both screens, not just the one you tapped.
3. **Wait for realtime, don't refresh.** Screens must update on their own within a few seconds. Pull-to-refresh or reopening the app to "fix" a stale screen is a finding (note whether the poll fallback eventually corrected it).
4. **Copy is part of the contract.** Error and notice text must be the friendly mapped copy (listed in MT-12), never "conflict", a raw status code or a JSON body.
5. **No invented data.** Missing values show as unavailable, never `0`, `$0.00`, a fake distance or a placeholder bank account (CLAUDE.md rule 7).
6. **Address privacy.** Until `Booked` the tradie sees suburb/city only; any earlier street address, phone or email is a `[BLOCKER]`.
7. **Reset between cases.** Cancel leftover jobs, or use a new job; stale `Pending` offers from the previous case will cause false 409s.
8. Severity and bug template: QA.md §0 and §11.

**Timing shortcuts (dev only).** Offers expire in ASAP 15–30 min / flexible 2–4 h, and presence lapses after the grace window (default **3 min**, setting `Presence.GraceMinutes`, valid 1–60). To avoid waiting: lower the grace by editing the `Presence.GraceMinutes` row in `PlatformSettings` (DB only, there is no admin UI for it yet); for accept-after-expiry, set the offer's `ExpiresAtUtc` into the past in the DB; to exercise the timeout path, trigger `OfferTimeoutJob` from `/hangfire` (Scheduled → Trigger now). Restore every setting you change.

## 10. Scripted cases

Format: **Setup → Steps → Expect**. `[ ]` boxes are for the run copy. Severity defaults to `[MAJOR]` unless noted.

### MT-01 Tradie onboarding and address lookup

*Setup:* new tradie account, fresh install or cleared data. Four steps: Your details, Primary trade, Verification, Payout details.

1. Step 1 shows **no latitude/longitude fields**. Type a street number and road name in the base-address field; ranked suggestions appear. Selecting one shows "Address selected"; Next is blocked until an address is selected.
2. Edit the selected address text. The selection state clears (re-select required).
3. Complete step 1, kill the app, reopen: the saved step data is restored.
4. Step 2: pick a primary trade and rate. Step 3: upload a credential (PDF or photo ≤ 10 MB; larger shows an error, not a crash). Step 4: payout details.
5. Server side: `GET /api/profile` shows coordinates derived by the server from the confirmed address (not sent by the client).
6. Trigger a failed save (airplane mode on Next): the step keeps your input and offers retry.

Expect: coordinates exist only after a confirmed address; regulated services require a licence; insurance earns a badge; address search rate limit engages on rapid typing (`429` handled quietly, no crash).

- [ ] address required/selected · [ ] lat/lng not editable · [ ] resume works · [ ] 10 MB limit · [ ] offline save recoverable

### MT-02 Profile and Settings navigation

*Setup:* one homeowner and one tradie account.

1. Tradie **Profile**: rows Personal details, Earnings, Rating, Services and rates, Credentials, Payments and receipts, Notifications. Each opens its **real destination** (Earnings → earnings, Rating → public profile, Services/Credentials → onboarding, Notifications → inbox), none is a dead tap or "coming soon".
2. Settings (gear on Profile): Region, Help Center, Terms, Sign out. Settings does **not** repeat Profile's items (no duplicates).
3. Region row with the API down shows "Unavailable offline", not a spinner forever.
4. Help Center is a known stub; confirm it shows a notice rather than crashing.
5. Sign out returns to login; relogin as the other role shows that role's Profile with no residue.

Expect: tokens-only UI, one gold action per screen, text scale 2.0 and 320 px width without clipped rows.

### MT-03 Tradie presence (online/offline truth)

*Setup:* TR1 `isAvailable=true`, app open and logged in. HO on a job's "choose tradie" list. Grace = 3 min (or lowered).

| # | Action | Expect |
|---|---|---|
| a | TR1 foregrounded | HO list shows TR1 with **"Online now"** (under 2 min) |
| b | Background TR1 for just over the grace window | After grace, TR1 **disappears** from HO's browse, choose-tradie and quick-match (hidden, not labelled "offline") |
| c | Bring TR1 to foreground | Heartbeat resumes; TR1 returns; label "Online now" |
| d | Force-close TR1, wait past grace | TR1 hidden; HO sees no stale "online" |
| e | Cold-start TR1 with `isAvailable=true` | Home shows the **server's** effective `online` value, not the cached toggle; if presence lapsed it shows the paused banner with a go-online action, never silently "online" |
| f | TR1 toggles availability off | Hidden immediately; going offline with active jobs shows the confirm sheet |
| g | TR1 **signs out** | `POST /api/profile/presence/offline`; device token removed; TR1 stops receiving offers and pushes on that phone |
| h | Race: on HO, tap **Request** on TR1 in the seconds after TR1 dropped off | `409 tradie_unreachable`; the card is removed and notice reads "That tradie just went offline — pick another." |
| i | Between grace and activity: tradie active a few minutes ago | Label reads "Active N min ago" (N ≥ 2) |
| j | ADMIN user detail for TR1 | "Online now: Yes/No (last seen …)" matches the device state; unknown last seen shows no made-up time |
| k | Profile unknown / no profile loaded on TR | Defaults to offline/unknown, never "online" |

- [ ] a–k verified · note grace used: ___

### MT-04 Direct request, withdraw and back-press

*Setup:* HO posts an hourly job (Flexible), picks TR1. TR1 app open.

1. HO taps **Request** → request-sent screen. TR1 receives the request (alert/list) with countdown from the **server** expiry.
2. HO presses the **system back button** (or taps **Withdraw request**): dialog "Withdraw this request?" with "Withdraw request". Confirm.
3. Expect HO: notice that the request was withdrawn; job stays `Requested`; returns to the tradie list. Expect TR1: the offer **clears from the screen and the alert** without refresh, and a background-state push clears too. TR1 does **not** keep counting down.
4. Check the DB/API: the offer is `Withdrawn`; the job is **not** cancelled. Cancelling the whole job is a separate action in job detail (step 5); withdraw never cancels the job.
5. Cancel the *job* from detail while a request is pending: the offer closes as `JobClosed`, TR1 is told "no longer available".
6. Confirm the Hangfire timeout for the withdrawn offer was removed.

Expect: no `Pending` offer remains after withdraw; the `Request` button is disabled on all cards while a request is pending, and on every card once the job leaves `Requested`.

### MT-05 Re-contact rules

*Setup:* HO, job `Requested`, TR1 and TR2 online.

| Case | Steps | Expect |
|---|---|---|
| Double tap | Tap **Request** on TR1 twice quickly | One offer; second call returns the same offer (200), no error toast |
| Second request while pending (hourly) | Request TR1, then try TR2 | `409 pending_request_exists`; friendly copy; existing request unaffected |
| Re-ask after withdraw | Withdraw TR1, request TR1 again | Allowed |
| Re-ask after timeout | Let TR1's offer time out (or trigger the job), request TR1 again | Allowed (new offer row) |
| Re-ask after decline | TR1 declines; try TR1 again | Blocked: `409 tradie_already_declined`, notice "This tradie already declined — pick another." |
| *Not built yet* | Choose-tradie card labels ("Asked — no response", "Declined") and a disabled button for declined tradies are in the plan but not in code | Don't file as bugs; today the block surfaces only on tap |
| Direct v2 timeout | Let a **direct** v2 offer time out | Offer closes and **both sides are told**; no automatic offer to another tradie and the job is **not** cancelled with `no_tradie_found` |
| Decline copy | TR1 declines | HO is told it was **declined** (not "Offer accepted"); same result via controller path |

### MT-06 Sibling offers and booked-elsewhere

*Setup:* HO posts a **project** job; sends quote requests to TR1, TR2, TR3 (cap is 3; a 4th gives `409`).

1. All three see the request. TR1 accepts/gets booked.
2. TR2 and TR3 screens clear within the SignalR delay and show "This request is no longer available" (superseded). Opening it from a stale notification does not crash.
3. A late **Accept** by TR2 returns `409 job_already_booked`, copy "Another tradie already took this job."; no state change.
4. Variant: HO cancels the job while three offers are pending → all three `JobClosed`, each tradie notified.
5. Variant: job expires while pending → siblings closed.
6. HO side: request-sent/choose screens leave "waiting" on `Booked` (route replaced with booked detail) and on `Cancelled`/`Expired` (cleared). The post-job form is reset after submit; a new post does not inherit the previous draft.

Triple check on the `Requested → Booked` transition: history row, event to both tradies, sibling offers closed in the same transaction.

### MT-07 Races and edge timing

*Setup:* two devices, one `Pending` offer. Tap at the same moment where noted.

- [ ] **Two accepts** (TR1 and TR2 on a project, or TR1 double-tap): exactly one `Booked`; the loser gets a typed `409`, not "may have expired".
- [ ] **Accept at/after expiry** (set `ExpiresAtUtc` in the past): `409 offer_expired`, copy "This offer has expired."; offer is cleared from the list.
- [ ] **Cancel while the other side acts**: no dangling `Pending` offer; no double history rows.
- [ ] **Offer no longer pending** (`offer_not_pending`): decline/accept on a handled offer shows "no longer available", not a generic error.
- [ ] **Device clock wrong** (set phone clock +10 min): countdown still tracks the **server** expiry (server-clock offset).
- [ ] **Reconnect**: toggle airplane mode on TR1 during a live offer; on reconnect the offer list is reconciled (fetched from `/api/offers/pending/mine`), no ghost offers, no missed ones.

### MT-08 Full-screen incoming request alert (device only)

*Setup:* TR1 online, notification permission granted. Create requests from HO (or API). The alert is a **card list**: header "1 request waiting" / "N requests waiting", cards ordered by earliest expiry with a `m:ss` countdown (red in the last minute), and a **Close** button. Cards carry **no Accept/Decline**: tapping a card opens the full request (lead screen), where the tradie accepts or declines. Run each row on the delivery states below; automation does not cover any of this.

| TR1 state | Expect |
|---|---|
| Foreground, on Home | Alert opens over the dock with title, suburb, urgency, rate snapshot, countdown, optional message; system alert sound loops about every 2 s with a heavy haptic pulse |
| Foreground, on another screen (chat, profile, job) | Alert still opens (listeners are app-root, not Home-only) |
| Backgrounded | High-importance heads-up from the `incoming_requests` channel (custom ring comes from the channel, not the app); tap opens the alert |
| Terminated | Push arrives; tap cold-starts into the alert; pending offers fetched on start |
| Screen locked | Heads-up notification, no screen takeover (Android) / time-sensitive banner (iOS); private content hidden per lock-screen settings |
| Silent mode / DND | The in-app alert sound follows the OS silent switch/volume; haptics and visuals still present; iOS time-sensitive may break through Focus if allowed |

More checks:
1. **Three concurrent requests:** header reads "3 requests waiting", earliest expiry first. One expires: list drops to 2. Open one and accept: the siblings clear via the lifecycle events (MT-06).
2. The list **auto-dismisses** when the queue empties. **Close** leaves the offers pending and reachable from the tradie home/leads list.
3. Accept/Decline (on the lead screen) failures map to the typed copy (MT-12), no toast spam.
4. **Sound stops** on every exit: open a card, Close, accept, decline, expiry of the last offer. Nothing keeps ringing in the background after the screen closes.
5. **Permissions:** Android 13+ `POST_NOTIFICATIONS` denied → in-app `THNotice` fallback; Android 14+ → no full-screen-intent special access listed for the app; iOS time-sensitive denied → normal banner.
6. Offers are **no longer a toast** (toast stays for non-offer events).
7. Text scale 2.0 and 320 px width: cards and Close are not clipped.

Matrix to cover: Android 13, Android 14+, iOS current, plus one low-end Android.

### MT-09 OS notifications and channels

*Setup:* TR1 and HO on real devices; trigger chat, offer and job-status events.

1. **Foreground:** an OS heads-up notification appears (not only an in-app toast) for chat, offer and job updates; iOS foreground presentation options are set.
2. **Channels (Android settings → app → notifications):** `incoming_requests` (heads-up/sound), `chat` (Messages), `job_updates` exist with the right names/importance. Disabling one falls back to `THNotice` in-app.
3. **Tap routing:** each notification opens the right screen (offer → alert; chat → that job's chat; status → job detail), from foreground, background and terminated.
4. **Inbox:** every notification also lands in the in-app inbox (Profile → Notifications) once.
5. **Logout:** sign out on a shared device, then trigger events for the previous user: **no** notification arrives for them on that device.
6. Titles say **TradieHunter**; no `Fixo` in any push title or channel label.

### MT-10 Chat reliability

*Setup:* a `Booked` job with HO and TR1 chatting. Chat unlocks at `Booked`; before that it must be locked.

- [ ] **Kill the recipient's app/connection** mid-conversation, then send from the other side: recipient still gets a **push** (presence no longer sticks "online" after disconnect).
- [ ] **Burst of 5 messages** while the recipient is backgrounded: one **collapsed** notification per job showing the newest/count, not 1 push then silence.
- [ ] **Recipient on another screen** (not in chat): unread badge and messages-list preview update in realtime.
- [ ] **Two devices or tabs** for one user: leaving chat on one does not flip the user offline for the other.
- [ ] **Airplane mode send:** message shows a pending then "Not sent — tap to retry" state; retry succeeds once, **no duplicate** after reconnect; sent only counts on server ack.
- [ ] **Background/foreground** the app while chatting: group re-joins and reconciles; no missing or duplicated rows.
- [ ] Alternate 10 messages A/B with the recipient foreground, background and killed in turn. No message missing, no duplicate, order stable.
- [ ] Quick replies, avatar/preview/time/unread on the list; blocked user cannot message.

Tooling: the `chat` flow (`run.py chat`) automates the reconnect/reconcile half on a simulator; the push and permission halves stay manual.

### MT-11 Job photos (signed URLs)

*Setup:* HO posts a job with 3 photos (max 5 × 10 MB). Offer to TR1; TR3 has no relation to the job; ADMIN web logged in.

| Viewer | Expect |
|---|---|
| HO (owner) | All 3 photos load on job detail |
| TR1 with a `Pending` offer | Photos load on the **alert/lead** and detail |
| Matched tradie after `Booked` | Photos load |
| Tradie eligible for the open board | Photos load on board detail per board rules |
| TR3 unrelated, other homeowner, anonymous | **Empty photo list** (no placeholder, no broken image, no URL) |
| ADMIN web job detail | Photos load in `<img>`; broken ones show an error fallback |

Also: URLs are **absolute and signed** (read-only, single blob, ~30 min TTL). Wait out the TTL (or edit the clock): the app refetches once and retries on 403, then shows a retry affordance, never an endless spinner. Upload response URLs are signed too. Credential, receipt and dispute evidence stay private (no anonymous read). Android blocks cleartext, so staging/production blob hosts must be HTTPS. Exact address masking is unchanged by photos.

### MT-12 Error contract and copy

Trigger each code once and confirm a friendly message, the right follow-up action, and the same `{ code, message }` shape from the API (not `{ error }`).

| Code | How to trigger | Copy / action |
|---|---|---|
| `job_not_requestable` | Request a tradie on a job that is `Booked`/cancelled | "This job is no longer open." |
| `pending_request_exists` | Second hourly request | Friendly "already have a pending request" copy |
| `tradie_already_declined` | Re-ask a tradie who declined | "This tradie already declined — pick another." |
| `tradie_unreachable` | Request a tradie who just dropped off | "That tradie just went offline — pick another." |
| `offer_expired` | Accept after expiry | "This offer has expired." |
| `offer_not_pending` | Act on an already-handled offer | "no longer available"; list reconciled |
| `job_already_booked` | Accept a sibling after booking | Tradie: "Another tradie already took this job."; homeowner: "This job is already booked." |

Any generic "conflict" toast, a raw JSON body, or a mismatched action is a finding.

### MT-13 Admin web: users, flags, presence

*Setup:* ADMIN Staff and Superadmin sessions.

1. User detail shows profile details, reviews, eligibility, online/last seen for tradies (see MT-03j) and account flags.
2. **Warn**, **Suspend**, **Resolve flags** work and are audited (actor, old → new); the user is told. RBAC: Staff vs Superadmin permissions as in QA.md §5.
3. **Deactivate/reactivate** requires and stores a note/reason; a deactivated account is excluded from **matching, quick match, board notify and direct request**, and cannot log in.
4. Chat transcript (left) and activity timeline (right) render on job detail; progress stepper is not wrapped in a nested card.
5. Navigation: no gold nav marker, no manual refresh button, logout in the top bar. Table layouts hold at narrow widths (`web/e2e/checks/responsive.spec.ts` covers the basics).
6. Logo mark shows in the collapsed sidebar rail; tab and sidebar say **TradieHunter**.

### MT-14 Regression sweep (when the cases above are green)

Run the 15-minute smoke in QA.md §10, then, with the same devices still logged in, the parallel two-device checks in QA.md §7. At the end: `docker compose ps` clean, no error spam in `docker compose logs api`, Hangfire jobs succeeded, no orphaned `Pending` offers (a count of `JobOffers` with `Response = 'Pending'` is explainable by live jobs only).

## 11. Device and environment matrix

| Dimension | Minimum for a release pass |
|---|---|
| iOS | Current iOS on a **physical** iPhone (push, time-sensitive, lock screen) + one simulator for two-device runs |
| Android | One Android 13 and one Android 14+ physical device (notification permission paths); one low-end device for performance |
| Network | Wi-Fi, mobile data, airplane-mode toggle, captive/slow link |
| App state | Foreground, background, terminated, locked screen |
| Display | Light + dark, text scale 2.0, 320 px width, safe areas/keyboard |
| Time | NZST and NZDT boundary for any schedule/timestamp case; UTC on the wire |
| Browsers (admin) | Latest Chrome + one other; mobile viewport check |

Simulators **cannot** prove: real push delivery, sound/DND behaviour, camera upload, or background/killed delivery. Those cases (MT-08, MT-09, MT-10 push rows) must run on hardware before sign-off.

## 12. Troubleshooting a manual run

| Symptom | Likely cause | Fix |
|---|---|---|
| OTP never arrives | MailHog/SMTP down | `docker compose ps`; open MailHog; resend |
| Tradie never gets requests | Not **effectively** online (grace lapsed) or `isAvailable=false` | Foreground the app, wait a heartbeat; check MT-03; see `Presence.GraceMinutes` |
| Photos 404/blank on phone | `AzureBlob:ExternalServiceUrl` not reachable from device | Point it at a host/IP the phone can reach; HTTPS in staging |
| 409 on every request | Leftover `Pending` offer or job not `Requested` | Withdraw/cancel leftovers; use a fresh job or persona accounts |
| No sound or heads-up | Notification permission or channel disabled; DND | Check OS settings per MT-08/09; expect heads-up fallback |
| Second simulator build fails | Shared `mobile/build` | Wait for the first "Xcode build done", use a different device id |
| Push works on one device only | Stale/missing FCM token after logout/login | Relogin on both; confirm token registered; check logout unregisters |
| Admin web auth loops | Expired `e2e/.auth/staff.json` or cookie | Delete the file, relogin |
| Countdown off by minutes | Device clock skew | Should self-correct from server offset; if not, it's a bug (MT-07) |

## 13. Reporting and sign-off

File bugs with the template in QA.md §11 (`TH-QA-###`, severity, commit SHA, device + OS, JobFlow version, roles used, steps, expected/actual including status codes and whether the SignalR event and history row were seen, and evidence). Record the run in the QA.md sign-off table, adding: build/commit, which MT cases ran, which were **skipped and why** (for example no physical Android 14 device), and the grace/expiry/settings values you changed and restored.

A manual pass is **not** a substitute for the regression gate above: run the design and unit gates first, then this guide, then QA.md.
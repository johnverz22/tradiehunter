# TradieHunter — Operations

Runbooks for email delivery and Firebase/Google sign-in. Secrets never go in the repo: `.env`, `appsettings.Development.json` and `backend/firebase-service-account.json` stay gitignored.

## 1. Email

### What the code does
| Concern | Behaviour |
|---|---|
| Rendering | RazorLight compiles embedded `.cshtml` templates (`backend/Email/Templates/`, one layout + 4 partials, 8 email types) to HTML, with a plain-text twin composed from the same model |
| Transport | MailKit SMTP, TLS from config, `multipart/alternative` with the text part first |
| Staff code | Staff cannot sign in to the web admin without email delivery; the code is sent even with `OtpOnly`. Each staff address, including the seeded Superadmin, must be a real mailbox |
| Senders | OTP, staff code and staff invite → `security@` (no Reply-To); payment/refund → `billing@`; everything else → `hello@` (Reply-To `support@`). One domain |
| Feature flag | `EmailSender:UseTemplates` (false in base config, true in dev canary); remove after the production flip |
| Sandbox | `EmailSender:SandboxMode=true` prefixes subjects with `[SANDBOX]` |
| Bounces | Permanent (5xx) failures set `ApplicationUser.EmailBouncedAtUtc` and later sends are skipped; `EmailBounceReportJob` logs bounces + per-template counters Mondays 06:00 UTC |
| Preview | Staff-only `GET /api/admin/email-preview/{template}` (`?frontend=true` CTA variant, `?text=true` plain-text twin) |
| Deep links | CTAs are built from `Brand:FrontendBaseUrl`; empty (default) omits every CTA |
| Formatting | Deadlines in Pacific/Auckland via `NzTime`; money via invariant `Money.Format` |
| Invite tokens | 24 h lifetime, matching the email copy |

### Configuration (`EmailSender` section)
| Key | Dev | Production |
|---|---|---|
| `Host` / `Port` | `mailhog` / `1025` | relay host |
| `Username` / `Password` | empty | relay credentials |
| `TlsMode` | `None` (set by compose; MailHog is plain SMTP) | `StartTls` (also the default when unset) |
| `SandboxMode` | `true` | `false` |
| `UseTemplates` | `true` | `true` after the client matrix passes |
| `OtpOnly` | `false` | `true` for the soft trial — only `SendOtpAsync` and the staff sign-in code reach the relay; all other sends are logged and dropped (`OtpOnlyEmailSender`). User-facing comms are in-app + push. Flip to `false` to restore full email without a redeploy |
| `MailDomain`, `BounceAddress` | `tradiehunter.com`, `bounces@…` | authenticated domain; relay Return-Path |
| `Brand:EmailLogoUrl` | `http://localhost:5000/email-assets/th-mark.png` (compose) | empty → `cid:th-mark` attachment. Dev uses the URL form because MailHog cannot parse the nested `multipart/related` that CID images require — its HTML preview only works without it |

### Going live (open items)
1. Choose a relay. Recommendation: Amazon SES `ap-southeast-2` (no NZ region) or Postmark. The code is provider-agnostic SMTP.
2. DNS: SPF including the relay, 2048-bit DKIM, DMARC at `p=none` for two weeks (watch `rua=`), then `p=quarantine`; Return-Path set to the bounce address.
3. ~~Host the header logo on the CDN~~ — no longer needed: the v2 header renders a text wordmark (Lexend, white + hero-gold accent). `Brand:EmailLogoUrl` is deprecated.
4. Set `Brand:FrontendBaseUrl` once deep links resolve; supply the registered office in `Brand:PostalAddress`.
5. Manual client matrix before the flip: Gmail (web/iOS/Android), Outlook 2016 + web, Apple Mail (light/dark), Yahoo.
6. Confirm the sending domain (`tradiehunter.com` vs `.co.nz` in older config samples).

### Tests
`dotnet test backend/FixoApi.Tests` runs renderer tests for all 8 templates, copy invariants (subjects, currency, NZT deadlines, text twin, preheaders) and golden snapshots under `Goldens/email/` (regenerate with the `UPDATE_` env var documented in the test). Metrics are in-memory counters (`IEmailMetrics`); expose them via a `/metrics` endpoint when infra adds one.

## 2. Firebase and Google sign-in

Project `fixo-dev-75df4`; Flutter package `fixo`; Android/iOS bundle ID `com.tradiehunter.app`.

1. **Firebase / Google Cloud:** enable Identity Toolkit API and Cloud Messaging API (V1); OAuth consent screen (External, scopes `email profile openid`, test users).
2. **Mobile apps:** register Android (with debug SHA-1) and iOS apps **in Firebase**, not manual Cloud Console clients. Manually created Android/iOS OAuth clients cause `ApiException: 10`; delete them and keep the Firebase-managed one.
3. **Web OAuth client** (manual): used by `POST /api/auth/google` to validate the `idToken` audience; authorised JS origin `http://localhost:3000`, redirect `http://localhost:5000/signin-google` for dev.
4. **Service account:** generate a private key, save as `backend/firebase-service-account.json` (container path `/app/...`), never commit; set `FIREBASE_PROJECT_ID` and `GOOGLE_APPLICATION_CREDENTIALS`.
5. **FlutterFire:** `flutterfire configure --project=fixo-dev` generates `firebase_options.dart`, `google-services.json`, `GoogleService-Info.plist`.
6. **iOS push:** Xcode → Signing & Capabilities → Push Notifications + Background Modes (Remote notifications); real-device push needs an APNs `.p8` key uploaded to Firebase (paid Apple Developer Program). Android works without it.
7. **Verify:** `POST /api/auth/google` with a real `idToken` → 200 + JWT; Flutter Google login stores the token and registers an FCM token (`POST /api/profile/device-token`); a Firebase test message reaches a backgrounded Android device.

Google login failures: `503 google_not_configured` = the API container has no `GOOGLE_CLIENT_ID` (set it in the root `.env`; compose maps it to `Authentication__Google__ClientId`); `401 invalid_google_token` = the token audience differs from that client ID (mobile `GOOGLE_CLIENT_ID` must be the same web client). A Google account that quit at role select resumes it on the next Google login (fresh `registrationToken`). Password login on a Google-only account returns `401 use_google_sign_in`.

Checks worth re-confirming in code (the old guide listed them as to-do while the features ship): `GoogleSignIn` uses the web `serverClientId`; iOS `Info.plist` has the `REVERSED_CLIENT_ID` URL scheme; Google token validation sets the audience, requires `EmailVerified` and rejects inactive users.

## 3. Mobile release builds

- **Android signing:** copy `mobile/android/key.properties.example` to `key.properties` and fill it in (both it and the keystore are git-ignored; back them up off the machine). A release build fails without it. Debug and profile builds need nothing.
- **API address:** `API_BASE_URL` must be `https` or the release app stops at startup. Cleartext http works in debug and profile builds only.
- **After the first signed build:** add the release SHA-1 and SHA-256 (and the Play app-signing ones, if Play signs) to the Android app in Firebase, download `google-services.json` again, and remove or restrict registrations for old app IDs. Check that mobile `GOOGLE_CLIENT_ID` equals the API's.
- **Verify:** `apksigner verify --print-certs build/app/outputs/flutter-apk/app-release.apk` shows the release key. R8 is on, so smoke-test push, local notifications, Google sign-in and uploads on a release build.
- **iOS push:** Debug and Profile use the APNs `development` environment, Release uses `production` (`APS_ENVIRONMENT` in the Xcode project). Test push on a TestFlight build.
- **Obfuscation and symbols:** build releases from `mobile/` with `--obfuscate --split-debug-info=build/symbols/<version>` added to `flutter build appbundle` or `flutter build ipa`. Keep that folder off the build machine, one per released version: without it `flutter symbolize -i <trace> -d <symbols file>` cannot read a crash report.
- **Screen protection:** payment and credential screens block screenshots on Android and blur the iOS app-switcher preview in release builds. To check it in a debug build, add `--dart-define=FIXO_SECURE_SCREENS=true`.
- **Stored login after plugin upgrade:** `flutter_secure_storage` 11 cannot read values written by version 9, so a device going straight from a v9 build signs in again.
- **CI security checks:** `.github/workflows/security.yml` runs gitleaks, NuGet, npm, OSV and CodeQL on every push, pull request and weekly. CodeQL findings appear under the repository's Security tab and do not fail the job.
- **Branch protection (owner):** in GitHub, protect `main` against force pushes and deletion. Requiring the checks above also means merging through pull requests.
- **Firebase keys (owner):** in Google Cloud, restrict the Android API key to the package name and release SHA-1, and the iOS key to the bundle ID.
- **Full-screen intent:** the app does not request `USE_FULL_SCREEN_INTENT`, so there is no Play declaration for it. A background full-screen alert would need a data-only push shown by a local notification, plus the permission and the declaration.

## Data retention

`DataRetentionJob` runs daily (15:00 UTC) and is a **dry run by default**: it only logs how much it would delete.

1. Read the `DataRetention dry run` log line and check the numbers look right.
2. Take a database backup. Deletion can't be undone.
3. Set `DATA_RETENTION_ENABLED=true` (`DataRetention__Enabled`) and restart the API.

This can wait after launch, but turn it on before any push token is 270 days old, or any chat message or job photo is 24 months old.

Each run removes at most `BatchSize` (500) of each kind, so a backlog clears over several days. Each real purge is written to the audit log (`retention.purge`). On the 1st of each month staff are alerted about inactive accounts; the full list is in the audit entry `retention.inactive_review`.

## Account closure requests

For email requests to close an account or delete personal information. Reply **within 20 working days** (Privacy Policy, Privacy Act 2020).

1. Check the request came from the address on the account. If in doubt, confirm identity before doing anything.
2. Check for open jobs, payments, fees owed, refunds, payouts and disputes. Tell the person what must be settled first.
3. In the web admin, open the user and **deactivate** the account with a note giving the request date. This blocks sign-in and ends sessions. It also sends the "account suspended" email, so tell the person to expect it.
4. Deactivating does **not** delete or anonymise anything, and there is no admin action that does. Pass the deletion to the system owner to do by hand.
5. Keep what the law requires (financial records for at least 7 years) and what is needed for claims and safety.
6. Reply saying what was closed, what was deleted and what is kept, and why.

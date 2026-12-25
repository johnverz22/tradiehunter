# 16 — Implementation tasks: community verification (P14)

> **Source:** [SPECS §16](../SPECS.md#16-community-verification-p14-built) · **Prepared:** 2026-12-22
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (say why).
> Code identifiers stay `Fixo`. Update SPECS / MILESTONES (skill `docs-sync`) when behaviour lands.
> **Rules for every task:** time is UTC, every status change goes through `IJobStatusService`, enums stored as strings, backend `dotnet` runs in the `api` container, mobile and web use design tokens only. With `Verification.AdminEnabled = true` the app must behave as it did before P14.

## Phase 0 — decisions
- [x] D0.1 Owner decisions recorded (SPECS §16, P14-D1 to D14; MVP §7)
- [~] D0.2 Legal review of the homeowner-check wording, labels, landing copy and Terms of Service (blocks launch, not the build). Wording pass done 2026-12-25: all `mark.review` placeholders resolved in `landing/terms` + `landing/privacy`, ToS now covers Direct payment mode, the cancellation-fee formula and the homeowner check; app copy no longer claims tradies are "verified"/"licence-checked"; draft banners kept pending owner/lawyer verification. Still to confirm: NZ$500 liability cap, 24-month inactivity period, dropping NZBN/registered-office/postal-address details (add when known).

## Phase 1 — settings
Done when: staff can change the three keys, changes are audited, and nothing else behaves differently yet.
Written 2026-12-22; build and tests are run by the owner. The Settings card says the values change nothing yet: remove that banner when Phase 2 lands.
- [x] S1.1 Settings reader for `Verification.AdminEnabled`, `DisputeWindowDays`, `CheckReminderHours` on `PlatformSettings`, with defaults and a safe fallback
- [x] S1.2 `GET`/`PUT /api/admin/settings/verification` (Staff, Superadmin), range checks, audited `settings.verification.update`
- [x] S1.3 Web: Settings > Verification card (follow `PaymentSettingsCard` and its schema test)
- [x] S1.4 Expose the on/off value to signed-in clients through a config endpoint; mobile reads it

## Phase 2 — declared credentials and eligibility
Done when: with the setting off, a new tradie with declared details can be matched without staff.
- [x] E2.1 Migration: `TradieProfile.VerificationSource` (existing verified rows `Staff`), `CredentialStatus.Declared`, optional file key
- [x] E2.2 One shared rule for "which credential statuses count", used by `TradieEligibility`, `LicenceRules`, `InsuranceRules`, `MatchingService`, `AvailableJobsService`, `QuoteService`, `BoardJobNotifyJob`, `TradieReadiness`, `AdminService`
- [x] E2.3 Auto-approve identity at registration (`AuthController`, both paths, and `ProfileService`)
- [x] E2.4 Idempotent backfill: approve unverified tradies (not rejected ones) and convert complete pending uploads to `Declared`. Run on switch-off **and** at startup while off, because the setting starts off and is never "switched" on first deploy
- [x] E2.5 Declare licence (board, number, expiry required), insurance (expiry) and required certificates without a file
- [x] E2.6 `LicenceExpiryJob` covers `Declared`; `HasInsurance` recalculation counts it
- [x] E2.7 Switching on: `Declared` and `Auto` items enter the staff queues, oldest first, and keep counting until reviewed
- [x] E2.8 Tests: eligibility both ways, switching both ways, backfill run twice, rejected stays rejected, declared licence expiry

Written without a build: run `dotnet build`, `dotnet test` and apply the migration before relying on it. Do not release until Phase 3 (homeowner check) and M7.2 (labels) are in: with the setting off, auto-approved tradies still show as "Verified".

## Phase 3 — homeowner check
Done when: a licensed job cannot start until the homeowner confirms, and a rejection closes it cleanly.
- [x] C3.1 Migration: `job_credential_checks` (job unique)
- [x] C3.2 `GET`/`POST /api/jobs/{id}/credential-check`; register links per licence board; `credentialCheck` on job detail
- [x] C3.3 Block `check-in` and `start` with `409 credential_check_required` (licensed service, flow v2, setting off)
- [x] C3.4 Reject: `Booked → Cancelled`, reason `credential_not_verified`, no cancellation fee in both payment modes, no strike or counter, report created, tradie told
- [x] C3.5 Notifications and reminder job every `CheckReminderHours`; add to `NotificationPolicy`
- [x] C3.6 Tests: block and release, unlicensed job not blocked, reject in Platform and Direct, v1 job unaffected, non-owner refused

Written without a build (no NuGet access): run `dotnet build`, `dotnet test`, apply `20261224000000_P14CredentialChecks` and check `dotnet ef migrations has-pending-model-changes`, since the model snapshot was edited by hand. **Do not release before M7.3 and M7.4:** the app has no confirm screen yet, so licensed jobs cannot be started from it. Flows and smoke scripts that start a licensed v2 job now need a confirm first, or staff verification on (X8.2).

## Phase 4 — feedback and reports
Done when: every report reaches staff once and is listed on the tradie's profile.
- [x] R4.1 Migration: `tradie_reports` (job unique). Landed with C3.1 because reject creates a report
- [x] R4.2 `POST /api/jobs/{id}/completion-feedback`; report only for a written concern, or "No" with declared insurance
- [x] R4.3 Staff alert (bell and email; done for rejected checks); `GET /api/admin/users/{id}/reports`; mark reviewed
- [x] R4.4 Tests: one per job, only the booking homeowner, "No" without declared insurance makes no report

Phase 4 written without a build: run `dotnet build` and `dotnet test`. No migration. Feedback is offered on flow v2 `Completed` jobs while the setting is off. "Listed on the profile" is API only until A6.1.

## Phase 5 — warnings and disputes
Done when: a warned tradie can dispute in the app and staff can decide it.
- [x] W5.1 Migration: `user_warnings`
- [x] W5.2 Extend the warn action: create the row (optionally from a report), set the deadline, send in-app and push besides email
- [x] W5.3 `GET /api/tradie/warnings`, `POST …/{id}/dispute` (once, before the deadline, private attachments with the existing evidence limits), staff alert
- [x] W5.4 `POST /api/admin/warnings/{id}/decide` (uphold or withdraw with note); withdrawing lowers the `Manual` flag counter
- [x] W5.5 Tests: deadline edges, second dispute refused, another user's warning refused, counter after withdraw

Written without a build: run `dotnet build`, `dotnet test`, apply `20261225000000_P14UserWarnings` and check `dotnet ef migrations has-pending-model-changes` (snapshot edited by hand). Warnings are created only while the setting is off.

## Phase 6 — admin web
- [x] A6.1 User page: reports list with "no action" and "warn" actions, warnings with dispute and decision
- [x] A6.2 Hide credential and application queues while off unless they hold open items
- [x] A6.3 Labels for Auto and Declared on user and application pages
- [x] A6.4 Vitest cases for the settings card, report actions and dispute decision

The TypeScript type-check passes; Vitest and the design checks have not been run.

## Phase 7 — mobile
- [x] M7.1 Tradie onboarding: declare licence, insurance and certificates; upload optional
- [x] M7.2 Labels: "Not yet checked" and "(self-declared)" wherever "Verified" or "Insured" shows
- [x] M7.3 Homeowner check card and screen on the booked job: confirm, reject with reason, register link
- [x] M7.4 Tradie booked job: waiting state and clear message when start is blocked
- [x] M7.5 Homeowner completion feedback (insurance answer and concern)
- [x] M7.6 Tradie warnings list and dispute form
- [x] M7.7 Widget tests; light and dark, 320 px, text scale 2.0

M7.3 and M7.4 written without Flutter: run `dart format`, `flutter analyze` and `flutter test`, then check both screens in light and dark at 320 px and text scale 2.0 (M7.7).

M7.1, M7.2, M7.5 and M7.6 written without a build. M7.7: widget tests are written (`p14_*_test.dart`, with `p14_warnings_test.dart` covering M7.6); it stays open until they run and pass.

## Phase 8 — copy, end-to-end and close
- [x] X8.1 Landing page and user manuals: remove "licence-checked" and admin-verification claims while off
- [x] X8.2 E2E: flows that rely on staff verification (`tradie_verification`, `eligibility_gates`, `signup_tradie`) set the flag on; new flows for confirm, reject and dispute
- [x] X8.3 `QA.md` cases; SPECS §2, §3, §8, §9, §12 updated to match; MILESTONES entry
- [x] X8.4 `dart format`, `flutter analyze`, `flutter test`, `dotnet build`, `dotnet test`, web tests and design checks pass

X8.1 also changed the Terms draft, which needs the D0.2 legal review.
X8.4 and M7.7: owner test run of 570816f (dotnet 696, Flutter 766, web 60, analyze and design checks clean).
X8.2 flows (`credential_confirm`, `credential_reject`, `warning_dispute`) passed on iOS simulators + admin web (run 2026-12-23).

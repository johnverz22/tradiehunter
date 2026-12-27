# TradieHunter — Milestones

> One table of what shipped, what is verified, and what is open. Dates come from the original spec files. "Verified" means the source docs record test or device evidence; **this consolidation could not run any code**, so statuses are the repository's own claims as of 2026-11-16.

## Delivered

| Version | Date | Theme | Status |
|---|---|---|---|
| **v1.1** (M0–M5) | Sep 2026 | Scaffold, auth + profiles, job posting + matching, chat + job status, reviews + scheduling, admin + beta | ✅ Done, then superseded by v1.2 domain model |
| **v1.2** (P0–P9) | 28–29 Sep | Manual-payment domain model | ✅ P0–P8 done · P9 mostly done (see open items) |
| **v1.3** (P10–P11) | 1 Oct | Client-questionnaire gaps, payouts, rebrand, compliance | ✅ P10 done · 🟡 P11 partly built (see open items) |
| **v1.4** | 26 Oct | Rebrand to TradieHunter + functional/UI audit (18 findings) | ✅ Implemented |
| **v1.5** | 27–29 Oct | Mobile UI trust, clarity, field usability (26 screen groups, 21 tasks) | ✅ Implemented · device-level acceptance partly open |
| **v1.6** | 29 Oct – 10 Nov | Hierarchy, status clarity, touch targets, iPad; hard-coded value remediation; design system v1.7 | ✅ 26/26 tasks done |
| **v1.7** (P12) | 16 Nov | Job-flow revision: flexible timing, pay-at-completion, price adjustments, tradie browse, projects | 🟡 Code-complete on `dev`; CI verification pending; flag default off |
| **Design v2** | 26 Nov | Mobile design system rebrand: Trust Navy + Gold (Lexend + Source Sans 3). v1.7 archived; v2 AST, tokens, 30 screen stubs and widget library installed at `docs/design/`. Phases 1–6 complete and merged to `main` (2026-11-26): `lib/views`, `lib/widgets`, `lib/theme`, `UI_V2` flags, and v1 fonts deleted; `flutter analyze --fatal-infos` clean, 559/559 unit/widget tests pass, `build.mjs --check` passes. | 🟢 Complete (merged 2026-11-26) |
| **QA P0** | 28 Nov | Correctness fixes from QA plan (`docs/qa/1.md`): §7a Direct-offer timeout guard, §7b decline-notification broadcast (HO + tradie), §7d offer-expiry check before accept, §2C unified `ApiError` error contract, §4 signed photo URLs (30-min SAS, `Photos:SasTtlMinutes`), §7f cancel-request copy. Backend: 225/225 tests pass. Mobile: `flutter analyze` clean. | 🟢 Complete (2026-11-28) |
| **QA P1** | 28 Nov | Offer lifecycle & re-contact policy (`docs/qa/1.md` §2A–2E): `WithdrawOfferAsync` + `POST /offers/{id}/withdraw`, atomic `AcceptOfferAsync`, orphan/sibling offer closing (`Superseded`/`JobClosed`) via `IJobStatusService`, filtered unique index (`Response = 'Pending'`), idempotent re-ask & `tradie_already_declined` block, mobile withdraw/back-press/live-status/error-code handling. Backend: 235/235 tests pass. Mobile: `flutter analyze` clean, 57/57 targeted P1/offer tests pass. | 🟢 Complete (2026-11-28) |
| **QA P2** | 28 Nov | Tradie incoming-request alert & foreground notifications (`docs/qa/1.md` §3, §6 notifications): `GET /api/offers/pending/mine`, app-scoped `IncomingOfferCoordinator` (hub events + fetch on start/resume/reconnect, server-clock-corrected countdown), full-screen `/tradie/incoming` alert with pager and looping alert cue, offer pushes on the `incoming_requests` channel (Android heads-up, iOS time-sensitive), `flutter_local_notifications` for foreground OS notifications with in-app fallback. | 🟡 Code complete, device matrix pending |
| **QA P3** | 28 Nov | Tradie presence & chat reliability (`docs/qa/1.md` §1, §6 chat): `ITradiePresenceService` (Redis `presence:tradie:{userId}` + `LastSeenAtUtc` migration + `Presence.GraceMinutes`), `JobHub.Heartbeat()`, matching/offer/board-notify filtering, `POST /api/profile/presence/offline` + `DELETE /api/profile/device-token` on logout, `ChatHub` connection-scoped sorted-set presence + `PingChat` + `SendMessage` ack, `ChatMessageReceived` user-level unread event, per-job FCM `collapseKey`/`apns-collapse-id`, mobile heartbeat/lifecycle/presence UI, web admin online status. Backend: 251/251 tests pass; web `tsc` clean. | 🟢 Complete (2026-11-28) |
| **P13** | 15 Dec | Direct payment mode: tradie-verified receipts, weekly fee statements, free-period flag | 🚧 Partly built: settings, job stamping and fee amounts, receipts and the fee ledger ([SPECS §15](SPECS.md#15-direct-payment-mode-p13-partly-built)); backend and mobile tests pass in CI (`c256ebd`); migrations on a database and QA §7a still to be run |
| **P14** | 23 Dec | Community verification: declared credentials, homeowner check, reports, warnings and disputes | 🟡 Built and tested; legal review and new e2e flows pending ([SPECS §16](SPECS.md#16-community-verification-p14-built), [tasks](todos/16_community_verification_tasks.md)) |

### v1.1 — original milestones (history)
M0 Docker + scaffolds · M1 auth + profiles · M2 job posting + matching · M3 chat + job status · M4 reviews + scheduling · M5 admin + closed beta. The beta plan and E2E happy path were superseded by the QA guide ([QA.md](QA.md)).

### v1.2 — phases P0–P9
| Phase | Delivered |
|---|---|
| P0 | Config extensions, roles + policies, 10-state `JobStatus`, `ReasonCode`, history, central `IJobStatusService`, job field expansion, data migration |
| P1 | Email OTP, Google login, staff invites, tradie onboarding endpoints + mobile wizard, admin credential queue |
| P2 | Service search, rate snapshot, reference codes, revised job request |
| P3 | `JobOffer`, ranking, sequential offers, Hangfire timeout, broadened stage, no-tradie-found terminal path, offer SignalR events |
| P4 | `Payment`, `IPaymentProvider`/`ManualReceiptProvider`, receipt hash, staff review queue, expiry job |
| P5 | Address privacy, check-in/out, reminders, auto-complete, reviews, chat lock until Booked |
| P6 | Cancellation flows, refund suggestion + admin processing queue |
| P7 | Disputes + evidence, no-show reporting, account flags + thresholds, admin dispute/flag UI |
| P8 | Audit log, report/block, private blob + SAS, email fallback for push, expiry service |
| P9 | Auth/security hardening (15 items) |

### v1.3 — phases P10–P11
P10 delivered: commission + payouts + batches, bank details, service catalogue + licence-gated matching, insurance badge, availability toggle, blind reviews, low-rating flag, edit lockout, photo limits, payment SLA indicators, support hours, brand config, rebrand. P11 (retention config, purge jobs, anonymisation) is **specified only**.

### v1.4 — rebrand + audit
Rebrand of user-facing surfaces, platform metadata and backend brand config; 9 functional, 2 test-infrastructure, 4 branding and 3 UI findings fixed. Code identifiers deliberately kept (see [README](README.md#naming-tradiehunter-vs-fixo)).

### v1.5 — mobile UI overhaul
Geometry/typography contract, 4-stage homeowner progress mapped from server states, truthful trust and money presentation, LINZ address search, tradie earnings endpoint, lead countdown + direct accept, shared components, regrouped onboarding, a11y. 18 of 21 tasks complete; V15-15, V15-20 and V15-21 are partial (physical-device maps/tel launch, literal VoiceOver, release sign-off).

### v1.6 — hierarchy and design system
Status pill system, compact progress bar, container language, typography enforcement, ≥48 dp action buttons, lead/match/detail reorders, chat + messages list, iPad master-detail, dark-mode refinement, `FixoNotice` feedback system, shared tradie job card, filter pills, web admin job stepper, ~1,090 hard-coded values replaced with tokens. Baseline: 511 → 607 Flutter tests passing (2026-11-09), `flutter analyze` clean apart from pre-existing infos. **Not visually re-verified on device** after the 2026-11-09 audit run.

### v1.7 — job-flow revision (P12)
27 of 28 tasks code-complete: P12-26 (milestone payments) is deliberately deferred. All eight decisions D1–D8 resolved 2026-11-16 (see [SPECS §11](SPECS.md#11-v17-job-flow-revision-phase-12)). Ships dark behind `JobFlow:Version`.

### P13 — direct payment mode (partly built)
Build order; each step ships dark behind `Payments.Mode = Platform`. Detailed task list: [14_direct_payment_tasks.md](todos/14_direct_payment_tasks.md).

| Task | Scope |
|---|---|
| P13-01 | Settings: `Payments.*` / `Fees.*` keys, validation, audit, `GET|PUT /api/admin/settings/payments`, `GET /api/config/payments`, admin Settings > Payments tab |
| P13-02 | Job stamping (`PaymentMode`, fee percents, `FeeWaived`), fee calculation at approval, migration; reset the dev DB (non-prod) |
| P13-03 | `direct_payment_receipts`, endpoints, tradie confirm/reject, part payments, transitions through `IJobStatusService`, `DirectReceiptAutoConfirmJob`, escalate to `Dispute` |
| P13-04 | Ledger entry on `Completed`; `CancellationFee` and payout creation skipped for Direct jobs |
| P13-05 | `fee_statements`, `FeeStatementJob`, statement + receipt endpoints, credit carry-over |
| P13-06 | `FeeReminderJob`, `fees_overdue` / `no_payment_details` in `TradieEligibility`, staff alert, notification policy entries |
| P13-07 | Admin web: fee statement queue + verify/reject, ledger view, mode-aware navigation, job payment card ✅ built (user page eligibility reasons came with Phase 6) |
| P13-08 | Mobile: homeowner pay-to + receipt screen, tradie receipt confirm list, tradie Fees screen (profile row, home hero, push; not a dock tab), mode-aware hiding of earnings/payouts, help card ✅ built; widget/golden checks (M8.6) still open |
| P13-09 | Tests: fee maths (labour only, waived, rounding), transitions and part payments, auto-confirm, statement assignment idempotence, freeze/lift, mode stamping and mismatch 409s; docs-sync QA cases |

## Open items

Ordered by launch impact.

| # | Item | Owner/gate |
|---|---|---|
| 1 | **v1.7 verification:** run `dotnet build`, `dotnet test`, `flutter analyze`, `flutter test`, run migration `P12JobFlowV17` dry-run on a copy of the dev DB, run `scripts/p12-smoke.sh`, then QA-14 ([QA.md](QA.md)) | Engineering |
| 2 | Flip `JobFlow:Version` to 2 only after item 1 passes | Engineering + product |
| 3 | **Legal review** before enabling Project jobs in production (Building Act s362F summary is from government guidance, not legal advice) | Legal |
| 4 | Pre-launch compliance checklist ([PRD §8](PRD.md#8-pre-launch-compliance-open)): FSPR, dispute scheme, AML/CFT, trust account, ToS, Privacy Policy | Business + legal |
| 5 | **P11 data lifecycle:** 🟡 purge job and inactive-account review written, not yet compiled or run. Purge is off until `DataRetention:Enabled`. No anonymisation or deletion action | Engineering |
| 6 | **P9 leftovers:** P9-07 release-build connectivity check, P9-08 release-safe logging, P9-11 FCM routing comment, P9-12 interceptor queue rejection, P9-14 in-memory access token. P9-06 refresh-token rotation is marked done in the spec but "open" in the QA guide: verify and settle. | Engineering |
| 7 | v1.5 device acceptance: physical maps/tel launch, VoiceOver/TalkBack on device, final release sign-off | QA |
| 8 | Visual verification of the 2026-11-09 mobile UI sprint on simulator/device (both themes) | QA |
| 9 | P6 optional notification when a refund becomes `Pending` | Product decision |
| 10 | Email: pick SMTP relay (SES Sydney suggested), publish SPF/DKIM/DMARC, host the logo on the CDN, set `Brand:FrontendBaseUrl` once deep links resolve, supply registered postal address | Infra |
| 11 | Real bank account details in `PaymentOptions` for production (missing/sentinel details correctly show a "support" state) | Business |
| 12 | Admin Playwright spec for payouts (`e2e/payouts.spec.ts`) and mobile integration tests for P10 and v1.7 flows | QA |
| 13 | **Web admin design system v1** is applied to every admin page, dialog and the shell (`web/src`, theme synced from `docs/design/web/`, legacy v1.7 names removed and guarded). Verified by scripts only (lint, build, sync check, legacy guard, design gate). Still manual: Playwright against a live API, frame comparison at 1280/820/390 in light and dark, keyboard and screen-reader walks, `forced-colors` and reduced-motion checks | Engineering + design |
| 14 | **Onboarding Phase 0** ([13b](todos/13b_tradie_onboarding_tasks.md)): 🟡 code written, not verified by the owner. Test migration `NormalizeTradieTradeType` on a copy of the dev DB, then the app and API changes. Staff must re-check approved `License` files uploaded before the document type picker (F2.3) | Owner + staff |
| 15 | **Onboarding Phase 2, batch 3** ([13b](todos/13b_tradie_onboarding_tasks.md) A3, A4, A6, A7, A8): ✅ tests all green (owner). Still manual: click-through of Applications, manual verification, payout check and the `licence-expiry-job`. Open follow-ups A9 to A13 (insurance expiry and enforcement, bank check before payout, mobile push routing, `other` note rule) | Owner |
| 16 | **Security remediation** ([17](todos/17_security_remediation_tasks.md)): 🟡 Phases 1 to 4 written, backend and mobile not built. Still to do: build and tests, production image build and first deploy, release signing and Firebase registration (P4.5), Phases 5 and 6, Phase 0 owner actions | Owner + engineering |
| 17 | **Onboarding Phase 2 follow-ups, Phase 3 and ranking R1** ([13b](todos/13b_tradie_onboarding_tasks.md) A9 to A13, G1 to G3, R1): 🟡 code written and pushed, **not compiled or run** (no .NET or Flutter where it was written). Run `dotnet build` and `dotnet test`, then `flutter analyze` and `flutter test`. Expect existing payout batches to be held until staff click "Account name matches" | Owner |
| 18 | **Ranking R2: why this tradie** ([13b](todos/13b_tradie_onboarding_tasks.md) R2): ✅ built and pushed; owner's local test runs are all green (2026-12-02). Migration `JobOfferMatchSnapshot`. The mobile card shows up to two lines (batch 8) and staff see each offer's saved factors on the admin job page (batch 9). Manual check left: expand "Why this tradie" on a quick-match job in the admin web, and look at the tradie card at 200% text | Owner |
| 19 | **Ranking R3: hold the job open when nobody is eligible** ([13b](todos/13b_tradie_onboarding_tasks.md) R3): ✅ built and pushed; owner's local test runs are all green (2026-12-02). Migration `JobMatchingExhausted`. Manual check left: the held-open job flow end to end. Confirm the 24 h default for `Matching:ExhaustedHoldHours` | Owner |
| 20 | **Small leftovers** ([13b](todos/13b_tradie_onboarding_tasks.md) batch 10): 🟡 pushed. The tradie home verification banner opens the setup checklist (needs `flutter analyze` and `flutter test`); web gets `vitest` and `npm test` with licence form tests (passing here). Not wired into CI yet | Owner |
| 21 | **P13 direct payment mode.** Owner confirmed 2026-12-18: per-job cent rounding, payout details reused as pay-to details, defaults 3 days / 72 h / trial on, draft help wording. Still open: (d) a legal read of the "Need help?" wording before launch; (e) 🟡 Phases 5 and 6 and the dispute decision build and pass backend tests in CI (`dd66dfc`); still apply the `P13` migrations to a database. Backend tests, `flutter analyze` and `flutter test` pass in CI (`c256ebd`); (f) ✅ ruled out by code review: a refused `CancelJob` throws before anything is saved, so the dispute stays open (regression test passes in CI at `c256ebd`); (g) mobile (Phase 8) must show the bank-detail disclosure and the `fees_overdue` state | Owner |
| 22 | **P14 community verification.** Before release: legal review of the wording and Terms (D0.2); first run of `credential_confirm`, `credential_reject` and `warning_dispute`; apply the three P14 migrations on each environment; `p12-smoke.sh` / `p13-smoke.sh` start licensed jobs, so run them with staff verification on | Owner |
| 23 | **Before ending the free period or switching to Platform mode:** revisit the parked items in [19](todos/19_launch_readiness_tasks.md) (K.1 to K.5: FSPR registration, dispute-resolution scheme, AML/CFT assessment, trust-account separation, white-label legal-entity review). Data retention switch-on: [OPERATIONS](OPERATIONS.md#data-retention). | Owner |

## Conflicts found while consolidating

Resolved in these docs as noted; fix at source if the code disagrees.

| Conflict | Resolution used |
|---|---|
| v1.7 spec header said "implementation not started", README said code-complete, tasks table said IN PROGRESS | Treated as code-complete, unverified (tasks README is the newest) |
| v1.6 `tasks.md` header said "Draft — awaiting review" while all 26 rows were COMPLETE | Treated as complete |
| Sending domain | Resolved 2026-12-27: `tradiehunter.com`. Dev seed logins stay `@tradiehunter.nz` |
| .NET namespace written `Fixo.Api` and `FixoApi` | Written as `Fixo*` (project `FixoApi`) |
| Design tokens: v1.6 docs use `DesignTokens`/`FixoTheme`; design bundle rules say `THColors`/`THType` | Both exist in code per the sprint notes; see [DESIGN.md](DESIGN.md#flutter-token-map) |
| Firebase setup guide listed backend/mobile FCM steps as "to do" although push, device tokens and Google login ship | Setup guide trimmed to console steps and verification ([OPERATIONS.md](OPERATIONS.md)) |
| PRD title "Blueprint Marketplace", design bundle "Fixo (product) by TradieHunter (company)" | Product is TradieHunter everywhere |

# 14 — Implementation tasks: direct payment mode (P13)

> **Source:** [SPECS §15](../SPECS.md#15-direct-payment-mode-p13-partly-built) · **Prepared:** 2026-12-16
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (say why). Testing is done by the owner.
> Code identifiers stay `Fixo`. Update SPECS / MILESTONES (skill `docs-sync`) when behaviour lands.
> **Rules for every task:** money is `decimal(18,2)`, time is UTC, every status change goes through `IJobStatusService`, enums stored as strings, backend `dotnet` runs in the `api` container. Platform mode must behave exactly as before at every step (`Payments.Mode = Platform` is the default).
> The dev database is non-prod: reset it instead of writing data migrations for existing rows.

## Phase 0 — decisions and prep (P13-00)
- [x] D0.1 Owner confirmed (2026-12-18): per-job cent rounding; payout bank details reused as pay-to details (the tradie is told the homeowner sees the account name and number, Phase 8); defaults `Fees.DueDays` 3, `Fees.AutoConfirmHours` 72, `Fees.TrialActive` true; draft "Need help?" wording (SPECS §15). Still open: a legal read of that wording before launch (MILESTONES open items)
- [x] D0.4 Direct dispute resolution: resolving a dispute on a Direct job in `AwaitingPayment` or `PaymentReview` needs a payment decision (Paid, NotPaid, CloseUnpaid); staff-only transitions added for Direct jobs; admin dispute page shows the three choices (SPECS §15)
- [x] D0.5 Default `Fees.ReferenceFormat` is `FEE{TradieCode}` (11 characters, within the 12 NZ banks allow); `{TradieCode}` stays the first 8 letters or digits of the user id, upper case; reject stays per receipt
- [x] D0.2 Update `CLAUDE.md` rule 6 (and the mirrored agent files) to mention Direct mode, pointing at MVP §7
- [x] D0.3 Spec docs committed (done directly on `main` at the owner's direction; no `feat/direct-payment-mode` branch or PR was used, and there is no `dev` branch)

## Phase 1 — settings and config (P13-01)
Done when: an admin can change the keys, every change is audited, clients can read the public subset, and nothing else changes behaviour yet.
- [x] S1.1 Settings reader (`IPaymentSettings` / `PaymentSettings`) for `Payments.Mode` and `Fees.*` on top of `PlatformSettings` with the documented defaults and a safe fallback for a missing or unusable row
- [x] S1.2 Validation: percentages 0 to 20 with at most two decimals; `PeriodDay` a valid weekday; `DueDays` and `AutoConfirmHours` positive integers; saving `Direct` while `JobFlow:Version` is not 2 returns `409 flow_version_required`
- [x] S1.3 `GET /api/admin/settings/payments` (Staff, Superadmin) and `PUT` (Staff, Superadmin), audited as `settings.payments.update` with old and new values
- [x] S1.4 `GET /api/config/payments` for signed-in users: mode, trial flag, percentages only; never account details
- [x] S1.5 Web admin: Settings > Payments tab (mode, percentages, trial switch, period day, due days, auto-confirm hours, fee account name / number / reference format) with the existing Settings tab patterns
- [x] S1.6 Mobile: config client reads `GET /api/config/payments` on start and after sign-in; `PaymentModeConfig` exposed through the existing provider approach

## Phase 2 — job stamping and fee maths (P13-02)
Done when: new jobs carry their mode and percentages, and the amounts are computed once at approval.
- [x] J2.1 Migration `P13DirectPaymentJobFields`: `Job.PaymentMode`, `FeeHomeownerPercent`, `FeeTradiePercent`, `FeeWaived`, `FeeHomeownerAmount`, `FeeTradieAmount`; existing rows default to `Platform`; reset the dev DB afterwards (hand-written migration, not yet applied)
- [x] J2.2 Stamp mode, percentages and trial flag at job creation (Direct only when the setting is Direct and the job's flow version is 2)
- [x] J2.3 `PlatformFeeCalculator`: labour-only base, away-from-zero cent rounding per portion, zero when waived; pure and unit-tested (`PlatformFeeCalculator`, tests written, not yet run)
- [x] J2.4 Compute and store the two amounts when the homeowner approves (`AwaitingConfirmation → AwaitingPayment`); expose `amountDue`, `homeownerFee` and `feeWaived` on the job DTO for Direct jobs only
- [x] J2.5 Leave `FinalAmount`, `Payment.Amount`, the "higher than estimate" check and reviews untouched; assert it in tests

## Phase 3 — direct receipts and transitions (P13-03)
Done when: a Direct job can go from approval to `Completed` with receipts confirmed by the tradie.
- [x] R3.1 Migration `P13DirectPaymentReceipts`: `direct_payment_receipts` (job, homeowner, amount, receipt key, unique SHA-256, status, reject reason, `AutoConfirmed`, submitted/reviewed UTC, reviewing tradie)
- [x] R3.2 `IDirectPaymentService`: submit, confirm, reject, summary; blob upload to the existing payments container; duplicate-hash rejection as for job payments
- [x] R3.3 Guards: sum of Submitted + Confirmed may not exceed `AmountDue` (`409 overpayment`); wrong mode returns `409 payment_mode_mismatch`; only the assigned tradie confirms or rejects
- [x] R3.4 Transitions through `IJobStatusService`: `AwaitingPayment → PaymentReview` on submit, back to `AwaitingPayment` on a reject or a part payment with balance left, `→ Completed` when confirmed receipts reach `AmountDue`; actor Tradie or System
- [x] R3.5 Endpoints: `GET /api/jobs/{id}/direct-payment`, `POST …/direct-receipts`, `POST …/direct-receipts/{rid}/confirm`, `POST …/direct-receipts/{rid}/reject`; pay-to details returned to the assigned homeowner only
- [x] R3.6 Tradie must have bank details to take Direct jobs: add `no_payment_details` to `EligibilityReasons` and `TradieEligibility`
- [x] R3.7 `DirectReceiptAutoConfirmJob`: confirm Submitted receipts older than `Fees.AutoConfirmHours`, mark `AutoConfirmed`, notify both; skip jobs with an open dispute
- [x] R3.8 `POST /api/jobs/{id}/direct-payment/escalate`: opens a `Dispute` through `DisputeService` with receipts as evidence, audited `direct_payment.escalate`; pauses auto-confirm
- [~] R3.9 Homeowner reminders at 24 h and 72 h and the `OverduePayment` flag as in SPECS §6, notifying the tradie instead of staff for Direct jobs (overdue branch and flag done; the 24 h / 72 h reminders are not built, and the Platform flow has none in code either)
- [x] R3.10 SignalR event and push for receipt submitted, confirmed, rejected, auto-confirmed (add to the notification policy; reject and auto-confirm use the email fallback)

## Phase 4 — ledger and Direct exclusions (P13-04)
Done when: every completed Direct job has exactly one ledger entry and none of the Platform money side effects.
- [x] L4.1 Migration `P13FeeLedger`: `fee_ledger_entries` (job unique, tradie, labour base, homeowner fee, tradie fee, `Waived`, completed UTC, statement id?)
- [x] L4.2 Write the entry in the same transaction as the move to `Completed` (including admin dispute outcomes that complete the job); waived jobs get a zero entry
- [x] L4.3 Skip `TradiePayout` creation and commission for Direct jobs (`PayoutBatchJob` and the payout writer)
- [x] L4.4 Skip `CancellationFee` for Direct jobs in `CancellationFeeService`
- [x] L4.5 Skip the staff payment queue and `PaymentSlaJob` / `PaymentExpiryJob` handling for Direct jobs

## Phase 5 — fee statements (P13-05)
Done when: each week an owing tradie gets one statement, pays it by receipt, and staff can settle it.
- [x] F5.1 Migration `P13FeeStatements`: `fee_statements` and `fee_statement_receipts` (unique SHA-256), tradie credit carry-over column or ledger row (hand-written, not yet applied; credit is derived, not stored: surplus on verified statements less `CreditApplied`; also adds the FK from `fee_ledger_entries.StatementId`)
- [x] F5.2 `FeeStatementJob` on `Fees.PeriodDay` at 02:00 UTC, idempotent per period: assign unassigned non-waived entries, set `DueAtUtc`, apply credit, no statement when nothing is owed, notify the tradie (registered daily at 02:00 UTC and only closes a period when today is `Fees.PeriodDay`, so a settings change needs no reschedule; the same run sweeps overdue statements)
- [x] F5.3 Tradie endpoints: `GET /api/tradie/fees`, `GET /api/tradie/fees/statements/{id}`, `POST …/receipts` (multipart: amount, image); fee payment details come from `Fees.Account*` and show a "contact support" state when blank (`{TradieCode}` is the first 8 letters or digits of the user id, upper case; a blank `Fees.ReferenceFormat` means `FEE{TradieCode}`)
- [x] F5.4 Staff endpoints: `GET /api/admin/fee-statements` (filter by status), `GET …/{id}`, `POST …/receipts/{rid}/verify {amountReceived}`, `POST …/reject {reason}`; audited `fee_statement.verify` / `fee_statement.reject` (reject is per receipt, `…/receipts/{rid}/reject`, as in SPECS §15 API; staff are alerted by email when a receipt is uploaded)
- [x] F5.5 Status handling: `Issued → Submitted → Settled`, `Overdue` after `DueAtUtc` with balance left; part payments reduce the balance; over-payments become credit on the next statement

## Phase 6 — reminders and freeze (P13-06)
Done when: an overdue tradie stops receiving new work and recovers automatically after paying.
- [x] Z6.1 `FeeReminderJob` (hourly): at issue (`FeeStatementJob`), 24 h before due, at due (the overdue notice that announces the freeze), then daily while overdue (push, email fallback); columns `DueSoonRemindedAtUtc` / `OverdueRemindedAtUtc` on `fee_statements` keep it to one notice each
- [x] Z6.2 `fees_overdue` reason in `EligibilityReasons`; `TradieEligibility` applies it to offers, suggestions, find-a-tradie, board listing (`blockedReason`), quotes, accepting a booking and the notification fan-out; active jobs continue. Worked out from `DueAtUtc` and the balance, not the stored status, so it does not wait for a sweep (tests written, not yet run)
- [x] Z6.3 Staff email / bell alert when a tradie becomes frozen (`StaffNotification`)
- [x] Z6.4 Show the freeze reason on the admin user page and the tradie readiness response (`blocks: ["fees_overdue"]`)

## Phase 7 — admin web (P13-07)
Done when: staff can verify fee receipts and the navigation matches the active mode.
- [x] W7.1 Fee statements page: list (receipts to check first, overdue and due-soon badges with text, status filter), detail with receipt viewer, amount-received field, verify and reject dialogs; routes `/fee-statements`, `/fee-statements/:id` (the staff alert links to the list)
- [x] W7.2 Fee ledger view (`GET /api/admin/fee-ledger`): filter by tradie, completion month and waived; totals cover every match
- [x] W7.3 Mode-aware navigation (`GET /api/admin/open-items`): hide payout, refund and job-payment queues in Direct unless they hold open items; hide fee pages in Platform unless fee receipts or overdue statements are open (added so a switch back to Platform cannot strand a receipt)
- [x] W7.4 Job detail page shows payment mode, fee amounts, direct receipts and dispute link for Direct jobs
- [x] W7.5 Vitest cases for the settings form validation, the verify and reject dialog, due bands, amount parsing and the mode-aware menu (53 web tests pass; backend ledger and open-items tests written, not yet run)

## Phase 8 — mobile (P13-08)
Done when: both roles complete the Direct flow end to end, using design system v2 tokens only.
- [x] M8.1 (written, not yet compiled: run `flutter analyze` and `dart format`) Homeowner: approval sheet shows the "TradieHunter fee" line (hidden when waived), then a pay-to screen with the tradie's account details, amount due, remaining balance and receipt upload with an amount field
- [x] M8.2 Homeowner: receipt list with statuses, resubmit after rejection, "Escalate to staff" (prominent after two rejections) and the static "Need help?" card
- [x] M8.3 Tradie: payments received list on the job, confirm / reject-with-reason actions, auto-confirm countdown, escalate
- [x] M8.4 Tradie: Fees screen (profile row, home hero, push; not a dock tab) with accrued amount, statement list, statement detail with fee account details and receipt upload, freeze banner with a clear reason
- [x] M8.5 Mode-aware hiding of earnings and payout screens and commission copy in Direct; copy never states fee figures that are not from config
- [x] M8.6 (widget tests in `test/ui/p13_direct_widgets_test.dart`: both themes, 200% text scale, 48 dp target, no overflow; no golden baselines; written, not yet run) Accessibility and layout: 48 dp targets, text scale 200%, both themes, light-and-dark golden or widget checks as the repo already does

## Phase 9 — tests and docs (P13-09)
Done when: the owner's test run is green and the docs describe what exists.
- [x] T9.1 (existing `PlatformFeeCalculatorTests`, `DirectJobFeesTests`; owner run green 2026-12-18) Unit: `PlatformFeeCalculator` (labour only, waived, rounding, adjustments excluded)
- [x] T9.2 (covered by existing test files; owner run green 2026-12-18) Unit / integration: stamping at creation, setting changes never alter existing jobs, `payment_mode_mismatch` and `flow_version_required` conflicts
- [x] T9.3 Integration: receipts (part payment, overpayment, duplicate hash, reject and resubmit), transitions and history rows, auto-confirm, escalate to dispute (`DirectPaymentServiceTests`, `DirectLedgerAndExclusionTests`, in-memory EF; written, not yet run)
- [x] T9.4 Integration: ledger written once at `Completed`, no payout and no cancellation fee for Direct jobs, Platform jobs unchanged (`DirectLedgerAndExclusionTests`, written, not yet run; "Platform unchanged" rests on the existing Platform tests, plus the SLA test that a Platform receipt still alerts staff)
- [x] T9.5 Integration: `FeeStatementJob` idempotence and period assignment, part payment, credit carry-over, overdue, freeze and automatic lift (`FeeStatementRulesTests`, `FeeStatementServiceTests`, in-memory EF; written, not yet run)
- [x] T9.6 (owner run 2026-12-18: web tsc, oxlint, vitest 53/53, design checks; mobile analyze --fatal-infos clean, test 734/734; backend P13 tests green) Web `tsc`, lint and vitest; mobile `flutter analyze --fatal-infos` and `flutter test`
- [x] T9.7 QA.md cases added (§7a D1–D9); `scripts/p13-smoke.sh` is a read-only contract check, written and not yet run (the full flow is QA §7a)
- [x] T9.8 (SPECS §15 and MILESTONES synced 2026-12-18; TESTING and OPERATIONS need no change: no new jobs or seeds in Phase 8) Docs sync: SPECS §15 changes from "specified only" to what exists, MILESTONES row and open items, TESTING and OPERATIONS if jobs or seeds change

## Order and dependencies
P13-00 → 01 → 02 → 03 → 04 → 05 → 06. Phase 7 can start after 05 on the API contract; Phase 8 can start after 03 for the homeowner and tradie job screens and after 05 for the Fees tab. Ship every phase dark behind `Payments.Mode = Platform`.

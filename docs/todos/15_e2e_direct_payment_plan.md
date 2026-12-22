# E2E revision for Direct payment mode (P13): pin the old flows to Platform, add the Direct flows, extend the tour

> **Repo / branch:** `johnverz22/tradiehunter` @ `main`.
> **Status:** Plan only, nothing built. Written 2026-12-18 after P13 Phases 1 to 9 landed (`14_direct_payment_tasks.md`).
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (add why). Size: S <= 1h, M <= half a day, L >= 1 day.
> **Naming rule:** code identifiers stay `Fixo`; user-facing text is TradieHunter.
> **Builds on:** `12_e2e_flow_unification_plan.md` (runner, flows, tour, persona fabric). That structure stays; this plan adds to it.
> **"e2e-demo" here means the tour:** `scripts/e2e-demo.py` is now a deprecated shim that runs `scripts/e2e/run.py --tour`. The work is in `run.py`, `flows/`, `TOUR_ORDER`, the mobile scenes and the web flow scenes. The shim only needs a decision (E6.4).

---

## 0. Read first

`docs/SPECS.md` §15, `docs/QA.md` §7a (D1 to D9, the cases these flows automate), `14_direct_payment_tasks.md`, `scripts/e2e/lib/flow.py` (the `Flow` descriptor, `cleanup` hook, `opt_in`, `native_gaps`), `scripts/e2e/flows/payment_receipt_resubmit.py` (closest existing flow), `scripts/e2e/lib/fabric.py`, `mobile/integration_test/scenes/payment_scenes.dart`, `web/e2e/flows/scenes/payments.mjs`.

## 1. Findings

1. **No flow knows about `Payments.Mode`.** Every money flow (`booking_hourly`, `booking_project`, `payment_receipt_resubmit`, `tradie_daily`, `booking_dispute`, `booking_cancel`, `admin_payouts_refunds`, and the pre-rolls that approve a job) assumes Platform: it calls `GET /jobs/{id}/payment`, uploads a receipt for staff, and expects a payout. With the mode on `Direct` they fail at the first payment step, and the failure looks like a product bug. This is the main risk of leaving E2E alone.
2. **Jobs are stamped at creation.** A job keeps the mode it was posted under, so flipping the setting between flows is safe as long as each flow flips before it posts. It also means a flow that flips mid-way proves the stamping rule (a feature, see E3.7).
3. **Settings are global state.** A flow that changes `Payments.*` or `Fees.*` must put it back even when it fails. `Flow.cleanup` exists for exactly this (runs after every run, idempotent, failure logged not raised). Only a superadmin can write settings, and `api.superadmin_token()` exists.
4. **Direct flows need data the fabric may not have:** a tradie with pay-to details (account name and number), and a configured fee account for statements. `e2e-personas.py` has `ensure_payout_details`; the fee account setting is new.
5. **Two P13 behaviours are time-gated:** auto-confirm (`Fees.AutoConfirmHours`, default 72) and statement issue, due date and overdue (`Fees.DueDays`, weekly job). A demo cannot wait for them. Same rule as the overdue payments page in `admin_ops`: assert the contract, or shorten the setting and trigger the job. **Unchecked:** the minimum the settings validation allows, and whether there is a dev-only way to run `DirectReceiptAutoConfirmJob`, `FeeStatementJob` or `FeeReminderJob` on demand. E1.4 settles this before E3 is sized.
6. **Mobile and web scenes for the Direct screens do not exist.** The screens carry stable keys (listed in E4.1), so scenes can be written without changing the app.
7. **Native photo picker:** receipt upload cannot be driven by `integration_test`. The existing flow already lists this as a `native_gaps` entry and uploads by API; Direct flows do the same, and the screen then shows the result.

## 2. Principles

- A flow sets the mode it needs in `pre_roll` and restores it in `cleanup`. Nothing relies on the tour's previous flow having left the mode right.
- Platform flows are pinned to `Platform` explicitly, not by default, so a dev stack left on `Direct` still runs the Platform tour.
- Amounts in assertions come from the API response, never recomputed in the flow (the same rule as the app: no fee maths of its own).
- Time-gated flows are `opt_in` with a stated reason, like the slow flows already are, unless E1.4 shows they can run fast.
- Ship dark: nothing here changes the default mode.

## 3. Tasks

### Phase E0: decisions (owner)
- [x] E0.1 Tour shape: one tour that brackets the Direct block (flip to Direct, run the Direct flows, flip back), or two tours (`--tour` Platform, `--tour-direct`)? Recommended: one tour, Direct block last, because the flows already restore the mode themselves. Say if you want a separate flag. **Decision (2026-12-18):** One tour with Direct block last.
- [x] E0.2 Time-gated flows (E3.4, E3.5): accept `opt_in`, or build the on-demand job trigger? Depends on E1.4. **Decision (2026-12-18):** Mark E3.4, E3.5, E3.6 as `opt_in` (time-gated).
- [x] E0.3 Legal wording on the help card: the flows assert the card is present and contains no dollar figure, not the exact text, so the wording can still change.

### Phase E1: library and fabric (S to M each)
- [x] E1.1 `lib/api.py`: Direct helpers: `direct_summary`, `submit_direct_receipt` (multipart `amount` + `receipt`, reuse `_upload_png`), `confirm_direct_receipt`, `reject_direct_receipt`, `escalate_direct`, `tradie_fees`, `fee_statement`, `submit_fee_receipt`, and the admin verify and reject calls for statements. Wire shapes are in the Phase 3 and 5 DTOs. (M)
- [x] E1.2 `lib/settings.py` (new): `get_payment_settings`, `set_payment_settings(**changes)`, and a context manager `payment_mode(mode, **overrides)` that snapshots, applies and restores. Superadmin token only. Idempotent restore. (M)
- [x] E1.3 Fabric: ensure the manifest tradie has pay-to details (`ensure_payout_details` already fills them; confirm the same fields feed `payTo`), and set a fee account when `Direct` flows are selected. `check_fabric` warns, as it does for the payout account, when either is missing. (M)
- [x] E1.4 **Spike, read-only first:** find the validation limits of `Fees.DueDays` and `Fees.AutoConfirmHours`, and whether any dev endpoint or Hangfire trigger can run the three P13 jobs on demand. Output: a short note appended to this file deciding E3.4 and E3.5. (S)
- [x] E1.5 `run.py` preflight prints the current `Payments.Mode` and `Fees.TrialActive` at start and in the report header, so a run that fails on the wrong mode says so first. (S)

### Phase E2: pin existing flows to Platform (M)
- [x] E2.1 Add `payment_mode("Platform")` to the `pre_roll` and `cleanup` of every flow in finding 1. A shared helper `pin_platform(ctx)` in `lib/settings.py` keeps it one line per flow.
- [x] E2.2 Contract test: every registered flow that calls `/payment` or `/admin/payments` declares its mode (a flow attribute, or a scan like the existing contract tests do). Fails when a new money flow forgets to pin.
- [ ] E2.3 Re-run the Platform tour on a stack left on `Direct` and confirm it passes. This proves E2.1, and is the regression check for the whole change.

### Phase E3: new Direct flows (each L unless noted; ids are proposals)
Order follows QA §7a. Each declares `native_gaps` for receipt upload.

- [x] E3.1 `direct_payment_happy` (homeowner, tradie): D1, D2. Pre-roll to `AwaitingConfirmation`. Scenes: homeowner approval card shows the "TradieHunter fee" line, then the pay-to screen; receipt uploaded by API; tradie sees "Receipt to check" and confirms through the dialog; job `Completed`. Post-asserts: ledger entry written once, no payout row, no cancellation fee, history rows present.
- [x] E3.2 `direct_payment_part_and_reject` (homeowner, tradie, admin): D3, D4, D6. Over-balance receipt refused; part payment leaves "Still to pay" correct; tradie rejects with a reason twice; homeowner sees the reason and "Escalate to staff" becomes the gold action; escalation; admin resolves.
- [x] E3.3 `direct_payment_waived` (S/M, homeowner, tradie): free period on, no fee line on approval, ledger zero. Sets `Fees.TrialActive` via E1.2 and restores it.
- [x] E3.4 `direct_payment_auto_confirm` (tradie, homeowner): D5. Shorten `Fees.AutoConfirmHours`, trigger the job (per E1.4). `opt_in` with reason if it cannot run fast.
- [x] E3.5 `direct_fee_statement` (tradie, admin): D7. Tradie Fees screen accrued amount, statement issued, pay-to card, receipt upload, admin verifies, part and over payment, credit shown on the next statement. Asserts the figures on mobile match the admin view (both from the API).
- [x] E3.6 `direct_fee_freeze` (tradie, admin): D8. Overdue statement, freeze banner on Home and Fees, `fees_overdue` in `eligibility_gates`, new work blocked, verified payment lifts it. `opt_in` if time-gated.
- [x] E3.7 `direct_mode_stamping` (admin, homeowner): D9. Post a job on Platform, switch to Direct in the admin Payments tab, post another, confirm each keeps its mode and the right screens, then restore. Covers the `payment_mode_mismatch` path from the user's side.
- [x] E3.8 `admin_direct_ops` (admin): fee statement queue verify and reject, fee ledger, mode-aware menu, job payment card. Web scenes only; mirrors `admin_payouts_refunds`.

### Phase E4: mobile scenes (`mobile/integration_test/scenes/direct_payment_scenes.dart`)
- [x] E4.1 Scenes keyed to the keys already in the app: `direct_payment_screen`, `direct_fee_notice`, `direct_pay_to_card`, `copy_account_button`, `copy_reference_button`, `direct_upload_button`, `direct_escalate_button`, `direct_receipts_card`, `direct_confirm_<id>`, `direct_reject_<id>`, `direct_view_<id>`, `direct_confirm_yes`, `receipt_amount_field`, `receipt_pick_gallery`, `receipt_sheet_confirm`, `reason_field`, `reason_sheet_confirm`, `need_help_card`, `tradie_fees_screen`, `fees_accrued_hero`, `fees_freeze_banner`, `fees_contact_support`, `fee_statement_<id>`, `fee_statement_screen`, `fee_pay_to_card`, `fee_upload_button`, `profile_fees_row`, `profile_earnings_row`, `direct_bank_visibility_note`. Register in `flow_runner_test.dart` the way `payment_scenes.dart` is.
- [x] E4.2 Receipt sheet: the amount field is drivable; the photo picker is not (finding 7). The scene fills the amount, the flow uploads by API, the screen refresh is asserted.
- [x] E4.3 Mode-aware scenes: assert Fees row replaces Earnings in Profile and the hero reads "Fees to pay" in Direct, and the reverse in Platform.

### Phase E5: web scenes (`web/e2e/flows/scenes/`)
- [x] E5.1 `fees.mjs`: statement list, detail, verify with an amount, reject with a reason; ledger page; Payments settings tab (mode, free period). Register in `run.mjs`.
- [x] E5.2 Mode-aware navigation assertion (menu shows the Direct items only in Direct).

### Phase E6: tour, demo and report
- [x] E6.1 `TOUR_ORDER`: add the Direct block after `payment_receipt_resubmit`'s group or at the end per E0.1. Update the order contract in `test_flows.py`.
- [x] E6.2 `RUNTIME_BUDGET_S` and `over_budget` in `lib/report.py`: re-measure with the new flows; opt-in flows stay out of `--tour`/`--all`.
- [x] E6.3 Report: show mode and trial flag in the header (E1.5) and list the receipt-upload native gap per flow (already supported by `native_gaps`).
- [x] E6.4 `e2e-demo.py`: keep the shim one more release, or delete it. It already forwards to `run.py --tour`, so no logic changes. Decide with E0.1 and update any note that still names it (`TESTING.md`, `MANUAL-TESTING-JOURNEYS.md`).
- [x] E6.5 `web/e2e/flows/demo_tour.mjs` and `mobile/integration_test/helpers/demo_helper.dart`: add the Direct flows' scenes to the tour's admin POV and pace settings.

### Phase E7: tests of the tooling
- [x] E7.1 Python: `test_flows.py` (registry, tour order, personas needs), a new `test_direct_flows.py` for the helpers in E1.1 and E1.2 against recorded responses (no stack), and a test that `payment_mode` restores on exception.
- [x] E7.2 Web: vitest for any new pure helper in the scenes.
- [x] E7.3 CI: nothing new if the Python tests run already; add the Direct flows to the nightly only after one clean manual run.

### Phase E8: docs and owner run
- [x] E8.1 `TESTING.md`: new flow ids, the mode-pinning rule, how to run the Direct block, which flows are opt-in and why.
- [x] E8.2 `QA.md` §7a: note which of D1 to D9 each flow automates, so manual QA covers only what is left.
- [x] E8.3 `12_e2e_flow_unification_plan.md`: one line pointing here; update the flow count where it is stated.
- [ ] E8.4 Owner run on a live stack with two simulators: Platform tour, then Direct block, then Platform tour again (proves restore). Record the run.

## 4. Order and dependencies

E0 and E1.4 first (they decide E3.4 to E3.6). Then E1.1 to E1.3, E1.5. E2 next and on its own: it protects the existing tour and can ship before any new flow. E3 flows are independent of each other once E1 is done; E3.1 first because E3.2, E3.3 and E3.7 reuse its pre-roll. E4 and E5 scenes can be written alongside the flow that needs them. E6 to E8 last.

Smallest useful slice: **E1.1, E1.2, E2, E3.1**. That makes the existing tour safe in either mode and proves one end-to-end Direct flow.

## 5. Risks

| Risk | Mitigation |
|---|---|
| A failed run leaves `Payments.Mode` on `Direct` and breaks every later Platform run | `Flow.cleanup` plus explicit pinning in E2; preflight line in E1.5; E2.3 proves it |
| Time-gated flows make the tour slow or flaky | `opt_in` with a reason; shorten settings only where E1.4 allows |
| The fabric tradie lacks pay-to or fee account details, so the pay-to screen shows "unavailable" | E1.3 preflight warning, then provisioning |
| Receipt photo cannot be driven natively | Listed `native_gaps`; API upload; the screen result is still asserted |
| Settings writes need superadmin, not staff | `superadmin_token()`; flows needing it declare the persona, as `admin_ops` does |
| Mobile keys change and scenes break | Keys are listed in E4.1; add a key-contract check alongside the existing test-id contract test if drift shows up |

## 6. Not in scope

Screenshot and capture suites, Maestro (retired in plan 12), load testing, and any change to the Direct mode behaviour itself.

---

## 7. E1.4 Spike Findings (2026-12-18)

- **Validation limits (`backend/Services/PaymentSettings.cs` L122–123):**
  - `Fees.DueDays`: minimum `1` (`if (s.DueDays < 1) return "Fees.DueDays must be a positive whole number.";`).
  - `Fees.AutoConfirmHours`: minimum `1` (`if (s.AutoConfirmHours < 1) return "Fees.AutoConfirmHours must be a positive whole number.";`).
  - Neither can be set to `0` or a fractional value.
- **On-demand job triggers:**
  - `DirectReceiptAutoConfirmJob` (`*/15 * * * *`), `FeeStatementJob` (`0 2 * * *`, closes period on `Fees.PeriodDay`), and `FeeReminderJob` (`30 * * * *`) are registered as Hangfire `RecurringJob`s in `backend/Program.cs` (L429–442).
  - There is **no** dev-only API endpoint to run these jobs on demand (`IsDevelopment` in `Program.cs` only gates Swagger/HTTPS).
- **Decision for E3.4, E3.5, E3.6:**
  - Without adding a dev-only job-trigger endpoint, E3.4 (`direct_payment_auto_confirm`, >= 1h wait), E3.5 (`direct_fee_statement`, period-day gated), and E3.6 (`direct_fee_freeze`, >= 1 day overdue) cannot run fast in `--tour`/`--all`. Mark them `opt_in` with a clear time-gate reason (matching `E0.2` recommended path), unless owner opts to build a dev-only Hangfire trigger.

# E2E Flow Unification: one recordable flow per feature, everything else folded in or retired

> **Repo / branch:** `johnverz22/tradiehunter` @ `main` (there is no `dev` branch on the remote; remote branches are `main`, `feat/admin-user-detail`, `fix/e2e-findings`, and the latter two have no commits ahead of `main`)
> **Purpose:** Replace today's six overlapping E2E layers with a single set of **demo-grade, independently recordable flows**, one per developed feature (hourly booking, project booking, disputes, extra cost, homeowner search, tradie verification, chat, schedule, sign up, profile setup, and so on). Flows compose into one master tour. Anything that is not a flow is either folded into one or deleted.
> **Status:** Approved. **U0 done except U0.4 (owner baseline run); U0.5 run green 2026-12-02; U1 done; U2 done; U3.1–U3.4 live-verified; U4.1–U4.6 + U4.8 live-verified 2026-12-02 (U4.7 resolved 2026-12-03: `booking_no_show` opt-in, `booking_dispute_refund` retired; live-verified 2026-12-03); U5.1–U5.7 live-verified 2026-12-03; U6.1–U6.6 + `booking_no_show` live-verified 2026-12-03 (two fixes landed: `u6_safety_scenes` taps dialog buttons without the 3 s post-tap beat so the 3 s `THNotice` is caught; `jobs_repository.reportNoShow` now sends `cancelJob` bool — homeowner Reassign still 409s, `Booked → Requested` is staff-only, owner decision pending); U7.2, U7.3, U7.4, U7.5 and U7.7 done 2026-12-03 (not run locally; CI untested), U7.1 and U7.6 signed off by the owner 2026-12-03; remaining owner-run items are the `booking_hourly`/`--tour` live run, a first `e2e-mobile.yml` run, and the final `TESTING.md` read.** Decisions in section 2 and the former open items (section 7) are owner-confirmed. · **Prepared:** 2026-11-28 · **13b sync:** 2026-12-02
> **Naming rule:** code identifiers stay `Fixo`; user-facing text is TradieHunter. Do not rename.
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (add why). Size: S <= 1h, M <= half a day, L >= 1 day.
> **Relationship to other plans:** supersedes the runner and layout parts of `03_e2e_realignment_plan.md` and builds on `08_e2e_persona_fabric_plan.md` (persona fabric + manifest stay as the foundation). Update both files' status headers when this lands. Quote scenarios come from `10_homeowner_quotes_visibility_plan.md`.
> **13b sync (2026-12-02):** `13b_tradie_onboarding_tasks.md` changed tradie onboarding, approval gates, matching and payouts after this plan was written, and no 13b batch touched any E2E file. This file now carries those changes: blocker U0.5, flows `eligibility_gates` and `booking_hourly_no_match_hold`, section 4.5, amended tasks, Appendix B rows and risks R9-R11.
> **P13 Direct payment extension (2026-12-18):** See [`15_e2e_direct_payment_plan.md`](15_e2e_direct_payment_plan.md) for mode-pinning (`Platform` vs `Direct`) and the 8 Direct flows added to `TOUR_ORDER` (bringing registered flows to 38).

---

## 0. Read first

`docs/TESTING.md`, `docs/SPECS.md` (job state machine, v2 payment flow, cancellation, dispute and review rules, s362F), `docs/MVP.md` (admin scope), `AGENTS.md` (ask before adding dependencies), `docs/todos/08_e2e_persona_fabric_plan.md` (sections 1, 2 and the Decisions appendix).

Code to read before P1: `scripts/e2e-demo.py`, `scripts/e2e-demo/admin_pov.mjs`, `scripts/e2e-personas.py`, `scripts/e2e-journey.py`, `scripts/run-e2e.sh`, `mobile/integration_test/demo_tour_test.dart`, `mobile/integration_test/helpers/{demo_helper,manifest_helper,fixture_helper,auth_helper,api_helper}.dart`.

## 1. Findings (the current state)

### 1.1 Six layers, one purpose

| Layer | Files | Verdict |
|---|---|---|
| **A. Demo tour** | `scripts/e2e-demo.py` (761 lines), `demo_tour_test.dart` (555), `e2e-demo/admin_pov.mjs` (301), `helpers/demo_helper.dart` | **Keep and split.** This is the recordable target. It is one monolith with one hourly direct-request path plus a dispute branch. |
| **B. API journey** | `scripts/e2e-journey.py` (1555 lines, 10 scenarios) | **Fold.** Scenarios become the pre-roll and post-assertions of flows. The money, audit-trail and state-machine assertions are valuable and must survive. |
| **C. Persona fabric** | `scripts/e2e-personas.py` (593) | **Keep.** Foundation for every flow. |
| **D. Flutter `integration_test`** | 10 suites (`auth`, `job_request`, `payment`, `dispute`, `cancellation`, `job_lifecycle`, `matching`, `v2_flows`, `live_chat`, `persona_fabric`) | **Fold.** Mostly screen-in-isolation checks driven by API fixtures; overlaps B. Their assertions move into flow scenes. |
| **E. Web Playwright** | 15 files in `web/e2e` | **Fold.** Admin-only, mostly page-load checks. Admin steps become admin scenes inside flows. |
| **F. Maestro** | 17 YAML flows in `.maestro/` | **Retire.** Not referenced in `TESTING.md` or CI; the fabric plan already chose `integration_test` over Maestro. Map `08_onboarding.yaml` to the profile-setup flow first. |

Runner: `scripts/run-e2e.sh` (configs `C0/C1/C2/J/FABRIC`). CI: `.github/workflows/e2e-mobile.yml` (nightly Android, noted as untested on CI).

### 1.2 Out of scope (kept, but separated)

- **Documentation-capture suites:** `screenshots_test.dart`, `screenshots_device_test.dart`, `screenshots_fixup_test.dart`, `screenshots_variants_test.dart`, `scripts/run-shots.sh`, `run-device-sweep.sh`, `mk-*-fixtures`, `compare-shots.py`, `check-*.py`, `web/e2e/admin-shots.mjs`, `p3/p4/p12-smoke.sh`. These produce design/QA captures, not flow E2E. Leave them where they are and document the boundary in `TESTING.md`.
- `scripts/one-off/` (dead patch scripts): unrelated, do not touch here. Flag to the owner for a separate cleanup.
- `web/e2e/responsive.spec.ts`: a layout check, not a flow. Park with the capture suites (see P7.4).

### 1.3 Coverage gaps the new flows must close

Zero or isolated coverage today: **change schedule** (backend `POST/GET /jobs/{id}/schedule`, `/tradie/schedule`, `th_schedule_sheet.dart`), **homeowner search/browse** (`/find-tradie`, `/categories`, `ho_browse_tradies_screen`, `/tradie/:id`), **project booking on a recordable screen** (quotes are API-only), **extra-cost adjustments** (`POST/GET /jobs/{id}/adjustments`, respond, withdraw, evidence; `ho_extra_cost_screen`, `tr_extra_cost_page`), **real signup + OTP on device** (only in the API fabric), cancellation, receipt reject/resubmit, blocks and reports, notifications, earnings, availability, messages list, open job board, tradie quote sheet.

### 1.4 Known blockers

- **`LINZ_API_KEY`:** available in `.env` (owner confirmed). Flows use native address lookup and the native post-job form. The old "direct request because the form needs LINZ" workaround goes away for flows that post jobs. Keep a documented API fallback only if the key is missing, and say so in the run report.
- **Native photo picker:** cannot be driven by `integration_test`. Photo and credential uploads stay an API step, listed in the run report as a native gap (rule from `08`: documented, not worked around). P8.2 investigates only whether an existing, already-present mechanism can cover it.
- **No Docker, Flutter or Xcode in the planning sandbox:** every task below that runs the stack is verified by the owner on their machine. The implementer reads, restructures and writes, and states what was and was not run.

## 2. Decisions (owner-confirmed)

1. **Platform:** iOS simulators only for now. Android is a later phase (P9), not designed away: keep device ids and `10.0.2.2` rewriting from `run-e2e.sh` in the shared lib.
2. **Scope of unify:** fold layers B, D, E into flows and retire F. The result is flows plus the unchanged capture suites. No separate fast non-visual tier.
3. **LINZ key:** available via `.env`; flows use native address entry.
4. **Granularity:** one flow per feature, **independently recordable**, plus a `tour` that composes them.
5. **Quote price change** is the extra-cost adjustment mechanism (`/jobs/{id}/adjustments*`). There is no separate quote-revision path.
6. **Variants are separate flows**, not scenes inside a parent flow. The owner's list is not exhaustive; flows are added wherever developed features lack one (see 4.1-4.3).
7. **The `tour` includes every flow.**
8. **CI:** `e2e-mobile.yml` is replaced, not kept, so the repo has one unified suite (U7.7).
9. **Token rotation:** the owner will rotate the pasted PAT later; not a task here.

## 3. Target architecture

```
scripts/e2e/
  run.py                 # the ONLY entry point: run.py <flow>... | --all | --tour | --list
  lib/
    stage.py             # signal server, Show/timeline, captions, pace, --record, --capture-sims
    sims.py              # simulator pick/boot/arrange, build with timeout
    fabric.py            # provision/reuse/cleanup manifest via e2e-personas.py
    api.py               # http/login/poll/upload helpers (from e2e-journey.py)
    asserts.py           # decimal money, status order, audit trail (from e2e-journey.py)
    report.py            # run report, native-gap list, JUnit
  flows/
    <flow_id>.py         # declares actors, persona needs, pre-roll, post-asserts

mobile/integration_test/
  flows/<flow_id>_flow_test.dart     # homeowner() / tradie() scene functions per flow
  scenes/                            # reusable scenes: login, post_job, accept_offer, chat, pay, review...
  helpers/                           # existing helpers, trimmed

web/e2e/flows/<flow_id>.mjs          # admin scene(s) for that flow (headed Chromium)
```

**Flow contract (every flow must meet all of these):**
- Runs alone: `python3 scripts/e2e/run.py booking_hourly` provisions or reuses its own minimal personas, plays, cleans up.
- **Pre-roll before recording** builds only the state the flow does not show (existing pattern from the dispute scene's `_bookedJob`), through real API routes. Recording starts after pre-roll.
- Declares which actors it needs (homeowner / tradie / admin) and starts only those, so single-actor flows record one simulator.
- Ends with post-assertions through the API (status path, decimal amounts, audit markers). A flow that plays without asserting is not done.
- Pace, captions, cursor, `--record`, `--capture-sims`, `--manifest`, `--keep-accounts`, `--cleanup`, `--only-preflight`, `--fail-fast`, `--retry`, `--timeout`, `--pace`, `--theme` all keep working from the single CLI.
- `tour` runs the flows in a fixed order on one fabric run with no duplicated scene code.

**Safety rules (from `08`, still binding):** local stack only (refuse non-localhost `FIXO_API_URL`); all transitions through real API routes, never DB writes; money is decimal strings; do not fabricate data the app cannot fetch; no new third-party dependencies without asking; anything blocked by a missing backend endpoint is documented, not worked around; do not invent admin features beyond `docs/MVP.md`.

## 4. Flow catalog

Actors: **H** homeowner (iOS sim), **T** tradie (iOS sim), **A** admin (headed Chromium). "Absorbs" lists the old tests whose assertions must move into the flow.

### 4.1 Core booking

| Flow id | Story | Actors | Absorbs |
|---|---|---|---|
| `booking_hourly` | Post hourly job (native address) -> quick match / radar -> tradie accepts offer -> check-in -> check-out -> approve itemised amount -> bank-transfer receipt -> admin verifies -> review -> payout | H T A | journey `happy-path`; `matching_test`, `job_request_test`, `job_lifecycle_test`, `payment_test`; current demo main path |
| `booking_hourly_direct` | Request a specific tradie from their profile, countdown, accept | H T | demo's current direct-request path |
| `booking_hourly_reoffer` | Tradie declines -> re-offer to the next | H T | journey `hourly-decline-reoffer` |
| `booking_hourly_no_match_hold` | 13b R3. Post with nobody eligible -> job stays open (not cancelled) -> homeowner sees the "still open" panel and gets the push/email -> staff get the alert email once -> homeowner retries (no second alert) -> a tradie becomes eligible and gets the offer, or the homeowner withdraws and reposts. Hold expiry (24 h) is time-gated, see R10 | H T A | journey `withdraw-no-match-repost` (assertions must be rewritten, see U0.5); `matching_test` no-tradie case; backend `HoldJobOpenTests` as the contract |
| `booking_project` | Post project (s362F gate visible) -> tradies submit quotes via quote sheet -> homeowner compares, "Compare quotes" -> accepts -> books | H T T | journey `competing-quotes`, `homeowner-quotes-visibility`; `v2_flows_test` accept-quote |
| `booking_project_board` | Open project board: tradie quotes without invite, suburb masking, one quote per tradie, close window, accept books | H T T | journey `open-board-quotes` |
| `booking_extra_cost` | Hourly job, mid-job: tradie adds materials / cost adjustment with evidence -> homeowner approves, rejects or tradie withdraws -> final amount includes it | H T | **new**; `v2_flows_test`; backend `/jobs/{id}/adjustments*` |
| `booking_price_change` | Project job booked at the accepted quote; tradie raises an adjustment to change the agreed price (e.g. scope grew), homeowner approves or rejects, final amount and payment reflect it. Same adjustment endpoints as `booking_extra_cost`, project job instead of hourly | H T | **new**; `v2_flows_test`; backend `/jobs/{id}/adjustments*` |
| `booking_no_show` | Booked job that started 15+ minutes ago, the homeowner reports the tradie no-show in the app (Cancel & refund); flag logged on the tradie. **Slow and opt-in** (about 17 minutes, never in `--tour` / `--all`; run it by name or with `--only`) | H T | **new**; `POST /jobs/{id}/no-show`; SPECS section 8. Decision D1, risk R4 |
| ~~`booking_dispute_refund`~~ | **Retired (D2, R5):** `MVP.md` limits the refund queue to legacy jobs and v2 handles money through cancellation fees, so there is nothing to record | | |
| `booking_review` | After Completed: rating sheet both ways, blind reviews (hidden until both submit), review appears on the public profile (`/users/:id`, `/tradie/:id`) | H T | journey review steps; `ho_review_screen` / `th_rating_sheet` coverage |
| `booking_cancel` | Cancel from each side and state (before accept, after accept, active); reason codes, no refund in v2, flag consequences | H T | journey `cancellations`; `cancellation_test` |
| `booking_dispute` | Dispute from an active job with attachments -> admin resolves to Completed or Cancelled -> blind reviews | H T A | journey `dispute-attachments-reviews`; `dispute_test`; current demo dispute branch; `disputes.spec.ts`, `refunds.spec.ts` |
| `payment_receipt_resubmit` | Receipt rejected by admin -> `AwaitingPayment` -> homeowner resubmits -> verified | H A | journey `receipt-reject-resubmit`; `payments.spec.ts` |

### 4.2 Discovery, identity, setup

| Flow id | Story | Actors | Absorbs |
|---|---|---|---|
| `homeowner_search` | Categories -> find tradie by service + address -> browse -> public profile -> direct request | H T | **new**; `v2_flows_test` request part |
| `signup_homeowner` | Real signup, MailHog OTP, onboarding, first login | H | `auth_test`; fabric signup |
| `signup_tradie` | Real signup + OTP, role selection | T | `auth_test` |
| `tradie_profile_setup` | Incomplete tradie signs in and lands on the setup checklist (`/tradie/setup`) -> each missing row opens the one wizard step (`?step=N`) -> Work (editable hours), Trades (grouped by trade, "Licence needed" tag, GST hint), Verification, Payout (business name, licence number, GST switch) -> checklist shows "Go to home" -> dashboard. The "Not verified yet" banner opens the checklist | T | Maestro `08_onboarding.yaml`; demo wizard scene; `phase5_tr_home_test.dart` banner route |
| `tradie_verification` | Tradie submits Identity, licence and insurance documents (upload via API, native gap) -> staff open the Applications queue, claim, review the readiness checklist -> approve Identity (sets verified), approve licence with board, number and future expiry, approve insurance with expiry, reject one with a code (and `other` with no note is refused) -> tradie sees the result and the reason wording, re-submits | T A | `e2e-credentials.py`; `credentials.spec.ts`; demo admin scenes; 13b A1, A3, A5, A9, A13 |
| `eligibility_gates` | 13b. Admin sets which services need a licence and insurance (Settings, Service requirements) -> a tradie with the wrong board, an expired licence or no insurance is absent from quick match, the tradie list and the open board, and the admin eligibility card shows the reason code -> after the right document is approved the same tradie appears | H T A | **new**; backend `LicenceBoardTests`, `TradieEligibility` route x gate tests as the contract; 13b F3, A2, A8, A10, D1 |
| `chat` | Two-way chat in a job, messages list, unread, live reconnect | H T | journey chat steps; `live_chat_test` + `run-live-chat.sh` |
| `change_schedule` | Propose and confirm a new schedule from the chat / job screen (`th_schedule_sheet`), tradie schedule view | H T | **new**; zero coverage today |

### 4.3 Supporting features ("and so on", all already developed)

| Flow id | Story | Actors | Absorbs |
|---|---|---|---|
| `signin_session` | Splash, sign in, wrong password, sign out, role select for a multi-role account, session restore on relaunch | H T | `auth_test`; Maestro login flows |
| `profile_settings` | Profile and settings screens (`/profile`, `/settings`), edit details, theme switch, view own public profile | H T | **new** |
| `tradie_daily` | Availability toggle, available jobs, earnings, job lists | T | **new** |
| `notifications` | Notification center, deep link from a quote / job push | H T | **new**; see `09` and `10` F5 |
| `safety_blocks_reports` | Block a user, report, effect on matching and lists | H T A | **new** |
| `admin_ops` | Admin sign-in (redirect when unauthenticated, wrong credentials), quote-window settings (staff read-only vs superadmin 1-720), overdue-payments view, audit log | A | journey `quote-settings`; `admin-quotes-settings*.spec.ts`, `auth.spec.ts`, overdue part of `payments.spec.ts` |
| `admin_payouts_refunds` | Payout queue, masked bank numbers, batches, process-payout validation (reference required), refund queue (exact 2dp, proof required) | A | `payouts.spec.ts`, `refunds.spec.ts` |
| `admin_users_flags` | Users list, flagged filter (threshold hit), user page actions, deactivate / reactivate with required note, RBAC smoke (non-staff cannot reach admin) | A | `users.spec.ts`, SPECS section 8 |
| `admin_staff_invite` | Superadmin invites staff (24 h token), staff accepts and signs in, role limits | A | **new**; SPECS section 1 |

### 4.4 Tour

`tour` runs **every flow except the opt-in `booking_no_show`** (parked flows are skipped too), in this order (`booking_no_show` keeps its place in the order for `--only`): `signup_homeowner`, `signup_tradie`, `signin_session`, `tradie_profile_setup`, `tradie_verification`, `eligibility_gates`, `homeowner_search`, `booking_hourly_direct`, `booking_hourly`, `booking_hourly_reoffer`, `booking_hourly_no_match_hold`, `chat`, `change_schedule`, `booking_extra_cost`, `booking_project`, `booking_project_board`, `booking_price_change`, `payment_receipt_resubmit`, `booking_cancel`, `booking_no_show`, `booking_dispute`, `booking_review`, `tradie_daily`, `notifications`, `safety_blocks_reports`, `profile_settings`, `admin_users_flags`, `admin_payouts_refunds`, `admin_staff_invite`, `admin_ops`. `--skip a,b` and `--only a,b` filter it; `--only booking_no_show` (with `--tour` or `--all`) adds the opt-in flow back at its position. Because the tour is long (U8.4), it records as numbered parts if needed; the order above is the contract.

### 4.5 What 13b changes in the flows above (2026-12-02)

Source: `13b_tradie_onboarding_tasks.md`. Each row is an assertion or scene that must be written into the named flow, or an old assumption that is now wrong.

| 13b change | Flow | What the flow must do |
|---|---|---|
| S1/S2 setup checklist; sign-in, sign-up, OTP and splash route `incomplete` / `action_needed` tradies to `/tradie/setup`, `waiting_for_review` / `live` to `/tradie`; failed readiness read falls back to `/tradie` | `signup_tradie`, `signin_session`, `tradie_profile_setup` | Assert the landing route per readiness state through the API (`GET /api/tradie/readiness`) and on screen |
| S3 grouped services, "Licence needed" tag, re-tick clears the rate box; GST hint (D8: rates include GST when registered) | `tradie_profile_setup` | Tick, untick, re-tick one service and see an empty rate box; read the hint |
| S4/S5/S6 one-step edit screens, editable hours, business and GST card | `tradie_profile_setup`, `profile_settings` | Open a single step from the profile row; change hours; save with empty text and see the stored value kept |
| S7 changed address that cannot be placed returns 422 `address_not_found` and saves nothing | `tradie_profile_setup` | Negative scene: unplaceable address shows the server message |
| A1 licence needs board, number, future expiry to approve; A5/D3 only an Identity review moves `isVerified` | `tradie_verification`, fabric | Approve a licence without fields -> 400; approve Identity -> verified; approve a licence alone -> verified unchanged |
| A3 Applications queue (oldest first, SLA colour, 60-minute claim, 409 when someone else holds it), reject codes, A13 `other` needs a note | `tradie_verification` | Claim, take over, reject with code only (tradie sees the standard wording), `other` with no note refused |
| A2/A10/F3 `TradieEligibility`: licence board must match, insurance enforced, radius capped by the tradie's own radius | `eligibility_gates`, `booking_hourly`, `booking_project`, `booking_project_board` | See `eligibility_gates`; assert reason codes (`not_licensed`, `no_rate_for_service`, `out_of_area`, ...) on the admin card |
| A9/A6 insurance expiry date, reminders, badge dropped on expiry | `tradie_verification`, `notifications` | Approve insurance with expiry and assert the badge; expiry itself is time-gated (R6), assert contract fields only |
| A11 payouts need a checked bank account; unchecked ones stay Pending and join a later batch; A7 bank verification action | `admin_payouts_refunds`, `booking_hourly` (payout step) | Payout of a tradie with an unchecked account is held and flagged, queue links to the application; after the check it joins a batch. The persona fabric must mark its tradies' bank account checked for flows that pay out |
| A4 audited verification override (replaces "Verify NZBN") | `admin_users_flags` | Override survives a recalculation; audit row has old/new JSON |
| R1 ranking (hours fit, responsiveness, reliability, trust, load, new-tradie boost) | `booking_hourly` | Assert order of the offered tradies against the stored snapshot, not a hard-coded winner |
| R2 "why this tradie" lines on the homeowner card; snapshot saved with each offer; admin job page "Offers" card with "Why this tradie (rule v1)" | `booking_hourly`, `booking_hourly_direct`, `homeowner_search` | Homeowner scene shows at most two lines; admin scene opens the card; an older job shows "No match details were saved" |
| R3 hold instead of cancel when nobody is eligible; `no_tradie_available` push routes to `/jobs/{id}/tradies`; staff alert email once per job | `booking_hourly_no_match_hold`, `notifications` | See that flow. Staff alert is an email: assert it in MailHog, not on a device |
| Quote accept: other *submitted quotes* stay `Declined`; other *pending quote-request offers* (no quote yet) become `Superseded` (not `Declined`, so they do not count as a reply) | `booking_project`, `booking_project_board` | Assert both: `Declined` on submitted quotes, `Superseded` on pending offers. A losing tradie cannot check in. Do not rewrite the existing "the others are Declined" quote assertion |
| Staff have no "re-run matching" button (owner decision, 13b batch 11) | `booking_hourly_no_match_hold` | Staff scenes use the existing admin cancel and re-offer screens only. Do not invent the button |
| Web unit tests (`vitest`, `npm test`, `--dir src`) now exist and run in CI | none | They are not E2E and are not absorbed or deleted (U7.3, U7.7) |

## 5. Phases

### Phase U0: Decisions and prep (no behaviour change)

- [x] **U0.1** Open items O1-O5 answered by the owner (section 7) (S)
- [x] **U0.2** Coverage map built: every test in layers B, D, E, F with the absorbing flow. See Appendix A. Nothing is deleted in later phases unless it has a row there (S)
- [x] **U0.3** SPECS read; rules each flow must assert recorded in Appendix B (S)
- [ ] **U0.4** **Owner action.** Record a baseline: owner runs `scripts/run-e2e.sh FABRIC` and `python3 scripts/e2e-demo.py --only-preflight` and pastes pass/fail. Needed so regressions are attributable (S)

- [x] **U0.5** **13b blocker, found 2026-12-02.** Code fixed 2026-12-02; **run green 2026-12-02** on the owner's machine: `run-e2e.sh FABRIC` PASS (personas, 10 journey scenarios, web spec; mobile skipped without `E2E_DEVICE`), `e2e-credentials.py` 32/32, `cd scripts && python3 -m unittest discover -s e2e/tests -t .` 27 tests. The run surfaced three more fixes, all committed with this tick:
  - The local DB was 6 migrations behind (`NormalizeTradieTradeType` … `JobMatchingExhausted`); applied with `dotnet ef database update`. The API container also needed `docker compose restart api` — `dotnet watch` hot reload refused the 13b edits (`ENC0046`/`ENC0021`) and kept serving the old build.
  - `e2e-personas.py`: `DEMO_ADDRESS` ("…Auckland CBD, Auckland 1010") never resolved — the LINZ lookup ANDs every token against `full_address`, which has no "CBD" suburb or postcode — so `PUT /profile` 422'd under the 13b geocode gate. Now "1 Queen Street, Auckland Central, Auckland". Personas also `POST /profile/availability {available:true}` after provisioning: `PUT /profile` sets `IsAvailable` but not `LastSeenAtUtc`, which is what presence reads as online.
  - `e2e-journey.py`: `checkin_tradie()`/`login_tradie()` stamp presence (3-minute grace) at every tradie login and again before each direct `POST /jobs/{id}/request`; without it `OfferService` answers `tradie_unreachable`.
  - `backend/Services/AdminService.cs`: the `ReviewedCredentialDto` initializer dropped `SubmittedAtUtc` and the four licence fields, so credential review responses returned `"licenceBoard": null` while the row persisted correctly — caught by the new "board stored upper case" assertion. Real API bug, fixed.
  What changed in the original fix, each confirmed against the backend code:
  - `scripts/e2e-personas.py` now uploads an `Identity` document and approves it (only that sets `isVerified`, D3). It reads the service's rules from `GET /admin/services` (the tradie-facing catalog has no board) and, only when the service needs them, approves a `License` with `licenceBoard` (the service's board; `PGDB` if the service names none), `licenceNumber` and a future `licenceExpiresOn` (A1), and an `Insurance` with an expiry (A9). It also sets weekly hours Mon-Sun 08:00-18:00 (`POST /tradie/schedule`), writes payout details and then has staff check the bank account (`POST /admin/applications/{userId}/bank-verification`, A7; it must come after the PUT because a later bank edit clears the check), and finally requires `GET /tradie/readiness` to say `live`, otherwise provisioning stops. The manifest gains `serviceGates` and per-persona `credentials`, `licenceBoard`, `bankVerified`, `readiness` (still `schemaVersion` 1, additive; `credentialId` now names the Identity document). `lib/fabric.py` inherits this; `check_fabric` now also warns on a reused manifest that is not `live` or whose bank account is unchecked.
  - `scripts/e2e-credentials.py` seeds Identity, License, Insurance and Certification, and asserts the 13b rules: Identity approval verifies; a bare licence approval is a 400, an expired one is a 400, a full one is 200 with the board stored upper case and verification unchanged; a code-only rejection works; `other` with no note and an unknown code are 400; the DB rule is now "verified iff an approved Identity exists".
  - `scripts/e2e-demo/admin_pov.mjs`: the credential scene approves the demo Certification and rejects the demo Insurance, because approving an Insurance or License now opens a dialog that needs an expiry date.
  - `scripts/e2e-journey.py` `withdraw-no-match-repost`: new step asserts the job is still `Requested` (held open) after matching ran out, then the existing withdraw step runs. The stamp is not on any DTO, so the API cannot assert it directly; the alerts and the 24 h expiry belong to `booking_hourly_no_match_hold` (U4.8).
  - **Correction to this file's earlier finding:** `competing-quotes` was *not* stale. `Superseded` is the new state of *pending quote-request offers* (`OfferResponse`) when a quote is accepted (`QuoteService.AcceptQuoteAsync`). The other *submitted quotes* are still `Declined` (`QuoteStatus` has no `Superseded`), so the journey's assertion at the "the others are Declined" step stays as it is. Flows must assert `Declined` for submitted quotes and `Superseded` only for offers that never produced a quote; rows 4.5 and Appendix B and U4.3 are worded accordingly.
  - Not changed here, still stale for U7: `web/e2e/credentials.spec.ts` approves the first queue row by UI, which is a licence or insurance row on some stacks and now opens the dialog; it is absorbed by `tradie_verification` (A.3).

### Phase U1: Extract the shared lib (behaviour-preserving)

- [x] **U1.1** Create `scripts/e2e/lib/` and move signal server, Show/timeline, captions, `--record`, `--capture-sims`, simulator handling, fabric provisioning and report writing out of `e2e-demo.py` unchanged (M). Done: `lib/{api,asserts,stage,sims,fabric,report}.py`. Small deliberate changes: `pick_simulators` takes udids instead of `args`; `provision_fabric` takes persona counts (defaults = old demo); `start_recording`/`stop_recording`/`start_signal_server` extracted from `main()`; `fabric.record_job` replaces the demo's dependency on `e2e-journey.py`. Not moved yet (belongs with the U2 CLI): simulator build-with-timeout, `preflight`, and the demo-only `prepare_fabric`
- [x] **U1.2** Move API helpers and decimal/status/audit assertions out of `e2e-journey.py` into `lib/api.py` and `lib/asserts.py` (M). `e2e-journey.py` now imports them (scenarios untouched); `write_junit` moved to `lib/report.py`. Bug fixed on the way: the journey's `--timeout` never reached `poll()` (default bound at definition time); `lib.api.set_poll_timeout` makes it work, covered by a test
- [x] **U1.3** Re-point `e2e-demo.py` to the lib; owner confirms the current demo still plays identically (M). Owner ran it: preflight PASS, `--single-flow` PASS (25 scenes, 8m28s), `e2e-journey.py --scenario all` PASS (10 scenarios on a fresh manifest). The admin payout scene timed out because `admin_pov.mjs` used the stale selector `#payout-transfer-reference` (`<Field>` generates the id now); fixed to a label locator. Pre-existing, not caused by the refactor. **Re-check on the next demo run** that the payout and later admin scenes play. Also fixed by the owner's run: persona cleanup 415 (deactivate needs a `reason` body) and stale superadmin defaults (`admin@tradiehunter.nz` / `Admin1!TH`)
- [x] **U1.4** Confirm no new dependency (stdlib only stays true) (S). Confirmed: lib and its tests import stdlib only. Self-tests: `cd scripts && python3 -m unittest discover -s e2e/tests -t .` (15 tests, no stack needed)

### Phase U2: Flow contract and the single CLI

- [x] **U2.1** Define the flow descriptor (id, title, actors, persona needs, pre-roll, scenes, post-asserts, dependencies) and the registry (M) — `scripts/e2e/lib/flow.py` (`Flow`, `PersonaNeeds`, `FlowContext`) and `scripts/e2e/flows/__init__.py` (`TOUR_ORDER`, `REGISTRY`, `register`, `resolve_flows`, auto-discovery)
- [x] **U2.2** Write `scripts/e2e/run.py` with `<flow>... | --all | --tour | --list`, carrying over every flag listed in section 3 (M)
- [x] **U2.3** Per-flow persona sizing: each flow asks the fabric for the minimum (`--homeowners N --tradies N --staff 1|2`). Reuse via `--manifest` still works (S) — `PersonaNeeds.merge`, `load_manifest(..., required_roles, min_counts)`, `check_fabric(..., required_roles)`, and `sims.pick_simulators_for`
- [x] **U2.4** Dart side: split `demo_tour_test.dart` into `integration_test/scenes/` and a dispatcher selected by `--dart-define=FLOW=<id>` plus `FIXO_PERSONA`. Keep the `__DEMO_DONE__` marker (L) — `mobile/integration_test/scenes/{api,auth,chat,dispute,job,payment}_scenes.dart` and `mobile/integration_test/flow_runner_test.dart` (`flutter analyze` clean; `demo_tour_test.dart` kept intact until U3/U7)
- [x] **U2.5** Web side: split `admin_pov.mjs` into scene modules under `web/e2e/flows/` (M) — `web/e2e/flows/_lib.mjs`, `web/e2e/flows/run.mjs`, `web/e2e/flows/scenes/{auth,credentials,payments,ops}.mjs`, and `web/e2e/flows/demo_tour.mjs` (`node --check` clean). `scene()` now fails the flow on error unless `{ fallbackReason }` is explicitly declared

### Phase U3: Port the existing demo into flows

- [x] **U3.1** `booking_hourly_direct` (current direct-request path) running end to end through the new CLI (M) — implemented (`scripts/e2e/flows/booking_hourly_direct.py`, `directRequestTradie` in `mobile/integration_test/scenes/job_scenes.dart`, `flow_runner_test.dart`, unit tests); `unittest` (36 tests), `flutter analyze`, and API/MailHog preflight pass; live two-simulator run PASS 2026-12-02 (231s, job 135). Note: job creation stamps `Requested` without a history row, so post-asserts check the `Requested -> Booked` transition pair, not a `Requested` `toStatus` entry
- [x] **U3.2** `booking_dispute` (current dispute branch, plus the journey's attachments and blind reviews) (M) — live two-simulator + admin run PASS 2026-12-02 (344s, job 140). Exposed and fixed a real contract bug: web admin sent `{outcome}` to `POST /admin/disputes/{id}/resolve` but the backend only accepted `{action}`, so every resolution 400'd; `ResolveDisputeRequest`/`ResolveDisputeAsync` now accept `Outcome` (`None`/`NoRefund` resolve; `FullRefund`/`PartialRefund` return 400 until the refund queue lands in U4.7) and stamp the `Disputes` row. Also fixed homeowner review submit in tests (button is `Submit review`, tapped by key `submit_review_button`)
- [x] **U3.3** `tradie_profile_setup` and `tradie_verification` from the current wizard and admin credential scenes (M) Per 13b the flow now covers the setup checklist route, one-step edit screens, grouped rates with the GST hint, and the Applications queue, licence and insurance approval fields and reject codes (section 4.5). Depends on U0.5. Live runs PASS 2026-12-02: `tradie_profile_setup` 276s (checklist -> step edits -> `waiting_for_review` -> dashboard banner), `tradie_verification` 158s (Applications claim/take-over, Identity/License approve, Insurance reject code -> re-submit -> approve -> bank check -> `live`). Fixes found live: `e2e-personas.py` now accepts `--homeowners 0` (H0/T0 flows); fresh tradies start with all days off so the scene enables Monday deterministically; post-assert profile field is `isGstRegistered`; rates endpoint is `POST /tradie/rates` (a silent `PUT` 405 left `trades_rates` missing and blocked `live`); admin credential rows are scoped by `div.card-body > div.stack` + `span.badge`; readiness/`Rejected` asserts poll via `Demo.until` (real network fetch outruns `pumpFor`).
- [x] **U3.4** `tour` reproduces today's full demo from composed flows. Owner compares against a recording from U0.4 (M) Live run PASS 2026-12-02: `run.py --tour --fail-fast` composed the 4 registered flows in contract order (`tradie_profile_setup`, `tradie_verification`, `booking_hourly_direct`, `booking_dispute`), provisioned H1/T1/S2 fresh personas, wrote per-flow reports, and finished 4/4 in 986s. `TourCompositionTests` pins order, merged `PersonaNeeds` (H1/T1/S2) and actor set. Owner U0.4 baseline comparison still pending.

### Phase U4: Booking flows

- [x] **U4.1** `booking_hourly` with native address (LINZ) and quick match / radar. Verify the radar scene and the previous "seeded tradie gets the offer" issue: the flow must ensure only fabric tradies are available to match (L) Add the 13b R1/R2 assertions: offered order matches the saved snapshot, the homeowner card shows at most two reason lines, and the admin Offers card opens (section 4.5). Fabric tradies need a checked bank account for the payout step (U0.5). — Live PASS 2026-12-02 (job 145, 442s; also green inside the composed run, job 172). Fixes found live: admin payout queue is paged oldest-first and mixes `Scheduled` rows, so `processJobPayout` now pages forward until the row appears; post-asserts verify the payout via `/tradie/earnings` (`earnedNet`/`processedNet`) because processed payouts leave `/admin/payouts/pending` and no all-payouts read endpoint exists. Job creation still uses the documented API fallback (`LINZ_API_KEY` unset locally); receipt upload via API (native picker gap).
- [x] **U4.2** `booking_hourly_reoffer` (S) `withdraw-no-match-repost` moves out of this flow to U4.8; do not keep its old "cancelled at once" assertion. — Live PASS 2026-12-02 (job 146; also green in the composed run, job 173). One documented fallback: direct re-request sent via API when `request_this_tradie_button` was not tappable.
- [x] **U4.3** `booking_project` including the tradie quote sheet and the s362F boundary (L) Losing *submitted quotes* stay `Declined`; pending quote-request offers with no quote become `Superseded` (13b, see U0.5 correction). Insurance and licence gates apply to quoting (A10, A2). — Live PASS 2026-12-02 (job 152; also green in the composed run, job 175). Fix found live: the quote sheet's action is `quote_submit_button` ("Send quote") — the scene tapped the h2 title text and silently skipped submission; `tradieSubmitQuote` now taps the key and verifies the quote row exists via the API before trusting the UI path, and `homeownerAcceptQuote` polls for quotes before picking the winner.
- [x] **U4.4** `booking_project_board` (M) — Live PASS 2026-12-02 (job 158; also green in the composed run, job 180). Fix found live: board listing endpoint is `GET /tradie/available-jobs` (not `/jobs/available`); suburb-masking assert now checks `suburb` present and no address keys on `AvailableJobDto`.
- [x] **U4.5** `booking_cancel` across states and both sides (M) — Live PASS 2026-12-02 (job 169; also green in the composed run, job 185). Fix found live: `StateError: Cannot use "ref" after the widget was disposed` — five homeowner screens read `themeModeProvider` inside modal-bottom-sheet builders that can outlive the State; the read is now hoisted before `showModalBottomSheet` (`ho_booked_screen`, `ho_quotes_screen` ×2, `ho_extra_cost_screen`, `ho_review_screen`, `ho_review_completion_screen`). Cancel confirmations still fall back to API when sheet taps miss.
- [x] **U4.6** `payment_receipt_resubmit` (S) — Live PASS 2026-12-02 (job 161; also green in the composed run, job 183): admin rejects blurry receipt with reason -> homeowner resubmits -> admin verifies.
- [x] **U4.7** `booking_no_show` and `booking_dispute_refund` (M) — **Resolved 2026-12-03 (U6.7 T8.4, D1, D2); live-verified 2026-12-03.** **`booking_no_show` unparked as a slow, opt-in flow** (new `Flow.opt_in`; excluded from `--tour` / `--all`, run with `python3 scripts/e2e/run.py booking_no_show` or `--only`). **Live-verified 2026-12-03** after fixing `reportNoShow` to send `cancelJob` (the app sent `{action}`, which the backend ignores, so `CancelJob` was always false). Pre-roll: hourly `SpecificDate` job starting 120 s ahead (create only needs a future start), direct request, tradie accepts, fails by name if booking finished after the start; it never edits the start into the past. Homeowner scene: no-show action absent before the window, waits until start + 15 min + 60 s margin (published as `no_show_open_at_utc`, progress noted every 2 minutes), reopens the job, taps Report no-show then Cancel & refund. Tradie scene watches the same job end Cancelled. Post-asserts: Cancelled for both sides, Booked -> Cancelled in the history, one open `RepeatNoShow` flag on the tradie naming the job, a second report refused, no refund queued (v2). Mobile scenes in `integration_test/scenes/u8_no_show_scenes.dart`, registered in `flow_runner_test.dart`; **not compiled or run here (no Flutter in the sandbox)**. Differences from the subplan: the app has no reason field (only Reassign / Cancel & refund), so the scene chooses Cancel & refund; the tradie-side report and Reassign are not exercised; the cancel reason code is not asserted because no job DTO exposes it. **`booking_dispute_refund` retired as out of scope (R5):** `MVP.md` says the refund queue is "legacy flow only" and v2 uses cancellation fees; the flow file, its tour entry and the parked-flow test are removed. **Backend bugs found, recorded only (D7), not fixed:** (1) `POST /jobs/{id}/no-show` does not enforce the 15-minute window; only the app hides the action before then. (2) `PUT /jobs/{id}` accepts a past `ScheduledStartUtc`, because the edit route skips the future-date check the create route has.
- [x] **U4.8** `booking_hourly_no_match_hold` (13b R3): no eligible tradie, hold stamped, homeowner panel and push, one staff alert email in MailHog, retry sends no second alert, eligible tradie then clears the stamp. The 24 h expiry is not waited for (R10): assert that the job is still `Requested`, the homeowner's `no_tradie_available` push/notification and the single staff email (the stamp is on no DTO). Staff scenes use existing screens only (M) — Live PASS 2026-12-02 (job 149; also green in the composed run, job 174). Fixes found live: there is no user-facing notifications REST endpoint, so the homeowner notice is asserted via its push-fallback email in MailHog (personas have no device tokens); staff alerts fan out to every active staff recipient, so the "exactly one" check counts mail to the flow's staff persona scoped by `job {id}`/`/jobs/{id}` and asserts the count is unchanged after a match retry (dedup on `job:{id}`).

### Phase U5: New-coverage flows

- [x] **U5.1** `booking_extra_cost`: confirm what the mobile screens expose first (`ho_extra_cost_screen`, `tr_extra_cost_page`); script approve, reject and withdraw paths with evidence (L) — **Live PASS 2026-12-03** (`scripts/e2e/flows/booking_extra_cost.py`, `u5_scenes.dart`, `flow_runner_test.dart`). `TrExtraCostPage` has no evidence picker UI and no dedicated adjustment-evidence upload endpoint exists, so evidence attachment stays a documented gap. Fixed missing `checked_out` signal in `_bookingExtraCostTradie`.
- [x] **U5.2** `booking_price_change` (project job, adjustment raises the price, approve and reject paths) and `booking_review` (M) — **Live PASS 2026-12-03** (`scripts/e2e/flows/booking_price_change.py`, `scripts/e2e/flows/booking_review.py`, `u5_scenes.dart`, `flow_runner_test.dart`). Fixes found live: `_bookingPriceChangeHomeowner` now creates a valid project job (`hours: 1`, `QuoteRequest` offer) and approves to `AwaitingPayment` (no admin actor); `_bookingPriceChangeTradie` emits `checked_out`; `completedHourlyJob` fetches `/jobs/{id}/payment` with homeowner token and reads `paymentId`.
- [x] **U5.3** `homeowner_search` (M) — **Live PASS 2026-12-03** (`scripts/e2e/flows/homeowner_search.py`, `u5_scenes.dart`, `flow_runner_test.dart`). Exposed and fixed a real app bug in `mobile/lib/repositories/jobs_repository.dart`: `requestTradie()` POSTed to legacy `/api/jobs/:id/requests` (404) instead of `/api/jobs/:id/request`; also added missing `offer_accepted` signal in `_homeownerSearchTradie`.
- [x] **U5.4** `change_schedule` (M) — **Live PASS 2026-12-03** (`scripts/e2e/flows/change_schedule.py`, `u5_scenes.dart`, `flow_runner_test.dart`). Fixes found live: `ApiHelper.proposeSchedule` now sends `proposedDateUtc` ISO instant; `change_schedule.py` asserts `scheduledStart`.
- [x] **U5.5** `chat` including messages list and reconnect; fold `run-live-chat.sh` (M) — **Live PASS 2026-12-03** (`scripts/e2e/flows/chat.py`, `u5_scenes.dart`, `flow_runner_test.dart`; `run-live-chat.sh` deletion deferred to U7.5). Exposed and fixed a real resilience bug in `mobile/lib/viewmodels/chat_viewmodel.dart`: `_deliver()` now enforces a 15s timeout on `sendMessageViaHub` and falls back to `sendMessageViaRest`. Also updated `chat.py` for `{messages: [{content}]}`, gated `msg1_sent`/`msg2_sent` on server persistence (`hasChatMessage`), and added screen re-entry retry on reconnect.
- [x] **U5.6** `signup_homeowner`, `signup_tradie` with real OTP via MailHog (M) `signup_tradie` also asserts the readiness routing from section 4.5. — **Live PASS 2026-12-03** (`scripts/e2e/flows/signup_homeowner.py`, `scripts/e2e/flows/signup_tradie.py`, `ApiHelper.fetchMailhogOtp`, `u5_scenes.dart`, `flow_runner_test.dart`).
- [x] **U5.7** `eligibility_gates` (13b): needs two fabric tradies, one with the wrong board or no insurance and one fully eligible, and an admin scene on Settings, Service requirements. Restore each service's requirements on exit, because the setting is global (L) — **Live PASS 2026-12-03** (`scripts/e2e/flows/eligibility_gates.py`, `web/e2e/flows/eligibility_gates.mjs`, `flow_runner_test.dart`; restores `PUT /admin/services/{id}/requirements` in `finally`).

### Phase U6: Supporting flows

- [x] **U6.1** `tradie_daily` (M) — **Redone 2026-12-03**: pre-roll re-stamps tradie presence before each direct request (the 3-minute grace can lapse during the long pre-roll and `OfferService` answers `tradie_unreachable`); the Done/All filter chips are now asserted (the completed fixture job must show under Done) instead of skipped when missing; every route/API fallback records a run note; earnings fields must parse as non-negative decimals. Implemented (`scripts/e2e/flows/tradie_daily.py`, `mobile/integration_test/scenes/u6_scenes.dart`, `flow_runner_test.dart`). Pre-roll builds a Booked hourly job, a Completed hourly job (full v2 lifecycle + staff-verified receipt, so earnings show real money) and an open-board project job via real API routes. **Live PASS 2026-12-03.**
- [x] **U6.2** `notifications` (M; depends on `09` and the `10` F5 deep-link fix, otherwise document the gap) **Redone 2026-12-03**: inbox filter chips and row taps are now asserted, and the scene no longer implies a row tap navigates (it only marks the row read; the push tap routes, which the scene resolves with `routeForMessage`). Also covers `no_tradie_available` routing to `/jobs/{id}/tradies` and `licence_expiring` / `licence_expired` routing to the documents step (13b A12). The expiry reminders themselves are time-gated (R6). — Implemented (`scripts/e2e/flows/notifications.py`, `web/e2e/flows/notifications.mjs`, `mobile/integration_test/scenes/u6_notification_scenes.dart`). **Live PASS 2026-12-03.** Native gap: simulators run with `FIXO_DISABLE_PUSH` and the inbox is client-side only, so mobile scenes feed the inbox via `ThNotification.fromRemote` and resolve taps via `routeForMessage` using backend-shaped payloads with real job ids; real signals asserted instead: staff bell rows (`GET /admin/notifications`, credential upload) and MailHog (`no_tradie_available` homeowner email + one staff alert). App gap recorded: `account` notices (credential/licence) show under the "Jobs" label, no Account chip.
- [x] **U6.3** `safety_blocks_reports` (M) — Implemented (`scripts/e2e/flows/safety_blocks_reports.py`, `web/e2e/flows/safety_blocks_reports.mjs`, `mobile/integration_test/scenes/u6_safety_scenes.dart`, `flow_runner_test.dart`, `SafetyFlowTests`). **Live PASS 2026-12-03** after fixing the scene: `Demo.tapText`'s 3 s post-tap beat outlived the 3 s `THNotice`, so Report/Block are now tapped without the beat and polled immediately. Homeowner opens the job's tradie list, the tradie's public profile, reports (reason typed in the dialog) and blocks through the real menu and dialogs; the tradie then disappears from the list and the homeowner's open-board project disappears from the tradie's board (both directions). Staff find the tradie in Users, read the Abuse flag (counter 3, `ThresholdHit`) and resolve it. Pre-roll sends two earlier reports by API so the on-screen report is the third (the backend counts reports per reported user, not per reporter). Post-asserts: `GET /profile/blocks`, list and board exclusion, the direct-request refusal is `tradie_unreachable` and never mentions a block, flag note carries the typed reason and is resolved, then unblock and re-check so the fabric is clean for later flows (pre-roll also clears leftovers, because post-asserts do not run when a scene fails). **Gaps recorded, not worked around:** (1) the admin "Flagged accounts only" checkbox sends `flaggedOnly` but `GET /api/admin/users` has no such parameter, so it filters nothing; the scene finds the user by search instead and U6.4 `admin_users_flags` must decide on it; (2) the chat safety menu (report/block inside a conversation) is not driven here, it shares the repository calls and stays with `chat`; (3) the Abuse flag status badge renders the raw word `ThresholdHit` in a neutral tone.
- [x] **U6.4** `admin_ops`, `admin_users_flags`, `admin_payouts_refunds`, `admin_staff_invite` (L) — **All four implemented 2026-12-03; live PASS 2026-12-03** (run together in one batch, stack left clean). Shared admin helpers (`superadmin_token`, MailHog invite helpers, `http_form`, `ctx.superadmin` / `signOut` / `apiRequest`, `visitPage`) and the `flaggedOnly` backend fix (`dotnet test`, restart the API) are in. **`admin_users_flags`:** throwaway accounts, flagged filter, flag card, eligibility reason codes (A8), manual verification on/off (A4), resolve flag, deactivate/reactivate with note, `/403`. **`admin_ops`:** sign-in guard and wrong credentials, quote settings (staff read-only, superadmin saves, 1-720 on client and server), overdue payments, audit log diff; Settings, Service requirements and `service.requirements` (D1) as a run note. Quote windows restored in the scene `finally` and post-asserts (R11). **`admin_payouts_refunds`:** pre-roll completes an hourly job by real routes, then clears the bank check with a bank-number edit (`PUT /profile`, A7); scenes cover the queue row ($x.xx, last four digits, held-from-batches note, A11), the link to the application, staff confirming the account, the empty-reference block and processing, batches and refunds. Bank check restored by the pre-roll on its own failure, the scene `finally` and post-asserts (which also restore the original number). Post-asserts: payout left the queue (re-process 404), `pendingNet`/`processedNet` move by exactly the net, gross = `finalAmount`, commission on labour only, 400/404 contracts for payout, refund (multipart) and batch routes. **`admin_staff_invite`:** superadmin invites a throwaway `e2e.staff.<stamp>@fixo.test` by API (pre-roll), token from MailHog; scenes: invited account in Users (Staff, Inactive), sign-in refused before accept, accept by API, new staff signs in to `/dashboard`, Quotes save refused. Post-asserts: sign-in works after accept, token reuse 400, new staff `PUT` quote settings and invite 403, duplicate invite 409, invalid email 400, deactivated and unable to sign in after cleanup (cleanup also from the web module on scene failure and the pre-roll on its own failure). **Parked:** refund processing with proof (no v2 route creates a refund, R5); batch completion with members (Hangfire `PayoutBatchJob` only). **Gaps recorded, not worked around:** (1) no staff invite screen in `web/src` (the invite step stays API-only; the set-password page is now built, **U6.7 T8.2**); (2) the invite email's activation link points at `/staff/activate?token=`, which had no route (**fixed by U6.7 T8.2**: the page exists and the flow accepts the invite through it); (3) inviting wrote no audit row, recorded as a run note (**fixed by U6.7 T8.1**: `staff.invite` / `staff.activate`; the flow's assert follows in T8.2); (4) before accept, sign-in answered "Account is deactivated.", which misdescribes a pending invite (**fixed by U6.7 T8.1**: 401 `invite_pending`; the flow's assert follows in T8.2). **O-T3** (quote validity honoured, not retroactive) is **closed**: decided D3 and implemented in `booking_project` by U6.7 T8.3 (see A.1).
- [x] **U6.5** `signin_session` and `profile_settings` (M) — Implemented (`scripts/e2e/flows/{signin_session,profile_settings}.py`, `mobile/integration_test/scenes/u6_session_scenes.dart`, `scripts/e2e/tests/test_u65_flows.py`). **`flutter analyze` clean; live PASS 2026-12-03.** Gaps recorded: role select follows only a new Google sign-in (R7) and an account holds one role; "relaunch" re-runs the splash boot over the stored token, not a process restart; homeowners have no in-app link to their own public profile.
- [x] **U6.6** Gap sweep: walk every route in `mobile/lib/router/app_router.dart` and every `web/src` admin page, list any screen no flow visits, and add a flow or scene for it. Record the result as an appendix (S) — **Sweep recorded in Appendix D (2026-12-03); mobile gaps closed in code. Live PASS 2026-12-03.** U6.4 admin rows re-checked 2026-12-03: every `web/src` admin route now has an owning flow (Appendix D).

### U6.7 Follow-ups (subplan "U6 follow-ups", decisions D1 to D7, 2026-12-03)

Each task is pushed on its own. Live runs and tests are the owner's.

- [x] **T8.1** Backend: invite audit and the pending-invite message (S, D5, D6) — **Implemented, not run** (`dotnet test` pending owner, then restart the API). `InviteStaffAsync` writes `staff.invite` (entity: the new user; new values: id, email, role, `Resent`; actor: the superadmin, now passed from the controller) for both a new and a re-sent invite. `SetStaffPasswordAsync` writes `staff.activate` (actor: the invitee, since the emailed token authorises the call). `AuthController.Login` and `AdminLogin` answer 401 `{code: "invite_pending", message: "This invite hasn't been accepted yet. Use the link in your invite email."}` for an inactive Staff/Superadmin account with no password hash; `AdminLogin` checks this before the verify-email and deactivated answers (the web console signs in through it, and a pending invitee is also unverified). A deactivated account, or a deactivated non-staff account with no password, keeps "Account is deactivated.". Tests in `AdminUserManagementTests`: invite audit (actor, entity, role), re-sent invite audit, no row for refused invites, activate audit, no row for a failed activation, the pending-invite classification and message.
- [x] **T8.2** Web page `/staff/activate` and `admin_staff_invite` accepts through it (M, D4) — **Implemented; web tests and build run in the sandbox, flow not run live.** `web/src/features/auth/pages/StaffActivate.tsx` is a public route (`/staff/activate?token=`) in the sign-in layout and design system: email, new password, confirm; client checks (email shape, 8+ characters, passwords match) in `features/auth/lib/staffActivate.ts`; `POST /admin/staff/set-password`; on success a confirmation with a link to `/login`; the backend's 400 message (or FluentValidation messages) appears in an error banner; a link with no token shows a banner and disables submit. The email carries only the token, so the page asks for the email. Tests: `staffActivate.test.ts` (validation, request body, error mapping) and `StaffActivate.test.tsx` (renders, blocks a mismatch and a short password without calling the API, submits and links to /login, shows the server error). This adds dev dependencies `jsdom`, `@testing-library/react`, `@testing-library/user-event` and `@testing-library/dom` (the web project had no component-test tooling); the jsdom environment is opted into per file, so the existing tests are unchanged. `admin_staff_invite`: the pre-roll asserts the email links to `/staff/activate` and that both `/auth/login` and `/auth/admin-login` answer 401 `invite_pending` with the message; `signin_before_accept` asserts the alert text; `accept_invite` opens the emailed path, shows a mismatched confirmation refused, activates, and follows the link to /login; the post-asserts require one `staff.invite` row (actor: superadmin) and one `staff.activate` row (actor: the invitee) instead of the run note. `adminLoginRejected` takes an optional `alertText` and `caption`.
- [x] **T8.3** Quote validity checks in `booking_project`; close O-T3 (M, D3) — **Implemented, not run live** (stack-free tests only; live run of `booking_project` pending owner, needs the superadmin). The pre-roll fails by name without a superadmin (`superadmin_token`), reads the original windows, and has the superadmin set `ValidityHours` to a distinctive value that differs from the current one (97, else 98); the board window is never touched. The scenes' quotes are therefore created under it. Post-asserts: both submitted quotes (winner and loser) have `validUntilUtc` = `createdAtUtc` + that many hours (5 minute tolerance for the two separate server clock reads); the setting is changed again (25, else 26) and the existing quotes' `validUntilUtc` must be identical (not retroactive); the first s362F case then creates a new quote that must follow the new value. Restore (R11) happens in the pre-roll on its own failure, in a `finally` around the post-asserts, and in a new generic `Flow.cleanup` hook that `run.py` calls at the end of every run, pass or fail, so a failed scene or a timeout (no post-asserts) cannot leave the global window changed; a restore that did not take fails by name. A restore is skipped when the windows already match, so a clean run writes no extra audit rows. New shared helpers in `lib/asserts.py`: `parse_utc` (handles `Z` and 7-digit fractions), `quote_validity_hours`, `other_than`. Tests: `test_u67_flows.py` (helpers, tolerance, not-retroactive check, pre-roll, pre-roll failure restore, missing superadmin changes nothing, post-assert failure restores without masking the error, cleanup restores or does nothing). Not covered stack-free: the `run.py` finally path itself and the live quote timestamps. **O-T3 closed:** the journey `quote-settings` scenario is now fully absorbed and may go at U7.
- [x] **T8.4** Unpark `booking_no_show` as opt-in; retire `booking_dispute_refund`; record the D7 backend bugs (M, D1, D2, D7) — **Implemented, not run live** (see U4.7 above for the detail). Owner: `python3 scripts/e2e/run.py booking_no_show` once on its own (about 17 minutes) and the Flutter side with it. Stack-free tests: opt-in resolution (tour, all, `--only`, parked stays parked), pre-roll, pre-roll failure when booking is late, post-assert failures. **U7.3 follow-up:** delete the processing tests in `refunds.spec`; `admin_payouts_refunds` keeps the empty-state and 400/404 checks.
- [x] **T8.5** Tests and checks for the new helpers (S) — **Done 2026-12-03.** `scripts/e2e/tests/test_u67_flows.py` covers every new pure helper and cleanup path from T8.3 and T8.4 (timestamp and window helpers, `booking_project` pre-roll / restore / cleanup, opt-in flow resolution, `booking_no_show` pre-roll and post-asserts) and, added here, `run_single_flow` calling `Flow.cleanup` after a failed run without masking the run's error. Checks run: `python3 -m unittest discover -s e2e/tests -t .` from `scripts/` (132 tests, OK), `node --check` on every tracked `.mjs` (OK), `run.py --list`. Not run: any live flow, `dotnet test`, `npm test`/`build` (T8.2 ran its web tests in the sandbox), Flutter analyse/test.

### Phase U7: Fold, retire, clean up

- [x] **U7.1** For each row of the U0.2 coverage map, confirm the absorbing flow asserts the same thing. Owner signs off the map (M) — **Signed off by the owner 2026-12-03.** Condition: the owner runs `python3 scripts/e2e/run.py booking_hourly` (or `--tour`) for the new `Completed -> Done` stepper scene; if it fails, that one row reopens and is fixed forward. Every absorbing flow is now live PASS (U3 to U6, 2026-12-02/03), and the sources of every row have been deleted (U7.2, U7.3, U7.5). Caveat for the sign-off: `booking_hourly`'s new stepper scene (Completed -> Done) is not live-run yet, and Booked, InProgress, AwaitingConfirmation and Cancelled active-step checks remain only in `web/e2e/checks/job-progress.spec.ts` (`booking_cancel` has no admin actor).
- [x] **U7.2** Delete layer D suites that are fully absorbed; keep `helpers/` only as used by flows. Remove `persona_fabric_test.dart` when `FABRIC`-equivalent coverage exists in flows (M) — Done 2026-12-03. Deleted `cancellation`, `dispute`, `job_lifecycle`, `job_request`, `live_chat`, `matching`, `payment`, `persona_fabric`, `v2_flows`, `demo_tour` and `auth_test.dart` (absorbed by `signin_session` and `signup_*`, live PASS). Every helper stays (flows and the capture suites use them; `fixture_helper` is imported by `api_helper`). Not compiled here (no Flutter).
- [x] **U7.3** Delete absorbed Playwright specs and `.maestro/`; keep `playwright.config`, `fixtures/auth.setup.ts` if flows use them (S) Do not touch `web/src/**/*.test.ts` or `vitest`: they are unit tests (`npm test`, `--dir src`), not Playwright. — Done 2026-12-03. Deleted `persona-fabric`, `disputes`, `auth`, `users`, `payouts`, `payments`, `refunds`, `credentials` (its empty-state test only asserted "no JS crash", dropped; O6), `admin-quotes-settings` and `-staff` specs, `fixtures/superadmin.setup.ts` and `.maestro/`. `playwright.config.ts` lost the `setup-superadmin` and `chromium-superadmin` projects. Kept in `web/e2e/checks/`: `responsive` and `job-progress` (O6). `fixtures/auth.setup.ts` stays (checks and `admin-shots.mjs` use `.auth/staff.json`). **Left for the owner:** the `maestro` entries in `mcp.json`, `.agent/mcp_config.json`, `.agents/mcp_config.json`, `opencode.json` and `docs/ai/AI-TOOLING.md` (MCP configs, need the owner's OK). Not run (`playwright test --list` and `npm` unavailable here).
- [x] **U7.4** Move `web/e2e/responsive.spec.ts` next to the capture suites, or park with a reason (S) — Done on branch `e2e/u7`: moved to `web/e2e/checks/responsive.spec.ts` per the O6 recommendation. `playwright.config.ts` needed no change (its `testMatch` regex still matches). Not run locally.
- [x] **U7.5** Retire `scripts/run-e2e.sh`, `run-live-chat.sh`, `e2e-journey.py`, `e2e-demo.py`, `e2e-credentials.py` after grep shows no remaining references (docs, CI, other scripts). Leave a one-line shim for `e2e-demo.py` that forwards to `run.py --tour` for one release (S) — Done 2026-12-03 except one file. Deleted `run-e2e.sh`, `run-live-chat.sh`, `e2e-journey.py` and `admin_pov.mjs`; `e2e-demo.py` is the `--tour` shim. **`e2e-credentials.py` is kept on purpose:** its assertions are absorbed by `tradie_verification`, but `--keep` is still the documented way to seed a Pending credential queue (`TESTING.md`, `test_config.dart`, the explorer skill). Retire it when those move to the fabric.
- [x] **U7.6** Update every reference listed in Appendix C (docs, `AGENTS.md`, agent skills, MCP configs) and the `03` and `08` status headers. Keep `scripts/seed-test-accounts.sh`: the capture suites still use it (M) — **Mostly done 2026-12-03.** Docs (`TESTING.md`, `QA.md`, `MANUAL-TESTING-JOURNEYS.md`), `AGENTS.md`, both `v2-e2e-explorer` copies, `.devin/skills/e2e-demo` and the `03`/`08` headers updated; no live reference to a deleted file remains outside MCP configs and historical docs. **Update 2026-12-03:** `docs/ai/AI-TOOLING.md` and both `v2-e2e-explorer` copies no longer advertise Maestro flow authoring or execution (wording only). **Owner decision 2026-12-03: keep** the `maestro` MCP entries in `mcp.json`, `.agent/mcp_config.json`, `.agents/mcp_config.json` and `opencode.json`, because the explorer skill uses Maestro for exploration; revisit only if that use is dropped. The `TESTING.md` flow section still gets a last read by the owner after the `--tour` run (not blocking).
- [x] **U7.7** Replace `.github/workflows/e2e-mobile.yml`: remove the Android job and its nightly `schedule`; add a `workflow_dispatch`-only macOS job that starts the stack and runs `python3 scripts/e2e/run.py --all --fail-fast` on an iOS simulator. Mark it untested on CI in the header, same as today's. Wire a nightly trigger only after the owner has run it green once (S) Keep the `Unit tests` step in the `web-build-test` job of `ci.yml` (added in 13b batch 10); only the `e2e-mobile.yml` replacement is in scope here. — Done on branch `e2e/u7`, **untested on CI**: Android job and nightly `schedule` removed; `workflow_dispatch`-only macOS job runs `run.py --all --fail-fast` (or the given flow ids) after bringing the stack up with Colima, since macOS runners have no Docker. Boots two iPhone simulators, needs a `LINZ_API_KEY` repo secret. No nightly until the owner has run it green once.

### Phase U8: Hardening

- [x] **U8.1** Each flow run twice back to back on one stack without cleanup between: no collisions (M) — **Done 2026-12-04, all green.** Every non-opt-in flow passed two consecutive runs on one fabric (`--repeat 2`, cleanup only at the end). Run dirs under `$TMPDIR/fixo-e2e/`: `20261203-235356` (`admin_staff_invite` 2/2), `20261204-100341` (`booking_hourly` 2/2), `20261204-101906` (signup_homeowner, signup_tradie, signin_session, tradie_profile_setup, tradie_verification, eligibility_gates — 12/12), `20261204-115624` (homeowner_search, booking_hourly_direct, booking_hourly_reoffer, booking_hourly_no_match_hold, chat — 10/10), `20261204-123133` (change_schedule, booking_extra_cost, booking_project, booking_project_board, booking_price_change — 10/10), `20261204-131348` (payment_receipt_resubmit, booking_cancel, booking_dispute, booking_review — 8/8), `20261204-134253` (tradie_daily, notifications, safety_blocks_reports, profile_settings, admin_users_flags, admin_payouts_refunds, admin_ops — 14/14). `booking_no_show` stays opt-in and was not run. One flake seen and self-recovered on rerun: `booking_hourly_reoffer` run 1 on 2026-12-04 10:58 failed with HTTP 409 `tradie_unreachable` on the re-offer API fallback; both runs passed in the 11:56 batch.
- [ ] **U8.2** Each flow recorded once by the owner; fix anything unreadable at `--pace 3` (M) — **Blocked 2026-12-04:** `--record` produces no file in this environment. `screencapture -v` hangs indefinitely (even `screencapture -v -V 3` never exits and writes nothing; plain `screencapture -x` screenshots work). `run.py admin_users_flags --record` passed but left no `recording.mov`. Needs the owner to grant Screen Recording permission to the host terminal app (System Settings → Privacy & Security → Screen Recording) or record manually; then rerun with `--record` per flow or `--tour --record`.
- [x] **U8.3** Run report lists the native gaps per flow (photo picker, any LINZ fallback) (S) — Done 2026-12-03 (not run live). `Flow.native_gaps` / `Flow.uses_linz` on the 11 flows that hit a picker, evidence or push gap or type a LINZ address; each `timeline.md` / `timeline.json` gets a "Native gaps" section, the LINZ fallback line appears only when `LINZ_API_KEY` is in neither the environment nor `.env`, and the run writes `summary.md` / `summary.json` with the gaps listed once per flow.
- [x] **U8.4** Time budget: record each flow's runtime; flows over about 8 minutes get split (S). **Done 2026-12-04 — no splits needed.** Slowest observed runtimes across all `--repeat 2` runs: `booking_hourly` 7m56s/7m10s, `booking_extra_cost` 5m36s/5m38s, `booking_hourly_reoffer` 5m23s/5m25s, `booking_dispute` 5m20s/5m22s, `signin_session` 4m31s/5m14s, `profile_settings` 4m58s/4m58s; everything else ≤ ~5 min. All under the 480 s budget, so no flow is split. **Recorded exception (D1): `booking_no_show` takes about 17 minutes by design** (it waits for the app's 15-minute no-show window), so it is opt-in and is not split or shortened.

### Phase U9: Android (later, not in this plan's scope)

- [~] **U9.1** Parked by owner decision (iOS first). Entry condition: tour green on iOS. Reuse `E2E_TRADIE_DEVICE`, the `10.0.2.2` rewrite and the Android emulator steps from the old `e2e-mobile.yml` (recover from git history).

## 6. Risks

| Risk | Mitigation |
|---|---|
| Deleting the API journey loses fast, headless regression signal | Decision 2 accepts this. Keep the assertions (U1.2) and the coverage map (U0.2 / U7.1) so nothing silently disappears. If the owner wants a fast gate later, a `--headless` flow mode can reuse `lib/api.py` without new scenario code. |
| Two simulator builds collide on `mobile/build` | Flows run sequentially. The tour never parallelises iOS builds (existing rule in `TESTING.md`). |
| Quick match offers jobs to seeded tradies, not fabric ones | U4.1 sets availability so only fabric tradies match, and restores it on exit (existing demo-tradie parking). |
| LINZ rate limits or lookup drift during recordings | Native lookup only when the key is present; report the fallback when not. |
| Flows grow long and unrecordable | U8.4 budget; split flows rather than add pace. |
| Backend gaps for schedule, adjustments or notifications deep links | Documented in the run report and this file, not worked around. |

## 7. Former open items (all resolved by the owner)

| # | Question | Answer | Where it landed |
|---|---|---|---|
| O1 | What is "change of quotation price"? | The extra-cost adjustment mechanism | `booking_price_change`, `booking_extra_cost` |
| O2 | Variants as separate flows or scenes? | Separate; the owner's list is not exhaustive, add more | Section 4 (adds `booking_review`, `signin_session`, `profile_settings`, U6.6 gap sweep) |
| O3 | Does the tour include every flow? | Yes | Section 4.4 |
| O4 | CI: park or keep? | Park or replace so there is one unified suite | U7.7 |
| O5 | Token rotation | Owner will do it later | Decision 9 |

**New open item (from U0.2):**

- **O6:** Some Playwright checks are not flow-shaped: the job-progress stepper accessibility and DOM checks (`job-progress.spec.ts`: role/aria, sr-only text, connector drawing, no refresh button), responsive overflow and keyboard-drawer checks (`responsive.spec.ts`), and the credential empty-state. A recordable flow cannot sensibly assert them. Recommendation (applied to `responsive` and `job-progress`; `credentials` empty-state still to move): keep them, unchanged, in `web/e2e/checks/` outside `run.py` and the tour, and say so in `TESTING.md`; the stepper's *active step per status* is asserted inside flows. Alternative: delete them. Decide before U7.3.

## 8. Definition of done

- `python3 scripts/e2e/run.py --list` shows every flow in section 4.
- Each flow runs alone, records alone, asserts through the API at the end, and cleans up after itself.
- `python3 scripts/e2e/run.py --tour` plays every flow on iOS with no duplicated scene code.
- `e2e-mobile.yml` is replaced per U7.7 and no workflow references a removed script.
- The coverage map has no unabsorbed row; layers B, D (absorbed parts), E (absorbed parts) and F are gone; capture suites untouched.
- `docs/TESTING.md` describes the new entry point and the capture-suite boundary.
- Owner has run and recorded every flow at least once.

---

## Appendix A: Coverage map (U0.2)

Rule: nothing below is deleted until the absorbing flow asserts the same behaviour (U7.1). "Keep" means it stays outside the unified suite.

### A.1 API journey scenarios (`scripts/e2e-journey.py`)

| Scenario | Absorbed by |
|---|---|
| `happy-path` (`run_journey`) | `booking_hourly`, plus chat steps to `chat`, review steps to `booking_review` |
| `competing-quotes` | `booking_project` |
| `homeowner-quotes-visibility` (DTO/list contract, `(0,0)` precondition, hourly `(None,None)`, s362F at 29,999.99 / 30,000.00 / 45,000.00) | `booking_project` |
| `quote-settings` | `admin_ops` (U6.4 T3) for: staff read and refused save (403), superadmin save, 0 and 721 refused (client form, plus server 400 by API), restore. **Also absorbed (O-T3, closed by U6.7 T8.3):** a new quote's `validUntilUtc` honours `ValidityHours`, and an existing quote is not changed retroactively, both in `booking_project` (which sets and restores the global window, R11). Nothing is left unabsorbed; the scenario can be deleted at U7 once the owner's live run of `booking_project` passes |
| `open-board-quotes` | `booking_project_board` |
| `hourly-decline-reoffer` | `booking_hourly_reoffer` |
| `withdraw-no-match-repost` | `booking_hourly_reoffer` (own scene; consider `booking_hourly_no_match` if it exceeds the runtime budget) |
| `cancellations` | `booking_cancel` |
| `receipt-reject-resubmit` | `payment_receipt_resubmit` |
| `dispute-attachments-reviews` | `booking_dispute`, `booking_review` |

### A.2 Flutter `integration_test`

| Suite / test | Absorbed by |
|---|---|
| `auth_test`: unverified login routes to OTP (P1-06) | `signup_homeowner` |
| `auth_test`: verified homeowner / tradie login reaches dashboard (P1-02) | `signin_session` |
| `auth_test`: wrong password banner (P9-03) | `signin_session` |
| `auth_test`: signup screen renders role cards and fields | `signup_homeowner`, `signup_tradie` |
| `job_request_test`: Post Job renders fields (P2-08), empty submit stays (P2-04) | `booking_hourly` (negative step in post scene) |
| `job_request_test`: P2-LINZ posts local job, starts matching, cancels | `booking_hourly`, `booking_cancel` |
| `job_request_test`: dashboard renders job cards (P2-09) | `booking_hourly` |
| `matching_test` (P3-03/04/11, both sides) | `booking_hourly`; any no-tradie case to `booking_hourly_no_match_hold` (13b) |
| `payment_test` (P4-13 bank details + upload, under review) | `booking_hourly`, `payment_receipt_resubmit` |
| `job_lifecycle_test` (check in, check out, approve itemised, review) | `booking_hourly`, `booking_review` |
| `cancellation_test` (P6-04/06: reasons, dismiss keeps job, tradie account-flag warning) | `booking_cancel` |
| `dispute_test` (P7-04: render, empty details blocked, submit leaves) | `booking_dispute` |
| `v2_flows_test`: accept quote books; s362F gate; quote visibility (3 tests) | `booking_project` |
| `v2_flows_test`: approve extra-cost request | `booking_extra_cost` |
| `v2_flows_test`: direct tradie request from profile | `homeowner_search`, `booking_hourly_direct` |
| `v2_flows_test`: tradie sees no quote UI on homeowner route | `booking_project` (negative scene) |
| `live_chat_test` (two-client send + reconnect) and `run-live-chat.sh` | `chat` |
| `persona_fabric_test` (login and view API-created job, both personas) | Superseded: every flow runs on the fabric. Delete at U7.2 |
| `demo_tour_test` | Split into scenes (U2.4), then `tour` |
| `screenshots_*_test` (4 files) | Keep (capture suites) |

### A.3 Web Playwright (`web/e2e`)

| Spec | Absorbed by |
|---|---|
| `auth.spec` | `admin_ops` (U6.4 T3, all three tests: sign-in fields, `/dashboard` redirect to `/login`, wrong credentials alert) |
| `credentials.spec` (queue order, row info, reject needs reason, approve removes, empty state) | `tradie_verification`; empty state per O6. 13b: the old queue still works but approving a licence now opens the board/number/expiry dialog, so the "approve removes the row" check needs a licence-aware path (or an Identity row) |
| `payments.spec` (queue loads, amount + FIXO- reference, reject needs reason, verify removes row) | `booking_hourly`, `payment_receipt_resubmit` |
| `payments.spec` overdue view and link | `admin_ops` (U6.4 T3: both tests; rows or empty state, link from the payment queue) |
| `disputes.spec` (list, open shows context + evidence, resolve confirmation modal) | `booking_dispute` |
| `refunds.spec` | `admin_payouts_refunds` (U6.4 T4: page loads; on v2 the queue is empty, so P6-08 row content, P6-10 reference block and P6-12 exact 2dp are asserted only when legacy rows exist, plus API 400 without a reference and 404 for an unknown id). Row processing with proof is parked (R5); the processing tests in the spec are deleted at U7.3 (D2: refunds are legacy only; `booking_dispute_refund` is retired) |
| `payouts.spec` | `admin_payouts_refunds` (U6.4 T4: P10-01 to P10-04: queue loads, row amounts as $x.xx, masked bank number and links, batches page (a batch opened if one exists), "Mark as processed" disabled for an empty or blank reference). Absorbed on the owner's first green live run, then deletable at U7.3 |
| `users.spec` (list, flagged filter, profile actions, RBAC smoke) | `admin_users_flags` (U6.4 T2: list with search, "Flagged accounts only" keeps the reported tradie and drops the clean homeowner, user page actions (verify manually, resolve flag, deactivate/reactivate with note), `/403`). The spec's RBAC test only checks staff can open `/credentials`; the flow covers that by every admin scene. Absorbed on the owner's first green live run, then deletable at U7.3 |
| `admin-quotes-settings.spec`, `admin-quotes-settings-staff.spec` | `admin_ops` (U6.4 T3: all four tests: values shown and Save disabled, save persists after reload, invalid input sends no request, staff refused). Absorbed on the owner's first green live run, then deletable at U7.3 |
| `persona-fabric.spec` | Superseded by flow admin scenes. Delete at U7.3 |
| `job-progress.spec` active step per status | `booking_hourly`, `booking_cancel` admin scenes |
| `job-progress.spec` a11y / DOM checks, `responsive.spec` | O6 (recommended: keep in `web/e2e/checks/`) |
| `admin-shots.mjs` | Keep (capture) |
| `fixtures/auth.setup.ts`, `fixtures/superadmin.setup.ts` | Keep while flows or checks use them |
| `web/src/**/*.test.ts` (vitest, 13b batch 10) | Keep. Unit tests, not E2E; run by `npm test` in `ci.yml` |

### A.4 Maestro (`.maestro/`)

| Flow | Absorbed by |
|---|---|
| `shared/login*.yaml`, `homeowner/01_login` | `signin_session` |
| `homeowner/02_post_job` | `booking_hourly` |
| `homeowner/03_choose_tradie` | `homeowner_search`, `booking_hourly_direct` |
| `homeowner/04_cancel_dismiss` | `booking_cancel` |
| `homeowner/05_payment_status` | `booking_hourly` |
| `homeowner/06_quote_visibility` | `booking_project` |
| `tradie/01_home`, `06_earnings`, `07_jobs_list` | `tradie_daily` |
| `tradie/02_lead`, `03_job_booked`, `05_complete` | `booking_hourly` |
| `tradie/04_job_inprogress_extra_cost` | `booking_extra_cost` |
| `tradie/08_onboarding` | `tradie_profile_setup` |

### A.5 Scripts

| Script | Fate |
|---|---|
| `e2e-demo.py`, `e2e-demo/admin_pov.mjs` | Split into `scripts/e2e/` and `web/e2e/flows/`; shim then delete |
| `e2e-journey.py` | Helpers to `lib/`, scenarios to flows, then delete |
| `e2e-credentials.py` | Absorbed by `tradie_verification` (keep its DB-state assertions as API asserts) |
| `e2e-personas.py` | Keep, becomes `lib/fabric.py`'s backend |
| `run-e2e.sh`, `run-live-chat.sh` | Replaced by `run.py` |
| `seed-test-accounts.sh` | Keep (used by `p12-smoke.sh`, `mk-v2-shot-fixtures.py`, capture suites) |

## Appendix B: Rules each flow must assert (U0.3, from `docs/SPECS.md`)

| Area | Rule | Flows |
|---|---|---|
| State machine (v2) | Requested -> Booked (tradie accepts before expiry) -> InProgress (check-in) -> AwaitingConfirmation (check-out with final hours) -> AwaitingPayment (homeowner approves) -> PaymentReview (receipt) -> Completed (staff verify). Every transition writes `JobStatusHistory` and publishes SignalR `JobStatusChanged`. | `booking_hourly*`, `booking_project*` |
| Money | `FinalAmount = LabourAmount + sum(Approved adjustments)`; payment and payout gross = final; commission on labour only by default; decimals only. Fixed quote: agreed price + approved adjustments. | `booking_hourly`, `booking_extra_cost`, `booking_price_change`, `admin_payouts_refunds` |
| Estimate banner | "Higher than estimate" when final > estimate x 1.15 | `booking_hourly`, `booking_extra_cost` |
| Adjustments | Tradie proposes during Booked / InProgress / AwaitingConfirmation; kinds Materials / ExtraLabour / Travel / Other; description <= 500, amount > 0, optional evidence; only homeowner responds; tradie may withdraw while Pending; Pending expire after 48 h (not drivable in a flow, assert via API fields only); approve is blocked while any is Pending; only Approved count | `booking_extra_cost`, `booking_price_change` |
| Cancellation | Any pre-Completed state -> Cancelled by homeowner, tradie, admin or system, with a reason code; no refund in v2; tradie cancel warns about account flag | `booking_cancel` |
| Disputes | Either party from any active state; reason, details, evidence; admin sees chat + evidence; resolves to Completed or Cancelled with outcome full / partial / none; no automation; refund only for post-payment dispute resolved for the homeowner | `booking_dispute`, `booking_dispute_refund` |
| Receipt | Reject with reason: PaymentReview -> AwaitingPayment; one Payment row reused across re-uploads; receipt SHA-256 unique (duplicate receipt rejected); bank details from config, never placeholders | `payment_receipt_resubmit` |
| Staff queue | Expected amount beside receipt; age amber over 15 min, red over 30 | `booking_hourly` admin scene |
| Overdue payment | Reminders at 24 h and 72 h, then `OverduePayment` flag blocks posting; time-gated, so the flow shows the view and asserts the block through the API only if a flagged state can be set via real routes, else document | `admin_ops` |
| Reviews | Both parties, 1-5 stars + optional comment; hidden until both submit or 7 days; only after Completed; zero reviews shows "New to TradieHunter", never 0.0; average below 3.0 after 3 reviews creates a `LowRating` flag | `booking_review` |
| Quotes (projects) | Up to 3 concurrent quote requests; 72 h window; accept books, marks the other submitted quotes `Declined` and the other pending offers `Superseded` atomically; GST rule on quotes; accepted quote >= NZD 30,000 incl. GST needs contract confirmation (s362F) | `booking_project` |
| Open board | Project jobs only; masked to suburb until Booked; quote without invite; one quote per tradie; invite-only, out-of-range, blocked excluded; board closes at `QuotesCloseAtUtc` | `booking_project_board` |
| Matching | Candidate = verified, active, available, not blocked, in radius, with an approved, unexpired licence whose board matches the service's `LicenceBoard` when the service requires one, and insurance when `RequiresInsurance`; decline/timeout offers next; exhausted (13b R3) -> job stays `Requested` and is stamped for `Matching:ExhaustedHoldHours` (24), homeowner and staff alerted once, retry allowed, then Cancelled `no_tradie_found` by `MatchingHoldExpiryJob` if still unmatched; direct request: one pending per hourly job (409), decline leaves job Requested | `booking_hourly`, `booking_hourly_reoffer`, `booking_hourly_direct` |
| Address privacy | Tradie sees suburb until Booked; exact address and phone from Booked | `booking_hourly`, `booking_project_board` |
| Chat | Job-scoped; unlocked at Booked and after; readable by staff during disputes; quick replies | `chat`, `booking_dispute` |
| Schedule | Propose or confirm only while Booked; one party proposes, the other confirms; date is UTC date plus a time slot; push to the other party | `change_schedule` |
| Flags and safety | Block excludes from matching; report creates an `Abuse` flag; deactivate / reactivate need a note, audited, note not emailed; deactivation locks the account | `safety_blocks_reports`, `admin_users_flags` |
| Roles | Only Homeowner and Tradie self-register; Staff and Superadmin via invite (24 h token) | `signup_*`, `admin_staff_invite` |
| Auth | Email + 6-digit OTP; unverified login routes to OTP; lockout returns 429 | `signup_*`, `signin_session` |
| Earnings | Server-computed decimals, Pacific/Auckland Monday-start week: earned net, processed, pending, failed | `tradie_daily`, `admin_payouts_refunds` |
| Audit | Admin actions store old/new JSON | `admin_ops`, `tradie_verification`, `admin_users_flags` |
| Eligibility (13b F3) | One rule (`TradieEligibility`) for quick match, direct request, list, board, invited quotes, and a recheck on offer accept and quote accept; reason codes `account_not_active`, `unavailable`, `no_rate_for_service`, `not_licensed`, `blocked`, `out_of_area` (admin card adds `offline`, `no_location`). Primary trade no longer gates; priced services do | `eligibility_gates`, `booking_hourly*`, `admin_users_flags` |
| Credentials (13b A1, A5, A13) | Licence approval needs board, number and a future expiry (counts through the end of that UTC day); only an `Identity` review moves `isVerified`; reject needs a code or a note, `other` needs a note | `tradie_verification` |
| Insurance (13b A9, A10) | Approval needs an expiry; expiry drops the badge; a service with `RequiresInsurance` is enforced in eligibility, matching, quotes and the board | `tradie_verification`, `eligibility_gates` |
| Ranking (13b R1, R2) | Weights distance 30, rating 25, hours 15, responsiveness 10, reliability 10, trust 5, load 5 (flexible job drops hours and load); new-tradie boost up to +0.05; at most three plain reason lines, good news only; snapshot saved with each offer, never sent to tradie or homeowner | `booking_hourly`, `homeowner_search` |
| Payout bank check (13b A7, A11) | Unchecked bank accounts stay Pending and join a later batch once verified; queue links to the application | `admin_payouts_refunds` |
| Readiness (13b S1, S2) | States `incomplete`, `waiting_for_review`, `action_needed`, `live`; required: work area, hours, trades and rates, credentials, payout; business profile optional | `tradie_profile_setup`, `signup_tradie`, `signin_session` |

## Appendix C: U0 findings, risks and references

### C.1 References that must change at retirement (feeds U7.5 / U7.6)

- **CI:** `.github/workflows/e2e-mobile.yml` (U7.7).
- **Docs:** `docs/TESTING.md`, `docs/QA.md`, `docs/todos/03_e2e_realignment_plan.md`, `docs/todos/08_e2e_persona_fabric_plan.md`; also mentioned in `01`, `07`, `09` (history; add a "superseded by 12" note rather than rewrite).
- **Agent instructions and skills:** `AGENTS.md`, `.devin/skills/e2e-demo/SKILL.md`, `agent/skills/v2-e2e-explorer/SKILL.md`, `.agents/skills/v2-e2e-explorer/SKILL.md`.
- **Maestro tooling (not just YAML):** `mcp.json`, `.agent/mcp_config.json`, `.agents/mcp_config.json`, `opencode.json`, `docs/ai/AI-TOOLING.md` reference `.maestro`. Retiring Maestro means removing its MCP entries too. Ask the owner before touching MCP configs, since other agent tooling may rely on them.
- **Code:** `mobile/integration_test/helpers/{manifest_helper,demo_helper,test_config}.dart` mention retired scripts in comments or paths; `v2_flows_test.dart` references `run-e2e.sh`.
- **Archive docs** (`docs/archive/*`) are history; leave them.

### C.2 Risks found while mapping

| # | Risk | Plan response |
|---|---|---|
| R1 | `ScheduleService` and its docs say "Confirmed" jobs but the guard is `JobStatus.Booked`; the endpoint comment and error message are stale. Behaviour is Booked-only. | `change_schedule` asserts against `Booked`. Flag the stale wording to the owner; do not fix it in this plan. |
| R2 | The old demo avoided quick match because it would offer jobs to seeded tradies. | U4.1 isolates matching to fabric tradies. |
| R3 | `job-progress.spec.ts` and `responsive.spec.ts` are not flow-shaped. | O6. |
| R4 | No-show reporting is available only 15 minutes after the scheduled start, and the schedule is date-based, so a flow cannot wait for it. | **Resolved (D1):** the API does not enforce the window and create accepts a start 2 minutes ahead, so `booking_no_show` books such a job and really waits (about 17 minutes), opt-in and outside the tour. Backend bugs found on the way: no server-side 15-minute check on `POST /jobs/{id}/no-show`; `PUT /jobs/{id}` accepts a past start. Both recorded, fixing is a separate task. |
| R5 | Refunds exist in v2 only for a post-payment dispute resolved for the homeowner; the state path to reach that is not obvious from `SPECS.md`. | **Closed, out of scope (D2):** `AdminService.ResolveDisputeAsync` rejects `FullRefund` / `PartialRefund`, and `MVP.md` limits the refund queue to legacy jobs. `booking_dispute_refund` is retired. |
| R6 | Overdue payment, adjustment expiry (48 h), auto-approve (48 h) and quote expiry are time-gated Hangfire jobs. | Flows show the resulting views and assert contract fields; they do not fast-forward time. |
| R7 | Google login (`RequiresRegistration`) cannot be driven natively. | Out of scope; document as a native gap. |
| R9 | The persona fabric, `e2e-credentials.py`, the journey and the demo admin scene were written before 13b and break on its rules (licence fields, Identity-only verification, hold instead of cancel, bank check, presence check-in, LINZ-resolvable address). Fixed and run green (U0.5). | Done 2026-12-02. |
| R10 | The no-match hold lasts `Matching:ExhaustedHoldHours` (default 24, minimum 1) and expiry is a Hangfire job. | The flow asserts `Requested` and the alerts, not the cancellation (the stamp is on no DTO). If the owner wants the expiry shown, they set a 1 hour hold on the local stack and the flow documents the wait; do not wait inside a flow. |
| R11 | `Service.RequiresLicence` / `RequiresInsurance` are global settings. A flow that edits them changes every other flow on the same stack. | `eligibility_gates` restores the original values in a `finally`, and the tour runs it with no other flow in parallel. |
| R8 | Hangfire jobs only fire if workers run in the local stack; reveal of blind reviews (7 days) is time-gated. | `booking_review` asserts hidden-until-both-submit, not the 7-day path. |

## Appendix D: Route sweep (U6.6, 2026-12-03)

Method: static read of `mobile/lib/router/app_router.dart`, `web/src/App.tsx`, the Dart scenes and `web/e2e/flows/`. Not a live run. The legacy `demo_tour` dispatcher entry is not counted as a flow.

### D.1 Mobile routes

| Route | Visited by |
|---|---|
| `/` | `signin_session` |
| `/onboarding`, `/signup`, `/verify-email` | `signup_homeowner` (`/verify-email` also `signup_tradie`, `signin_session`) |
| `/auth` | `signin_session` |
| `/role-select` | **Gap, not closable:** only follows a new Google sign-in (R7) |
| `/home` | `booking_hourly`, `notifications` |
| `/categories`, `/find-tradie` | `homeowner_search` (`/find-tradie` also `eligibility_gates`) |
| `/notifications` | `notifications` |
| `/jobs/new` | `booking_hourly` |
| `/jobs/:id/matching` | `booking_hourly`, `booking_hourly_no_match_hold` |
| `/jobs/:id/request` | `booking_hourly_direct` (**scene added**) |
| `/jobs/:id/tradies` | `safety_blocks_reports` |
| `/jobs/:id/quotes` | `booking_project`, `booking_project_board` |
| `/jobs/:id/detail` | booking flows |
| `/jobs/:id/payment`, `/payment/status` | `booking_hourly`, `payment_receipt_resubmit` |
| `/jobs/:id/dispute` | `booking_dispute` |
| `/chat/:jobId`, `/messages` | `chat` |
| `/jobs` | `tradie_daily` (tradie), `profile_settings` (homeowner, **scene added**) |
| `/profile`, `/settings` | `profile_settings`, `signin_session` |
| `/users/:id` | `profile_settings` |
| `/tradie` | `tradie_daily` |
| `/tradie/incoming` | `tradie_daily` (**scene added**) |
| `/tradie/requests/:id` | `booking_hourly` |
| `/tradie/available-jobs`, `/:jobId` | `tradie_daily`, `booking_project_board` |
| `/tradie/jobs/:id` | booking flows |
| `/tradie/setup`, `/tradie/onboarding` | `tradie_profile_setup`, `tradie_verification`, `profile_settings` |
| `/tradie/earnings` | `tradie_daily` |
| `/tradie/:id` | `homeowner_search`, `booking_review`, `profile_settings` |
| `/debug/screen-gallery` | Excluded (debug builds only) |

Found on the way: `change_schedule` opened `/tradie/schedule`, which is not a route (`/tradie/:id` took it as a profile id). The app has no tradie schedule screen; the scene now opens the booked job.

### D.2 Admin pages

| Page | Visited by |
|---|---|
| `/login`, `/dashboard` | every admin flow (sign-in lands on the dashboard) |
| `/users`, `/users/:id` | `safety_blocks_reports`, `eligibility_gates` |
| `/jobs` | `booking_hourly` (**scene added**) |
| `/jobs/:id` | `booking_hourly`, `booking_hourly_no_match_hold` |
| `/applications`, `/applications/:userId` | `tradie_verification` |
| `/credentials` | `tradie_verification` (**scene added**) |
| `/payments` | `booking_hourly`, `payment_receipt_resubmit`, `booking_dispute` |
| `/disputes`, `/disputes/:jobId` | `booking_dispute` |
| `/payouts` | `booking_hourly` |
| `/settings` | `eligibility_gates` |
| `/payments/overdue`, `/audit-logs` | `admin_ops` (U6.4 T3: overdue view and the link from `/payments`; audit log filtered by action, diff modal) |
| `/payouts/batches`, `/payouts/batches/:id`, `/refunds` | `admin_payouts_refunds` (U6.4 T4). `/payouts/batches/:id` is visited only when the stack has a batch (Hangfire); otherwise the empty batch list is shown and the run report says so. `/applications/:id` payout-account card is also driven here |
| `/403` | `admin_users_flags` (U6.4 T2, scene `rbac_403`: "Access denied" and the admin-access message). The unauthenticated redirect to `/login` is `admin_ops` `login_guard` |

# 13b — Implementation tasks: tradie onboarding to matching

> **Source:** [13a audit](13a_tradie_onboarding_audit.md) · **Prepared:** 2026-12-01
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (say why). Testing is done by the owner.
> Code identifiers stay `Fixo`. Update SPECS / MILESTONES (skill `docs-sync`) when behaviour lands.

## Phase 0 — foundation and hotfixes

### F1 Trade values
- [x] F1.1 Mobile trade chips send `TradeCategory` names (friendly labels, no `Cleaning`)
- [x] F1.2 API accepts only `TradeCategory` names; maps old labels so older app builds keep working
- [x] F1.3 Data migration for stored `TradeType` values
- [x] F1.4 Profile screen: picker instead of free text

### F2 Credentials in the app
- [x] F2.1 Document type picker (licence, insurance, certification, other)
- [x] F2.2 Show the rejection reason on rejected documents
- [ ] F2.3 Staff re-check every approved `License` file uploaded before F2.1 (manual, owner/staff). Now also needed to fill in board, number and expiry (A1): an approved licence with no board no longer opens a service that names a board

### F3 One eligibility rule
- [x] F3.1 `TradieEligibility`: account, rate, licence, block and radius checks with reason codes
- [x] F3.2 Apply to direct request
- [x] F3.3 Apply to find-a-tradie search
- [x] F3.4 Apply to invited quotes
- [x] F3.5 Recheck on offer accept and quote accept (account, licence, block)

### F4 Ranking correctness
- [x] F4.1 Take the weekday in New Zealand time
- [x] F4.2 Rating uses revealed, unflagged reviews only
- [x] F4.3 Unrated tradies score a neutral rating

Phase 0 notes (for testing):
- Ticked means the code is written. Owner ran the local tests: all green.
- F3.3: the service search has no signed-in homeowner, so it applies the licence gate; blocks apply when the request is made.
- F4.3: the neutral rating is 3.5 stars, used for ranking only.
- Two existing accept tests now seed a verified tradie profile, because accepting requires one.

## Phase 1 — setup experience
- [x] S1 `GET /api/tradie/readiness` (state and missing items), shared with admin
- [x] S2 Setup checklist; route every incomplete tradie to it, including email sign-ups
- [x] S3 Trade and rate screen grouped by trade, with licence tags and GST basis; fix re-tick rate bug
- [x] S4 Separate edit screens from profile rows
- [x] S5 Editable working hours
- [x] S6 GST, business name and licence number fields
- [x] S7 Fail visibly when the address cannot be geocoded
- [x] S8 Honour the tradie's service radius in matching

Phase 1 notes (for testing):
- S1: `TradieReadiness.Evaluate` is the single rule (states `incomplete`, `waiting_for_review`, `action_needed`, `live`). Required items: work area, hours, trades and rates, credentials, payout. Business profile is optional. Admin still needs to call it (A8) and the app checklist (S2) is not built yet.
- S6: API only. `IsGstRegistered` is now readable (owner view) and writable on `PUT /api/profile`; business name and licence number already existed (`RegistrationNumber`). The app fields are not built yet (they belong on the S2/S4 screens).
- S7: a changed tradie address that cannot be placed returns 422 `address_not_found` (or `address_lookup_unavailable` when the lookup is down) and saves nothing. An unchanged address that fails its retry stays best-effort. The app should show `message`.
- S8: the tradie's `ServiceRadiusKm` now caps the platform radius (25 or 50 km) in quick match, list, board and eligibility. It can narrow, never widen.
- S2 (mobile): new `/tradie/setup` checklist reads `GET /api/tradie/readiness`. Sign-in, sign-up, OTP and splash route a tradie who is `incomplete` or `action_needed` there; `waiting_for_review` and `live` go to `/tradie`. A failed readiness read falls back to `/tradie` so it never blocks sign-in. A tradie with no profile row yet reads as `incomplete` (not an error). Role select still sends a brand-new tradie straight into the wizard.
- S4 (partly): `/tradie/onboarding?step=N` edits one wizard step and closes after the save. The checklist uses it. The profile screen rows (`profile_screen.dart:378, 390`) still open the whole wizard and need switching to this.
- S6 (mobile): the payout step now has a Business and GST card (business name, licence/registration number up to 30 characters, GST switch). Empty text is not sent, so a save never blanks a stored value.
- S7 (mobile): no app change needed, because the existing 422 handling already shows the server `message` on the step banner. Worth checking by hand.
- S3: services are grouped by trade (primary trade first) with a "Licence needed" tag from the new `requiresLicence` field on `GET /api/tradie/services`. The re-tick bug was the rate text box keeping its old text after untick; it is now cleared. GST basis was left out at first because it needed a decision; decided in batch 11 (rates include GST when registered, per D8) and the hint is now on the rate screen.
- S4: the profile rows "Services and rates" and "Credentials" now open `?step=1` and `?step=2`. The home verification banner opened the whole wizard at the time; batch 10 below sends it to the setup checklist instead.
- S5: each enabled day has start and end buttons that open a time picker (`setDayTimes`). The existing start-before-end check still applies on save.
- Phase 1 is complete and tested: owner ran the local tests, all green.
- The mobile 2x-text-scale fix on the sign-in and sign-up brand row, and the seven stale test expectations, landed first.

## Phase 2 — staff approval
- [x] A1 Licence board, class, number, expiry and submitted date on credentials (API and credential queue dialog)
- [x] A2 Service-to-licence mapping, configurable per service (D1 decided) (API and Settings card)
- [x] A3 Application review view, claim, SLA, reason codes
- [x] A4 Replace "Verify NZBN" with an audited override that survives recalculation
- [x] A5 Only the right documents set the verified flag (D3 decided: Identity credential decides verified)
- [x] A6 Expiry reminders and auto-pause
- [x] A7 Bank verification action
- [x] A8 Eligibility card shows the same reason codes as F3.1

Phase 2 follow-ups (gaps left by batch 3; each needs an owner decision or small build):
- [x] A9 Insurance expiry: add an expiry date on approving an `Insurance` document, then reuse `LicenceExpiryJob` reminders and drop the badge (`HasInsurance`) on expiry (D2)
- [x] A10 Enforce `Service.RequiresInsurance` in `TradieEligibility` and matching (stored and editable today, not enforced; D2). Decide first whether it blocks or only ranks
- [x] A11 Require `BankAccountVerified` before a payout is processed (A7 records it; payouts ignore it). Decide whether to block batch inclusion or only warn staff
- [x] A12 Mobile: route the `licence_expiring` and `licence_expired` pushes to the documents screen, and show the standard reject reason wording the same way as free text
- [x] A13 API: require a note when the reject code is `other` (the web enforces it; the API accepts a bare `other`)

Phase 2 notes (batch 1: A1, A2, A5; tested, all green):
- **Tested (owner, local):** `dotnet build` clean; `dotnet test FixoApi.Tests/FixoApi.Tests.csproj` 295/295; `dotnet ef migrations has-pending-model-changes` reports no changes (the hand-written migration and snapshot match the model); `flutter analyze` clean; `flutter test` 696 passed; web `tsc -b` clean and `oxlint` shows only the existing React Compiler warning in `CancellationSettingsCard.tsx`.
- A1: `TradieCredential` gains `SubmittedAtUtc`, `LicenceBoard`, `LicenceClass`, `LicenceNumber`, `LicenceExpiresUtc`. Approving a `License` via `POST /api/admin/credentials/{id}/review` now needs `licenceBoard`, `licenceNumber` and `licenceExpiresOn`, and the date must be in the future (400 otherwise). A licence counts through the end of its expiry day (UTC). The pending queue is now oldest-submitted first and returns the new fields.
- A2: `LicenceRules` is the rule. An approved, unexpired licence opens a service only if its board equals the service's `LicenceBoard`; a service with no board accepts any board. Applied in quick match, list, board notify and rank (`MatchingService`), quote on a job, `TradieEligibility` (new work and booking recheck), the tradie job board, and the admin eligibility card.
- D1: `GET /api/admin/services` and `PUT /api/admin/services/{id}/requirements` (`requiresLicence`, `licenceBoard` required when on, `requiresInsurance`); the change is audited as `service.requirements`. The migration turns carpentry and roofing off, but only where they are still on the seeded LBP value.
- D2: `Service.RequiresInsurance` is stored and editable, **not enforced yet**. The insurance badge and ranking are unchanged. Expiry reminders belong to A6.
- D3/D4: new `Identity` credential type. Only an Identity review moves `IsVerified`: approving sets it, rejecting clears it unless another approved Identity remains. Reviewing a licence, insurance or any other file never changes it, so a verified tradie keeps access during a re-check and an old manual verification can no longer be undone by a later review. Readiness now treats the credentials step as open until an Identity document is pending or approved; an already-verified tradie is exempt.
- Mobile: the document type picker now offers "Photo ID and proof of address". Web: `CredentialType` includes `Identity`. **No staff or admin screens yet** for the licence fields or service requirements: the approve dialog cannot send the licence fields, so approving a licence from the web today returns 400 until that screen is built (next batch, with A3).
- Existing data: tradies already verified stay verified. Approved licences without a board stop opening services that name a board until staff re-review them (F2.3).
- New tests: `LicenceBoardTests` (rule, every matching path, eligibility, switching the requirement off) and `ReadinessIdentityTests`. No test yet for the review endpoint itself (the admin test harness has no blob service).

Phase 2 notes (batch 2: staff screens; for testing):
- Checked here (web only): `npm ci`, `tsc -b` clean, `oxlint` only the existing `CancellationSettingsCard` warning, `design:check`, `design:legacy` and `vite build` pass. Not run here: the app in a browser, and backend/mobile (unchanged this batch).
- Credential queue: approving a `License` opens a dialog for board (suggests EWRB, PGDB, LBP; any board can be typed), licence number, optional class and expiry date. Confirm stays disabled until board, number and a date today or later are filled in (same rule as the API). The queue has a "Waiting" age column and the API already sorts oldest first. Dialog and result text now say what each type does: Identity verifies, licence unlocks only the services from its board, other documents leave verification alone.
- Settings → "Service requirements": one row per service with a licence switch, board, and an insurance switch (labelled not enforced yet), saved per row to `PUT /api/admin/services/{id}/requirements`.
- Please check by hand: approve a licence from the web (the 400 from batch 1 is gone), then see a plumbing licence fail to open an electrical service; turn carpentry's licence on and off in Settings and watch matching follow.
- No web unit-test runner existed (Playwright e2e only), so the form rules in `credentials/lib/licenceForm.ts` had no test; batch 10 adds one.

## Phase 3 — gating
- [x] G1 Quick match, list, board and board notify use `TradieEligibility`
- [x] G2 Table-driven route × gate tests
- [x] G3 Primary trade leaves matching; optional headline trade for display (D5 decided)

## Phase 4 — ranking
- [x] R1 New factors (responsiveness, reliability, trust, load) and hours fit
- [x] R2 "Why this tradie" explanations; store factor values with offers
- [x] R3 Keep the job open and alert staff when nobody is eligible

### Batch 5 notes (R1)
- Code written, **not compiled or run here** (no .NET SDK). Run `dotnet build` and `dotnet test`. No migration in R1 itself; R2 below stores the factor values with offers.
- `MatchScoring` (pure) holds the weights and each factor; `MatchingService.RankTradiesAsync` loads the history for all candidates in a few queries (schedules, offers, jobs, certifications, booked work) and scores them. Quick match, the tradie list and ranked offers all use it. The list's order follows the same score.
- Weights are the 13a starting values: distance 30, rating 25, hours 15, responsiveness 10, reliability 10, trust 5, load 5. A flexible job drops hours and load and rescales the rest.
- Distance is now measured against the tradie's own radius (it was the platform radius), so a tradie with a 10 km radius scores low at 9 km.
- `RankedTradieDto` gains `HoursFit` and `Factors`; `ScheduleMatch` keeps meaning "works that day".
- Owner ran batch 5 locally: no errors. Decisions confirmed as recommended: the weights, the priors (0.75, 0.85), only the tradie's own cancellations hurt reliability, and a tradie outside their hours is ranked lower, not excluded.
- **Response speed (follow-up):** new column `JobOffer.RespondedAtUtc` (migration `JobOfferRespondedAt`, hand-written like the earlier ones, so run `dotnet ef migrations has-pending-model-changes`). It is set when the tradie accepts, declines or submits a quote, never on a timeout or when the homeowner closes the offer. Speed is 1 for an instant reply, falling in a straight line to 0 at the end of that offer's own window. Responsiveness is now 70% answered share and 30% speed, each pulled toward the 0.75 prior; an offer with no recorded time (answered before the column) still counts as answered but adds no speed.
- **History window:** only offers sent and jobs created in the last 365 days count toward responsiveness and reliability (`MatchScoring.HistoryWindowDays`).
- **New-tradie boost:** up to +0.05 on the score, fading in a straight line over the first 60 days of the account and gone once the tradie has 3 completed jobs. It is added to the score only, never to a gate. It uses the account's creation date (there is no "went live" date stored), so a tradie who waits weeks for approval loses part of it. `Factors.NewTradieBoost` shows the value.
- Still out, on purpose: **price** stays out of the default order. Fixed: when a homeowner picks a quote, the other pending quote requests are now saved as `Superseded` (was `Declined`, `QuoteService.AcceptQuoteAsync`), so they no longer count as a reply from the tradie. Quote slot counts only apply to jobs still `Requested`, so they are unaffected. Offers already saved as `Declined` this way are not corrected.
- New tests: `RankingFactorsTests` (pure rule, then each factor through the real ranking).

### Batch 6 notes (R2)
- Code written, **not compiled or run here** (no .NET or Flutter SDK). Run `dotnet ef migrations has-pending-model-changes` first (migration and snapshot are hand-written), then `dotnet build` and `dotnet test`, then `flutter analyze` and `flutter test`.
- **Why this tradie:** `MatchExplanation` (pure) turns the factor values into at most three plain lines, strongest weighted factor first: close (under about a third of the tradie's own radius), rated 4.5 or more, works at the time asked, replies quickly, finishes the jobs they take, insured, no other jobs that day, new to the platform. Good news only: nothing is said about a weak factor, and a tradie with no reviews is never called highly rated. Hours and "no other jobs that day" are skipped for a flexible job. Lines come back as `Reasons` (`code` + `text`) on `RankedTradieDto` and on `TradieListDto`, so the homeowner's list carries them.
- **Stored with offers:** new columns `JobOffers.MatchScore` (double) and `JobOffers.MatchFactorsJson` (text), migration `JobOfferMatchSnapshot`. Written when the offer is created and never changed after: auto and broadened offers (`MatchingService`) and the homeowner's direct requests (`OfferService`, best effort: a tradie outside the ranked list, or a ranking failure, leaves the columns empty and never blocks the request). The JSON holds `version`, `score`, `distanceKm`, `rating`, `hoursFit`, all factor values (including the new-tradie boost) and the reason codes. `MatchSnapshot.Version` is 1; bump it if the factors or weights change.
- Offers made before R2 have no snapshot. The snapshot is **not** sent to tradies or homeowners (`OfferDto` is unchanged).
- Mobile: `TradieListEntry.reasons` and `thTradieReasons` (first two). The card did not show them in this batch; batch 8 below adds that.
- **Not done:** no staff screen reads `MatchFactorsJson` yet. It is there for a database query or the next staff batch.
- New tests: `WhyThisTradieTests` (the rule, the snapshot JSON, real ranking and the list) and `test/tradie_list_reasons_test.dart`. No test for the direct-request snapshot (the harness needs a full eligibility setup).

### Batch 7 notes (R3)
- Code written, **not compiled or run here** (no .NET or Flutter SDK). Run `dotnet ef migrations has-pending-model-changes` first (hand-written migration `JobMatchingExhausted`), then `dotnet build` and `dotnet test`, then `flutter analyze` and `flutter test`.
- **What changed:** when quick match has no eligible tradie left (strict list and broadened list both empty), the job is no longer cancelled on the spot. It stays `Requested`, `Job.MatchingExhaustedAtUtc` is stamped, and:
  - the homeowner gets the policy event `no_tradie_available` (push, email fallback): "We're keeping it open for N hours and our team has been told", with the push opening the choose-a-tradie list;
  - staff get `no_tradie_available_staff_alert` (email, never push), deduplicated per job for the length of the hold, linking to `/jobs/{id}`;
  - an open matching screen gets an `OfferLifecycleEvent` of type `MatchingExhausted` and shows the existing "No tradies available" panel with copy saying the job is still open;
  - `MatchingHoldExpiryJob` is scheduled for the end of the hold. If the job is still `Requested`, still stamped, past the hold and has no pending offer, it is cancelled with `no_tradie_found`, as it used to be straight away. Anything else (matched, cancelled, got a new offer, hold cleared) is left alone.
- **Retry during the hold:** the homeowner's retry runs matching again. If someone is now eligible an offer is sent and the stamp is cleared. If not, the stamp and clock are kept, nobody is alerted twice, and the screen is told again.
- **Setting:** `Matching:ExhaustedHoldHours` (default 24, minimum 1), read by both `MatchingService` and `MatchingHoldExpiryJob`. Owner confirmed 24 h (batch 11).
- **Failure behaviour:** a failed notification or alert never undoes the hold; a failure to schedule the expiry is logged (the job then stays open until someone cancels it, so watch for that in the logs).
- **Not changed:** direct v2 requests still do no auto-dispatch and never reach this path. Staff cancel or re-offer from the existing admin job screens; there is no new "re-run matching" button.
- Mobile: new `OfferEventType.exhausted`, handled in the matching progress state and ignored (no-op) by the tradie home screen, the incoming-offer coordinator and the request-sent screen. The push type `no_tradie_available` routes to `/jobs/{id}/tradies`.
- New tests: `HoldJobOpenTests` (stays open and stamped, homeowner and staff told once, hold scheduled, retry does not repeat or restart, failing notifications keep the hold, new offer clears it, expiry job cases, policy rules) and `test/matching_held_open_test.dart`.

### Batch 8 notes (R2 follow-up: reasons on the mobile card)
- Code written, **not compiled or run here** (no Flutter SDK). Run `flutter analyze` and `flutter test`.
- `HoTradieCard` (`ho_tradie_card.dart`) now shows the server's "why this tradie" lines (at most two, from `thTradieReasons`) as one soft line under the name and rating row, joined with " · ", up to 3 lines at large text. The lines are also added to the card's spoken label. When the server sends none, nothing is drawn, so cards with no reasons look as before.
- No golden moves: the only golden test is `gallery_goldens_test.dart` and it does not draw this card. The existing choose-a-tradie screen tests use entries without reasons.
- New test: `test/ho_tradie_card_reasons_test.dart` (two lines shown, none drawn, spoken label).
- Still open: F2.3 stays a manual task for staff.

### Batch 9 notes (R2 follow-up: staff see the match snapshot)
- Checked here (web only): `npm ci`, `tsc -b` clean, `oxlint` only the existing `CancellationSettingsCard` warning, `design:check`, `design:legacy` and `vite build` pass. **Not run here (no .NET SDK):** `dotnet build`, `dotnet test`. No migration and no schema change.
- API: `GET /api/admin/jobs/{id}` now returns `offers`, every offer on the job oldest first: tradie, response, stage, times, `matchScore` and `match` (`version`, `score`, `distanceKm`, `rating`, `hoursFit`, `factors` and `reasonCodes`). `MatchSnapshot.TryParse` reads the stored JSON and returns null for an empty or unreadable value, so one bad row never breaks the page. Offers from before R2 come back with `match: null`. Nothing about this reaches homeowner or tradie endpoints.
- Web: the job page has an "Offers" card. Each offer shows the tradie, response, stage and score, with a "Why this tradie (rule v1)" section: the reason badges and a table of each factor's value and weight, plus the new-tradie boost when it applied. A flexible job shows a dash for hours and load. Offers with no snapshot say so.
- The weights in the table are the version 1 values, written into `web/src/features/jobs/lib/matchFactors.ts`. If `MatchSnapshot.Version` goes up, update that file too.
- New tests: three in `WhyThisTradieTests` (read back what was saved, no snapshot, unreadable snapshot). No test for the admin endpoint itself (the admin test harness has no blob service, same as A1) and no web unit-test runner exists.
- Please check by hand: open a job that went through quick match in the admin web, expand "Why this tradie", and compare with the tradie's rating and distance; open an older job and see "No match details were saved".

### Batch 10 notes (small leftovers)
- **Verification banner (S4):** the "Not verified yet" banner on the tradie home now opens the setup checklist (`/tradie/setup`) instead of step 0 of the wizard. The banner cannot know which item is missing, and the checklist lists them and opens the one step that fixes each; it also shows "Go to home" once nothing is missing. `phase5_tr_home_test.dart` now expects `/tradie/setup`. Owner ran `flutter analyze` and `flutter test` locally: all green.
- **Web unit tests:** added `vitest` (`^4.1.12`, chosen because 5.x needs Node 22 and CI runs Node 20) as a dev dependency and `npm test` (`vitest run --dir src`; `--dir` keeps it away from the Playwright files in `e2e/`). First test file: `licenceForm.test.ts` (10 tests: approve rules for licence and insurance, today versus yesterday, trimmed and upper-cased request fields, local-day helper). Passed here with `tsc -b`, `oxlint`, `design:check`, `design:legacy` and `vite build`. The lock file was written with `--legacy-peer-deps` because npm's resolver crashed on vitest's optional browser-test peers; a plain `npm ci` from it works.
- **CI:** `npm test` now runs in the `web-build-test` job of `.github/workflows/ci.yml` (after Lint, before Build). Owner ran all tests locally: all green.
- **Still open:** nothing. The three decisions are in batch 11.

### Batch 11 notes (owner decisions and GST copy)
- **GST wording (S3, decided):** follows D8. A GST-registered tradie's listed rates and quotes include GST; an unregistered tradie cannot charge GST. The rate screen (`TrOnboardingStep1Trades`) now has a hint under "Services and hourly rates" (key `rate_gst_hint`): enter the rate including GST if registered, otherwise the normal rate. It is one neutral line, not driven by the GST switch, because the switch is set later on the payout step.
- **Payout step copy fixed:** it said "Homeowners see your prices with GST added", which contradicts D8 (nothing is added). It now says rates and quotes are treated as including GST and homeowners see "Incl. GST", or "No GST charged" when off. The comment in `tradie_onboarding_viewmodel.dart` was corrected the same way.
- **24-hour hold (decided):** keep `Matching:ExhaustedHoldHours` at 24. Still worth checking by hand: the homeowner screen says we are still looking and when it will give up, and the logs show no failed hold-expiry scheduling.
- **Staff "re-run matching" button (decided: not building):** staff can already cancel or re-offer from the admin job screens, and the homeowner can retry during the hold. Revisit only if staff get stuck; the no-tradie-available alert will show when.
- **E2E:** no 13b batch touched `web/e2e` or `mobile/integration_test`. The follow-ups (what the persona fabric and scripts now get wrong, new flows `eligibility_gates` and `booking_hourly_no_match_hold`, amended flows) are in `12_e2e_flow_unification_plan.md` section 4.5 and task U0.5.
- Mobile change not compiled or run here (no Flutter SDK, copy and one widget key only): run `flutter analyze` and `flutter test`. No widget test was added for the hint.

## Decisions (owner)

### D1 Which services need a licence: configurable per service
- Decided: make it configurable. `Service.RequiresLicence` and `LicenceBoard` already exist; add an admin screen to edit them per service.
- This unlocks A2: a licence is accepted for a service only if its board matches (an EWRB licence cannot open plumbing).
- Defaults: electrical (EWRB); plumbing, gasfitting and drainlaying (PGDB), because NZ law restricts most of that work to licensed people.
- Carpentry and roofing: off by default. As the 13a audit noted, the LBP requirement attaches to restricted building work, not the whole trade.
- Verify: have a qualified adviser confirm the defaults. This is not legal advice.

### D2 Insurance: not required to go live, but a visible badge and ranking factor
- Checked Builderscrack, the main NZ comparator: insurance is optional, staff review the Certificate of Currency, and verified status drops when the policy expires. Some categories require public liability (e.g. its IKEA installer programme). It is one marketplace, so this is a signal, not a full trend.
- Decided: keep it as a badge and ranking factor, as it is today.
- Configurable per service: add a "requires insurance" flag next to the licence one, so higher-risk services can require it later without code changes.
- Expiry: reuse the licence expiry reminders (A6).

### D3 Identity check for unlicensed services: government ID plus business or address proof
- Builderscrack asks for an NZBN, ID and proof of address. Companies give an NZBN and a director's full NZ driver licence. Sole traders give their own licence plus a bank statement, IRD letter or utility bill. They also check the Companies and Insolvency registers.
- Decided: new credential type "Identity". It needs a photo ID matching the profile name, and proof of address for sole traders. NZBN is added if they have one.
- Staff check: the name should match the payout account name, which the new bank-verify action (A7) supports.
- Effect: identity decides whether a tradie is verified. A licence only unlocks licensed services. This also fixes S1, where any approved file currently verifies a tradie (A5).

### D4 Verified tradies keep access during document re-check: yes
- Mostly works already: a new pending upload does not touch an existing approval.
- Rule: access changes only if the re-check is rejected, or when a licence date passes.

### D5 Primary trade: remove from matching, keep an optional headline trade for display
- Eligibility comes from the services the tradie has priced (the audit's proposal), matching the MVP decision that tradies can serve several trades.
- A tradie can pick one headline trade from their selected trades for the public profile, stored as the enum, never free text. This ends the Plumbing/Plumber mismatch for good.
- Closes G3.

Phase 2 notes (batch 3: A3, A4, A6, A7, A8; tested, all green by the owner):
- Gaps from this batch are tracked as A9 to A13 above.
- Checked here: web `npm ci`, `tsc -b` clean, `oxlint` only the existing `CancellationSettingsCard` warning, `design:check`, `design:legacy`, `vite build`. **Not run here (no .NET SDK):** `dotnet build`, `dotnet test`, `dotnet ef migrations has-pending-model-changes`. The migration and snapshot were written by hand, so please run the pending-changes check first. Mobile untouched.
- Schema (`20261201020000_ApplicationReviewOverridesAndLicenceExpiry`): `TradieProfile` gains `VerifiedOverrideById/Reason/AtUtc`, `ReviewClaimedById/AtUtc`, `BankVerifiedById/AtUtc`; `TradieCredential` gains `RejectReasonCode`, `ExpiryReminderStage`, `ExpiredNoticeSentUtc`. The migration also marks tradies who are verified with no approved Identity document as manually verified ("Verified before identity checks existed"), so a later Identity rejection cannot silently un-verify them.
- A3: new `AdminApplicationsController` (`/api/admin/applications`): list (tradies with a pending document, oldest first, SLA colour, claim), `reject-codes`, detail (documents with signed links, readiness checklist, eligibility reason codes, override and payout state), `POST/DELETE {userId}/claim` (`?takeOver=true`). SLA: green under 24 h, amber from 24 h, red from 48 h of the oldest pending document. A claim is a soft lock that lapses after 60 min; reviewing a credential while someone else holds a live claim returns 409. Reject codes: `unreadable`, `name_mismatch`, `wrong_document`, `wrong_board`, `expired`, `incomplete`, `other`. Rejecting takes a code, a note, or both; with only a code the tradie sees the code's standard wording; `other` needs a note (web enforces it, API needs one of the two). Web: Applications in the sidebar, list and detail pages. The old credential queue still works unchanged.
- A4: `POST /api/admin/users/{id}/verify` is **removed**. Use `POST /api/admin/applications/{userId}/verify-override` `{ reason }` and `.../verify-override/revoke` `{ reason }`; both need a reason (max 500) and are audited. `IsVerified` after an Identity review is now "approved Identity exists OR override set". Overriding a tradie already verified by Identity returns 409. The user list "Verify" action now opens the application review; the user page button reads "Verify manually" and asks for a reason.
- A6: `LicenceExpiryJob` (Hangfire `licence-expiry-job`, daily 19:00 UTC). New events `licence_expiring` (push, email fallback), `licence_expired` (critical email) and `licence_expired_staff_alert`. The expired message lists the services that pause (licensed services with no other valid licence for that board). The pause itself was already automatic. Insurance expiry is **not** covered: insurance has no expiry date field yet.
- A7: `POST /api/admin/applications/{userId}/bank-verification` `{ verified, note? }` sets `BankAccountVerified` with who and when, audited as `bank.verify` / `bank.unverify`. Requires payout details. Editing bank details already clears the flag. Shown on the application and user pages ("Account name matches"). **Not enforced:** payouts still do not require it.
- A8: `EligibilityReasons` holds the stable codes shared with `TradieEligibility` (`account_not_active`, `unavailable`, `no_rate_for_service`, `not_licensed`, `blocked`, `out_of_area`) plus profile-only `offline` and `no_location`. `AdminTradieDetailsDto.EligibilityReasons` carries them; `EligibilityIssues` text is kept for compatibility. The user page lists code and message.
- New tests: `ApplicationReviewTests`, `EligibilityReasonTests`, `LicenceExpiryTests`. Existing test to watch: `NotificationPolicyTests` (three new events and rows).
- Please check by hand: claim in one browser and open the same application as another staff user (approve should be disabled, take over works); reject with each code; verify manually, then reject the Identity document and confirm the tradie stays verified; remove the override; trigger `licence-expiry-job` with a licence expiring in under 30 days and one expired yesterday.

Phase 2 follow-ups and Phase 3 notes (batch 4; not compiled or run where written, please test):
- Checked here: web `tsc -b` and `oxlint` only. Not run: `dotnet build`, `dotnet test`, `flutter analyze`, `flutter test`. No migration was added.
- A9: insurance reuses `TradieCredential.LicenceExpiresUtc` and the `licence_expiring` / `licence_expired` events. Approving insurance via `POST /api/admin/credentials/{id}/review` now needs `licenceExpiresOn` (future date). Insurance approved before this has no date and keeps its badge. The badge is recomputed on review and by the daily job.
- A10 (decision: blocks, not ranks): `TradieEligibility` returns `NoInsurance`; the admin card shows `no_insurance`; quotes return a refusal message; accept returns `tradie_not_insured`. Homeowner-facing request errors still read as "not available" so nothing is disclosed.
- A11 (decision: hold from batches only): unchecked payouts stay Pending and join a later batch once verified. `PayoutQueueItemDto.BankAccountVerified` is new; the queue links unchecked tradies to their application. `ProcessPayoutAsync` is unchanged. `NotificationN5StaffAlertTests` now seeds a verified profile.
- A12: pushes of type `licence_expiring` / `licence_expired` open `/tradie/onboarding?step=2`. A rejection with a code and a note now stores "standard wording + note" (just the note for `other`), so the app shows it as before.
- A13: `ApplicationReview.RejectionError` is the rule.
- G1: `MatchingService` prefilters in SQL, then `KeepEligibleAsync` applies `TradieEligibility.CheckNewWorkAsync` per candidate. `BoardJobNotifyJob` did its own licence check (no board, no expiry); it now uses the rule and stops at the notify cap after filtering. The find-a-tradie service search has no homeowner, so it still applies licence and insurance in SQL and blocks at request time.
- G2: `RouteGateMatrixTests` runs nine tradie situations against every route.
- G3: matching no longer reads `TradeType`; it uses `TradieRate` for the job's service. `TradeType` stays as the display headline and already holds only `TradeCategory` names (F1.2), so no new column was needed.
- Please check by hand: approve an insurance document and see the date field; run `licence-expiry-job` on an insurance certificate that expired yesterday; create a payout batch with one checked and one unchecked tradie; tap an expiry push in the app.

# 13a — Audit: tradie onboarding to matching

> **Audited:** 2026-11-30 at `45c7b14` (static code reading, nothing run) · **Tasks:** [13b](13b_tradie_onboarding_tasks.md)

## Summary

Tradies who set up through the current app are left out of Quick match and the Choose-a-Tradie list, even after approval. The primary trade chips save values such as `Plumbing`, while matching only accepts `Plumber`. Fix this and the credential gaps before inviting more tradies.

| Priority | Problem | Effect |
| --- | --- | --- |
| P0 | Primary trade values never match job categories | Excluded from Quick match and Choose-a-Tradie |
| P0 | The app uploads every document as a trade licence | Approving an insurance certificate unlocks licensed work |
| P0 | One approved licence covers every licensed service | A plumbing licence also passes for electrical work |
| P0 | Direct request skips licence, block, radius and trade checks | Gates can be bypassed through the API |
| P1 | Email sign-up tradies skip the setup wizard | They land on an empty dashboard |
| P1 | Staff see "Eligible" for tradies matching will never pick | Support cannot diagnose "I get no jobs" |

Recommended order: hotfix the P0 items, then rebuild trade and rate setup, then the staff review flow, then ranking.

## Onboarding and profile setup

The wizard has four steps (work area, trades, documents, payout), but nothing tells a tradie what is still missing before jobs can arrive.

| # | Pri | Finding | Evidence |
| --- | --- | --- | --- |
| O1 | P1 | Only Google sign-up opens the wizard. Email sign-up goes to `/tradie` after the code is verified. | `auth_viewmodel.dart:109`, `role_select_screen.dart` |
| O2 | P1 | Editing "Services and rates" or "Credentials" reopens the whole wizard at step 1. | `profile_screen.dart:378, 390` |
| O3 | P1 | Working days can be switched on or off, but hours cannot be edited. Every day stays 08:00–17:00. | `tr_onboarding_steps.dart:149`; `setDayTimes` has no UI caller |
| O4 | P1 | Rejection reasons are never shown in the app. The row shows file name, type and status only. | `tr_onboarding_steps.dart` verification step |
| O5 | P1 | No document type picker. Every upload is sent as `License`. | `tr_onboarding_screen.dart:72` |
| O6 | P1 | Service radius is collected and shown to staff, but matching ignores it and uses 25 or 50 km. | `MatchingService.cs` |
| O7 | P1 | GST registration cannot be set anywhere. Every tradie stays "No GST charged". | `IsGstRegistered` has no writer |
| O8 | P1 | Bank account "verified" can never become true. The app promises re-verification, but no action performs it. | Only write sets it to `false` |
| O9 | P2 | Business name and licence number are not collected in the wizard. | Wizard profile payload |
| O10 | P2 | If geocoding fails, the save still succeeds with no location, so the tradie is silently unmatchable. | `ProfileService.cs:384` |
| O11 | P2 | All steps can finish with no documents and no bank details, with no "what happens next" screen. | `finishSetup` |

### Proposed setup

1. Send every incomplete tradie to a **setup checklist**, whatever the sign-up method.
2. Show five items, each with its own screen and save: work area and hours; trades and rates; credentials; GST and payout; business profile.
3. Show one account state at the top: *Incomplete → Waiting for review → Action needed → Live*.
4. Have the API return that state and the missing items (`GET /api/tradie/readiness`), so app and admin read the same answer.
5. Open profile rows straight on their own screen, not on the wizard.

## Primary trade and rate screen

The screen asks for a trade twice, in two vocabularies, and only one of them is understood by the server.

| Chip the tradie taps | Value matching expects |
| --- | --- |
| Plumbing | Plumber |
| Electrical | Electrician |
| Carpentry | Builder |
| Painting | Painter |
| Landscaping | Landscaper |
| Cleaning | none (no such category or service) |
| Handyman | General |

None of the seven chips equals a server value (`MatchingService.cs:103, 237, 370`). The previous wizard built this list from the service catalogue; the v2 screen hard-codes it (`tr_onboarding_steps.dart:223`). `scripts/e2e-personas.py` already warns that "Plumbing" never matches, but it sets the trade through the API, so it does not exercise the chips.

Other causes of confusion:

- All 10 services are listed flat, whatever primary trade was chosen.
- Nothing marks which services need a licence, or which board issues it.
- The rate field says "Hourly rate ($)" with no GST basis. The GST note sits on the next step.
- Unticking then re-ticking a service shows the old rate, but saving says it is missing.
- The profile screen has a free-text "Trade Type" box, so any typo removes the tradie from matching (`profile_screen.dart:582`).
- A tradie can price services in several trades, but Quick match and Choose-a-Tradie only use the primary one. The project board ignores it.

### Proposed design

1. **Remove "primary trade" from matching.** Eligibility comes from the services the tradie has priced. This matches the MVP decision that tradies may serve several trades.
2. **One screen, grouped by trade.** Pick one or more trades, then see only their services.
3. Each service row shows: rate per hour, "incl. GST" or "no GST", and a licence tag such as "Needs EWRB".
4. Offer "use this rate for all selected services".
5. Show a preview of what the homeowner sees.
6. If a headline trade is still wanted for profiles, derive it or let the tradie pick from their selected trades. Store the enum, never free text.

### Hotfix for existing data

- [x] Send enum values from the chips and drop `Cleaning`. *(landed as 13b F1.1–F1.3; chips are now catalogue-driven via `tradeOptionsFor`, not a hard-coded list)*
- [x] Validate `tradeType` against the enum in `ProfileUpdateValidator`. *(done: `TradeCodes.TryNormalize` in `ProfileValidators.cs`)*
- [x] Migrate stored values: Plumbing→Plumber, Electrical→Electrician, Carpentry→Builder, Painting→Painter, Landscaping→Landscaper, Handyman and Cleaning→General. *(13b F1.3)*
- [x] Replace the free-text box with the same picker. *(13b F1.4)*
- [x] Add a widget test asserting every chip value exists in the server enum. *(superseded: chips come from the service catalogue itself; `category_tree_test.dart` covers `tradeOptionsFor`)*

## Staff approval flow

Staff approve single files, not tradies, and the queue does not show enough to judge either.

| # | Pri | Finding |
| --- | --- | --- |
| S1 | P0 | Any approved file, including "Other", makes the tradie verified (`AdminService.cs:1087`). |
| S2 | P0 | Approval records no licence number, board, class or expiry date. Nothing ever expires. |
| S3 | P1 | The "Verify NZBN" button sets verified with no NZBN field, no document and no reason (`AdminService.cs:467`). |
| S4 | P1 | Reviewing any later file recalculates the flag and can silently undo a manual verification. |
| S5 | P1 | The queue has no submitted date, age, services, rates, registration number or earlier rejections. |
| S6 | P1 | The approve dialog says the tradie becomes eligible for matching, which is often untrue. |
| S7 | P1 | The user page lists credentials without a document link or approve action. |
| S8 | P1 | The "Job suggestions" card does not check trade category, so it can show eligible for an unmatchable tradie. |
| S9 | P2 | No claim or lock. A second staff member can overwrite a decision. |
| S10 | P2 | Rejection is free text only, with no standard reasons or "ask for more" outcome. |

### Target flow

```mermaid
flowchart LR
  S[Tradie submits<br/>type, number, expiry, file] --> R[Staff claims and checks<br/>public register, name, date]
  R --> A[Approved<br/>unlocks matching services]
  R --> N[Action needed<br/>rejected or more info]
  N -->|fix and resubmit| S
  A --> E[Expiring soon<br/>remind at 30 and 7 days]
  E --> X[Expired or revoked<br/>licensed services paused]
  X -->|upload renewal| S
```

Review screen and rules to build:

- One **tradie application** view: profile, services, rates and every document side by side, with a checklist.
- Approval captures licence number, board or class and expiry, plus a link to the register checked ([LBP](https://www.lbp.govt.nz/do-i-need-an-lbp/find-an-lbp/), PGDB, EWRB).
- Approval states exactly which services it unlocks.
- Queue sorted by waiting time with an SLA colour, like the payments queue. Add claim, reason codes and bulk triage.
- Replace "Verify NZBN" with a manual override that needs a reason, is stored separately and survives recalculation.
- Track three separate facts: identity verified, licensed (per board), insured.

## Request gating

Each route to a tradie applies its own copy of the rules, so the same person is blocked on one route and allowed on another.

| Route | Licence | Blocks | Radius | Primary trade | Online | Available |
| --- | --- | --- | --- | --- | --- | --- |
| Quick match | Yes | Yes | Yes | Yes | Yes | Yes |
| Choose-a-Tradie list | Yes | Yes | Yes | Yes | Yes | Yes |
| Find-a-tradie search | **No** | **No** | Yes | No | Yes | Yes |
| Direct request | **No** | **No** | **No** | No | Yes | Yes |
| Project board and board quote | Yes | Yes | Yes | No | No | No |
| Invited quote | **No** | **No** | **No** | No | No | No |
| Accept offer or quote | **No** | **No** | **No** | No | No | No |

All routes except accept also require the verified flag and an active account; accept rechecks neither. Every route that picks by service requires a rate for it.

- **Direct request is the main hole** (`OfferService.cs:127`). Calling the API with any tradie ID skips licence, block and radius rules. An invited quote then inherits the gap.
- **Licence is not scoped.** Any approved `License` file passes every licensed service. SPECS §3 requires the right licence board; the code never reads `LicenceBoard`.
- **State can change after the offer.** A revoked licence or new block does not stop acceptance.

### Proposed eligibility model

Build one `TradieEligibility` service used by every route, returning *allowed* or a list of reason codes.

| Gate | Rule | Applies at |
| --- | --- | --- |
| Account | Active, identity verified | all routes and accept |
| Service | Has a rate for the job's service | all routes |
| Licence | Approved, in date, correct board or class for that service | all routes and accept |
| Safety | No block either way, no suspension | all routes and accept |
| Area | Within the smaller of the tradie's radius and the platform limit | list, match, request, quote |
| Presence | Available and online | instant offers only |

Show the same reason codes to staff (user page), to the tradie ("why am I not getting jobs") and in API errors.

## Suggestions and ranking

Ranking today uses only distance (50%), rating (35%) and working weekday (15%).

- The weekday is taken from UTC. A Monday morning job in New Zealand is scored as Sunday.
- Working hours are ignored; only the day counts.
- A new tradie scores zero on rating, so they rank behind rated tradies at similar distance.
- The rating used here counts all reviews, including still-blind and flagged ones. Profiles exclude those (`MatchingService.cs:627`).
- Acceptance history, timeouts, cancellations and completed jobs do not affect the order.
- When no candidate remains, Quick match cancels the job.

### Proposed ranking

Apply the hard gates first. Credentials that are legally required are never a score, only a gate. Then rank the eligible tradies. The weights below are starting values to tune, not measured ones.

| Factor | Weight | How to measure |
| --- | --- | --- |
| Distance | 30% | Against the tradie's own radius |
| Rating | 25% | Revealed reviews only, smoothed toward the platform average |
| Schedule fit | 15% | Day and hours in Pacific/Auckland |
| Responsiveness | 10% | Share of offers answered, and how fast |
| Reliability | 10% | Completions against cancellations and no-shows |
| Trust extras | 5% | Approved insurance and extra certifications |
| Current load | 5% | Booked and in-progress work near the requested time |

- Give new tradies a neutral rating and a small, time-limited boost.
- Keep price out of the default order; homeowners can already sort by rate.
- Show reasons on each card, such as "Licensed (EWRB), insured, 4 km, free Tuesday".
- Store the factor values with each offer, so staff can explain and tune results.
- If no one is eligible, keep the job open, tell the homeowner and alert staff before cancelling.

This stays rule-based, within the MVP's exclusion of ML matching.

## Improvement plan

Five phases, in order. Sizes are rough estimates for one developer: S is 1–2 days, M is 3–5, L is 1–2 weeks.

| Phase | Work | Size | Done when |
| --- | --- | --- | --- |
| 0. Hotfix | Trade chip values, data migration, enum validation | S | An app-onboarded plumber appears for a plumbing job |
| 0. Hotfix | Document type picker; staff re-check of every approved "License" file | S | Insurance can no longer unlock licensed work |
| 0. Hotfix | Licence, block and radius checks on direct request, search, invited quote and accept | M | Each bypass has a failing-then-passing test |
| 1. Setup | Checklist, readiness endpoint, routing for email sign-ups | M | Every incomplete tradie sees what is missing |
| 1. Setup | New trade and rate screen; separate edit screens; editable hours; rejection reasons | L | A rate edit takes one screen and one save |
| 1. Setup | GST, business name, licence number fields | S | Homeowner price labels reflect GST status |
| 2. Approval | Licence board, class, number and expiry; service mapping | L | A plumbing licence cannot unlock electrical work |
| 2. Approval | Application review view, claim, SLA, reason codes, audited override | L | Staff decide without leaving the screen |
| 2. Approval | Expiry reminders and auto-pause; bank verification action | M | Expired licences stop matching the same day |
| 3. Gating | Single eligibility service and reason codes | M | All routes share one test matrix |
| 4. Ranking | New factors, time-zone fix, review filter, explanations, no-match handling | L | Each suggestion can show why it ranked there |

The weekday time-zone fix and review filter are small and can ship with phase 0.

### Tests to add

- [x] End to end through the real UI: sign up, pick chips, get approved, receive a request. *(covered across harnesses: `tradie_setup_scenes.dart` integration test + persona fabric `signup_tradie` / `tradie_verification` / booking flows)*
- [x] Table-driven gate tests: every route against every gate. *(13b G2 `RouteGateMatrixTests`)*
- [x] A New Zealand morning job during daylight saving. *(13b F4.1; `RankingFactorsTests.Hours_fit_takes_the_day_in_New_Zealand_not_UTC` uses a NZDT fixture)*

### Measures to track

- Share of new tradies reaching *Live*, and median days to get there.
- Median credential review time, and rejection rate by reason.
- Share of jobs ending `no_tradie_found`.

## Decisions needed

- [x] **Which services really need a licence?** *(decided, 13b D1: configurable per service, carpentry/roofing off by default; adviser check still noted there)*
- [x] Is insurance required to go live, or only a badge and ranking factor? *(decided, 13b D2: badge + ranking factor, `RequiresInsurance` flag stored)*
- [x] Can unlicensed services go live on identity checks alone, and what counts as an identity check? *(decided, 13b D3: `Identity` credential type)*
- [x] Do already-verified tradies keep access while their documents are re-checked? *(decided, 13b D4: yes)*
- [x] Is a headline trade still wanted on public profiles? *(decided, 13b D5: optional headline, out of matching)*

## Method and limits

This is a reading of the code at commit `45c7b14` of [johnverz22/tradiehunter](https://github.com/johnverz22/tradiehunter), covering the mobile app, API and admin web. Nothing was built or run, and no production data was checked. Confirm the P0 items with a test before and after fixing. File line numbers refer to that commit. Licensing points are not legal advice.

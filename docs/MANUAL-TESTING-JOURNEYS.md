# TradieHunter — Manual Testing by User Journey

Run this **after** the automated layers are green (`python3 scripts/e2e/run.py --all`, backend and mobile unit tests, web Playwright). Automation proves the API state machine, money and permissions; this guide proves what a person sees and feels: screens, copy, realtime, devices, and the staff web.

Companions, not duplicates: [QA.md](QA.md) is the release checklist by actor; [TESTING.md](TESTING.md) §8–13 holds the deep scripted cases **MT-01…MT-14** (presence, offer lifecycle, races, full-screen alert, notifications, chat, photos, error copy). This file is organised **by journey** and adds the 13b features (setup checklist, applications review, eligibility gates, ranking, hold-open, payout bank check). Where a journey needs more depth it points to the MT case instead of repeating it.

Source of the rules below: [SPECS.md](SPECS.md), [MVP.md](MVP.md), [PRD.md](PRD.md), `docs/todos/13b_tradie_onboarding_tasks.md`, `docs/todos/12_e2e_flow_unification_plan.md`. Where code and docs disagreed, the code was followed and the difference is listed in §6.

**Contents:** 0 Setup · 1 Test data · 2 Rules cheat sheet · 3 Homeowner journeys · 4 Tradie journeys · 5 Staff journeys · 6 Time-gated, not built, doc conflicts · 7 Sign-off

---

## 0. Setup

1. Record the build: commit SHA (`git rev-parse --short HEAD`), `JobFlow:Version` (2 in `backend/appsettings.json`), API URL, devices + OS, and every setting you change (restore each one).
2. Credentials, stack, and base accounts — unzip `qa-credentials.zip` into `<repo-root>/qa-credentials/` (so `.env`, `backend/*.json`, `mobile/.env*.json`, `mobile/android/app/google-services.json`, `mobile/ios/Runner/GoogleService-Info.plist`, `web/.env` are inside), then run `./dev.sh qa --fresh` (macOS/Linux) or `.\dev.ps1 qa -Fresh` (Windows PowerShell). It copies the credentials into their repo paths, wipes Docker volumes, starts the stack, waits for API + `AdminSeedService` + MailHog, and seeds base accounts + pending credentials (omit `--fresh`/`-Fresh` to keep existing data, add `--build`/`-Build` to rebuild images, `--personas`/`-Personas` to also run `e2e-personas.py`):

```sh
# macOS / Linux:
./dev.sh qa --fresh                                # or: make qa-fresh
./dev.sh android2                                  # or: android | ios | ios2 | web
# Windows (PowerShell):
.\dev.ps1 qa -Fresh
.\dev.ps1 android2                                 # or: android | android-attach | web
```

3. Tools open all run: **MailHog** (OTP and email checks), **Hangfire** `/hangfire` (Superadmin; trigger jobs), a **psql** shell (`docker compose exec -T db psql -U fixo -d fixo`).
4. Devices: **HO** (homeowner app), **TR** (tradie app, second device for a second tradie), **ADMIN** (web, Staff and Superadmin in separate browser profiles).
5. `LINZ_API_KEY` must be set for address search. Without it, post through the API with coordinates (see TESTING.md) and note it in the run.

**Ground rules (every journey):** assert the state-change triple (SignalR event on the other device, `JobStatusHistory` row with `ActorRole` + reason, correct status) · screens update without refresh · no invented data (missing shows as unavailable, never `0` / `$0.00`) · exact 2-dp money · "TradieHunter" in every title and push (never "Fixo") · check light/dark and text scale 2.0 once per journey · never paste tokens or passwords into bug reports.

---

## 1. Test data

All passwords `Test1234!` (dev only). Emails `qa+<run>-<label>@fixo.test` (use a fresh `<run>` per pass). Phones `+64 21 555 01NN`.

### 1.1 Accounts

| Label | Role | Profile to set up | Rate (incl. GST if registered) |
|---|---|---|---|
| **HO-1** | Homeowner "Sarah Thompson" | Verified by OTP | n/a |
| **HO-2** | Homeowner "Daniel Wong" | Used for owner-only / blocked checks | n/a |
| **HO-X** | Homeowner | Registered, OTP **not** entered | n/a |
| **TR-A** | Plumber "James Ruru", Ruru Plumbing Ltd | Plumbing + Gasfitting, GST **on**, insured, PGDB licence | $80.00/h |
| **TR-B** | Plumber "Aroha Patel" | Plumbing, GST **off**, insured, PGDB licence | $90.00/h |
| **TR-C** | Electrician "Mike Chen" | Electrical Wiring, **no licence yet** (gate tests) | $95.00/h |
| **TR-D** | Builder "Tama Walker" | Decking + Carpentry, GST **off**, uninsured | $70.00/h |
| **TR-E** | Builder "Priya Nair" | Decking + Carpentry, GST **on**, insured | $75.00/h |
| **TR-FAR** | Plumber in Hamilton | Plumbing, approved licence (out-of-area check) | $85.00/h |
| **TR-NEW** | Fresh tradie, nothing filled in | Used for the setup checklist journey | n/a |
| **STAFF** | `staff@fixo.test` | Applications, payments, payouts, disputes, users | n/a |
| **SUPER** | `admin@tradiehunter.nz` / `Admin1!TH` | Settings, invites, Hangfire | n/a |

Seeded demo accounts also exist: `homeowner@tradiehunter.nz` / `tradie@tradiehunter.nz` (`Demo1!TH`). Keep them out of matching tests (park them with `POST /api/profile/availability {"available": false}`) so offers go only to the TR-* accounts.

### 1.2 Addresses (Auckland, LINZ search)

Type the **street number and name**; pick the suggestion. Search ANDs every token against the LINZ `full_address`, so do not add words like "CBD" or a postcode that is not in the record.

| Use | Address to type | Approx. lat, lng | Notes |
|---|---|---|---|
| Job JA1 | `8 Ponsonby Road, Ponsonby, Auckland` | -36.858, 174.745 | Main job address |
| Job JA2 | `70 Symonds Street, Grafton, Auckland` | -36.856, 174.768 | Second job |
| Job JA3 / TR-A base | `1 Queen Street, Auckland Central, Auckland` | -36.8485, 174.7633 | ≈ 2 km from JA1; project job |
| TR-B base | `120 Dominion Road, Mount Eden, Auckland` | -36.876, 174.764 | ≈ 3 km from JA1 (confirm it resolves) |
| TR-E base | `200 Great South Road, Greenlane, Auckland` | -36.889, 174.790 | ≈ 6 km (confirm it resolves) |
| TR-D base | `14 Hurstmere Road, Takapuna, Auckland` | -36.787, 174.774 | ≈ 9 km, inside 25 km (confirm it resolves) |
| TR-FAR base | `301 Victoria Street, Hamilton Central, Hamilton` | -37.787, 175.279 | ≈ 100 km, must never appear (confirm it resolves) |
| Unplaceable | `999 Nowhere Road, Atlantis` | none | Must fail with the server message (S7) |

If a "confirm it resolves" address gives no suggestion, pick the nearest suggestion in the same suburb.

### 1.3 Documents, banking, files

| Item | Value |
|---|---|
| Licence (TR-A, TR-B) | Board `PGDB`, number `PL-204518`, class `Plumber`, expiry **today + 365 days** |
| Licence (TR-C) | Board `EWRB`, number `EW-654321`, expiry today + 365 days (approve it during the gate journey) |
| Wrong-board test | Give TR-C a `PGDB` licence first; it must **not** open Electrical Wiring |
| Insurance (TR-A, TR-B, TR-E) | Certificate PDF, expiry **today + 300 days** |
| Identity | Photo-ID PNG named like the tradie, plus a proof-of-address PDF |
| Payout (TR-A) | Account name `Ruru Plumbing Ltd`, number `12-3456-0123456-00` (obviously fake, never use a real account), business name `Ruru Plumbing Ltd`, registration `PL-204518`, GST on |
| Job photos | Three JPEGs ≤ 10 MB (kitchen tap, under-sink trap, isolation valve); one 11 MB JPEG for the size error; six images for the 5-photo cap |
| Receipt | `receipt-400.00.png` (and a copy of the same file to test duplicate detection) |

### 1.4 Job content

| Field | Hourly job | Project job |
|---|---|---|
| Service | Plumbing (id 1) | Decking (id 6) |
| Title | `Leaking kitchen mixer tap` | `Replace rotting deck boards and rebuild stairs` |
| Description | `Mixer tap drips overnight and the trap under the sink leaks when the dishwasher runs. Access via the side gate, dog is friendly.` | `About 24 m² of decking, pine boards rotting at the south end, stair stringers need replacing. Existing rail can stay.` |
| Timing | Flexible (no dates) | Specific date: today + 14 days |
| Extras | Optional estimated hours `3` (if the form offers it) | Budget `$8,000.00`–`$12,000.00`, materials by tradie, site visit welcome, notes, 2 attachments |

### 1.5 Worked money examples (exact)

Hourly job, TR-A rate **$80.00**, estimate **3 h** (estimated total **$240.00**):

| Case | Hours | Labour | Approved adj. | Final | Expect |
|---|---|---|---|---|---|
| Within tolerance | 3.25 | $260.00 | $0.00 | **$260.00** | no banner (limit $276.00 = 240 × 1.15) |
| Over tolerance | 3.5 | $280.00 | Materials $120.00 | **$400.00** | "higher than estimate" banner |
| Payout, labour only (default) | | | | gross $400.00 | commission 12.5% × 280.00 = **$35.00**, net **$365.00** |
| Payout, `LabourAndAdjustments` | | | | gross $400.00 | commission **$50.00**, net **$350.00** |

Cancellation (defaults, estimated total $240.00, admin-configurable): booked fee = 10% = $24.00 (clamped $20.00–$100.00), tradie share 80% = **$19.20**, platform **$4.80**.

Project quotes (GST rule and s362F boundary): Fixed **$9,500.00**; EstimateRange **$9,000.00–$11,000.00**; boundary quotes **$29,999.99** (books without contract), **$30,000.00** and **$45,000.00** (contract confirmation required).

---

## 2. Rules cheat sheet

**Roles:** only Homeowner and Tradie self-register; Staff and Superadmin by invite (24 h token, Superadmin only). `register` with a staff role → 400. Six bad logins → 429.

**Job path (v2):** `Requested → Booked` (tradie accepts before expiry) `→ InProgress` (check-in) `→ AwaitingConfirmation` (check-out with final hours) `→ AwaitingPayment` (homeowner approves) `→ PaymentReview` (receipt) `→ Completed` (staff verify, payout `Pending`). Any pre-Completed state can cancel; any active state can dispute. Flow version is stamped on the job, so v1 jobs keep the old pay-before-booking rules.

**Requests and offers:** hourly job = one pending request (`409 pending_request_exists`). Expiry ASAP 20 min, Flexible 180 min (config). Decline/timeout leaves the job `Requested`, no auto-broaden. Re-ask: allowed after withdraw or timeout, blocked after decline (`tradie_already_declined`). Accept after expiry → `offer_expired`. Project: up to **3** concurrent quote requests (a 4th → 409), quote validity 72 h. No chat before `Booked`.

**Who can take a job (one rule, `TradieEligibility`):** account active, verified (approved Identity **or** staff override), available **and** effectively online (grace 3 min), has priced the service, not blocked, inside `min(tradie radius, 25 or 50 km)`, licence from the service's board and unexpired when the service requires one, insurance when the service requires it. Reason codes: `account_not_active`, `unavailable`, `no_rate_for_service`, `not_licensed`, `no_insurance`, `blocked`, `out_of_area` (+ admin-only `offline`, `no_location`). Seeded licensed services: Plumbing and Gasfitting `PGDB`, Electrical Wiring `EWRB`; the rest off.

**Ranking:** distance 30, rating 25, hours fit 15, responsiveness 10, reliability 10, trust 5, load 5 (a Flexible job drops hours and load); new-tradie boost up to +0.05; unrated = 3.5 stars for ranking only. "Why this tradie": at most two good-news lines on the homeowner card; the full snapshot is staff-only.

**Nobody eligible:** job stays `Requested` and is held open for `Matching:ExhaustedHoldHours` (24). Homeowner gets `no_tradie_available`, staff get one email, retry never alerts twice, then `no_tradie_found` cancellation if still unmatched.

**Money:** `FinalAmount = FinalHours × rate + Σ Approved adjustments`. Commission 12.5% on labour only (config). Banner when final > estimate × 1.15. Auto-approve after 48 h only inside tolerance (cap $800.00 when no estimate). Labels "Incl. GST" (tradie GST-registered) / "No GST charged". Contract notice and gate at **$30,000.00** incl. GST.

**Adjustments:** kinds Materials / ExtraLabour / Travel / Other; description ≤ 500, amount > 0, optional evidence; max 5 pending; Pending expire at 48 h (reminder 24 h); only the homeowner decides; tradie may withdraw while Pending; only Approved bills; approve is blocked (409) while one is Pending.

**Cancellation fee (v2, Booked/InProgress, homeowner):** free in the first 30 min after booking and when more than 24 h before the scheduled start; waived for `tradie_unavailable`, `tradie_no_show`, `scope_change_declined`, `emergency`, `system_failure`, `no_tradie_found`, `dispute_outcome`, `tradie_issue`; otherwise 10% of estimate (min $20.00, max $100.00) when Booked; InProgress bills elapsed hours rounded up to 0.25 h (minimum 1 h) × rate, capped at 100% of the estimate. Tradie share 80%.

**Payments:** manual bank transfer, unique reference per job, one `Payment` row reused across re-uploads, receipt SHA-256 unique (duplicate rejected). Staff queue age amber > 15 min, red > 30 min. Overdue: reminders at 24 h and 72 h, then `OverduePayment` flag blocks posting; the job stays payable.

**Payouts:** weekly batch Monday 02:00 UTC; only tradies with `BankAccountVerified` join a batch; bank details masked except last 4; Process needs a transfer reference.

**Privacy:** assigned tradie sees suburb only until `Booked`; exact address and phone from `Booked`. Credentials, receipts and evidence are private (SAS ≤ 15 min); job photos use signed URLs (30 min).

**Reviews:** blind, revealed when both submit or 7 days after completion; zero reviews shows "New to TradieHunter"; average < 3.0 after 3 reviews raises a `LowRating` flag.

**Staff review:** applications SLA green < 24 h, amber ≥ 24 h, red ≥ 48 h; a claim lapses after 60 min; licence approval needs board, number and a future expiry date; only an Identity review moves `isVerified`; reject needs a code or a note, and `other` needs a note.

---

## 3. Homeowner journeys

Format: **Data → Steps → Expect**. Tick boxes are for the run copy. Severity defaults to `[MAJOR]`; address-privacy leaks and money errors are `[BLOCKER]`. "Auto" lists what the automated run already proves, so skip re-checking it here.

### H1 Sign up, verify, sign in

*Auto:* happy-path signup + OTP, lockout, staff-role rejection. *Data:* HO-1, HO-X.

1. Sign up HO-1 (`Sarah Thompson`). Enter a wrong OTP, then use the resend timer, then paste the full 6-digit code.
2. Log in as HO-X (OTP not entered).
3. Enter the wrong password six times on HO-1.
4. Kill and reopen the app; then sign out and sign in again.

Expect: OTP email in MailHog within ~30 s with a TradieHunter subject; wrong code shows friendly copy; HO-X is routed to OTP; sixth bad login shows the lockout copy (429); session restores on relaunch; sign-out returns to login with no residue.

- [ ] OTP email · [ ] wrong/resend/paste · [ ] unverified → OTP · [ ] lockout copy · [ ] session restore

### H2 Post an hourly job

*Auto:* post via API. *Data:* JA1, hourly content §1.4, photos §1.3.

1. Open Post Job. Type `8 Ponsonby Road`; pick the suggestion. Confirm "Address selected", **no latitude/longitude fields**, **no rate picker**.
2. Edit the address text: the selection clears and rates reset. Reselect.
3. Submit empty: stays on the form with field errors.
4. Timing: Flexible (default) posts with no dates. Specific date in the **past** is refused; a future date is accepted; a date range with end before start is refused. ASAP shows no date fields.
5. Add 3 photos, then a 6th (blocked at 5), then the 11 MB image (size error, no crash).
6. Submit.

Expect: lands on `/jobs/:id/tradies`; job card shows "date TBC" for Flexible; no edit is possible once a request exists; the form is empty for the next post.

- [ ] address select/clear · [ ] no lat/lng or rate · [ ] timing rules · [ ] 5-photo cap · [ ] 10 MB error · [ ] route after submit

### H3 Choose a tradie and send a direct request

*Auto:* request/accept via API. *Depth:* TESTING MT-03 to MT-07. *Data:* TR-A, TR-B online and eligible; TR-D, TR-FAR present as negative cases.

1. On the choose list for the JA1 job: TR-A and TR-B appear with their rate; TR-A shows "Incl. GST", TR-B "No GST charged". TR-D (does not offer Plumbing) and TR-FAR (≈ 100 km away) are **absent**.
2. Each card shows at most two "why" lines (for example close, insured) under name and rating, good news only; check at text scale 2.0.
3. Sort (best, rating, distance, rate) and filters (verified, insured, available now) change the list (server-side).
4. Open TR-A's profile from the list: rate and a sticky **Request this tradie**. Open the same profile with no job context: no request button.
5. Request TR-A with the message `Side gate is unlocked, dog is friendly.` On TR the request arrives with a server-driven countdown.
6. While pending, try a request to TR-B: friendly "already have a pending request" copy.
7. TR-A accepts.

Expect: request goes to **exactly** TR-A with the rate snapshot; HO leaves the waiting screen on `Booked`; no chat existed before; history row, SignalR event and status all present.

- [ ] list filtering · [ ] GST labels · [ ] ≤ 2 reason lines · [ ] sort/filter · [ ] profile with/without job · [ ] exact tradie requested · [ ] second request copy · [ ] Booked on both devices

### H4 Quick match, then nobody eligible (held open)

*Auto:* decline/re-offer, withdraw and repost. *Data:* an Electrical Wiring job at JA2; TR-C without an EWRB licence.

1. Post the electrical job and start quick match. With TR-C ineligible and no one else offering the service, matching runs out.
2. HO sees the "No tradies available" panel saying the job is **still open** and for how long. Check the push `no_tradie_available`: tapping opens `/jobs/{id}/tradies`.
3. In MailHog: **one** staff alert email for the job.
4. Tap retry again: panel appears again, **no second** staff email.
5. STAFF approves a valid `EWRB` licence for TR-C (see S2). HO retries: TR-C gets the offer and the held-open state clears.
6. Dev shortcut: on a second held job set `"MatchingExhaustedAtUtc" = now() - interval '25 hours'` and trigger `MatchingHoldExpiryJob` in Hangfire.

Expect: job stays `Requested` (not cancelled) through steps 1–4; step 6 cancels with `no_tradie_found`, both sides told; a job with a pending offer or already matched is left alone.

- [ ] still-open panel + hours · [ ] push routing · [ ] one staff email · [ ] retry no re-alert · [ ] eligible tradie clears hold · [ ] expiry cancels

### H5 Project job and quotes

*Auto:* competing quotes, quote visibility, open board. *Data:* JA3, project content §1.4, TR-D, TR-E (+ TR-A as a third invitee), quotes §1.5.

Invite-only path
1. Switch Post Job to **Project**: hourly fields hide, project fields appear; switching back keeps shared input. Post with the 2 attachments.
2. Send quote requests to TR-D, TR-E and TR-A (3). A 4th request returns 409 with friendly copy. Jobs list shows "Quotes" with "0 of 3 quotes in".
3. TR-D submits **Fixed $9,500.00**, GST **off** (locked to the profile). TR-E submits **EstimateRange $9,000.00–$11,000.00**, GST **on**. A mismatched GST flag is refused. An hourly-with-cap quote needs cap ≥ rate.
4. HO: badge becomes "2 of 3 quotes in"; `quote_submitted` push opens the quotes screen. Compare shows price + GST label, inclusions/exclusions, start date, rating; **View quote** opens the detail sheet.
5. Accept TR-E's quote.

Expect: job books with the accepted pricing model snapshotted; TR-D's **submitted quote** shows Declined; TR-A's **pending request with no quote** shows Superseded; losing tradies' screens clear and cannot check in; the quote screen is not reachable by tradies on the homeowner route.

Contract gate
6. Repeat with quotes of **$29,999.99** (books straight away), **$30,000.00** and **$45,000.00** (contract notice; booking blocked until confirmed or attached).

Open board
7. Post a project open to the board. A non-invited tradie sees it on `/tradie/available-jobs` with **suburb only**, quotes without an invite, and cannot quote twice. An out-of-range or blocked tradie never sees it. After `Quotes.BoardWindowHours` with no valid quote the job becomes `Expired` and HO is told.

- [ ] project/hourly toggle · [ ] 4th request 409 · [ ] GST rule · [ ] quote counts/badge · [ ] compare + detail sheet · [ ] accept outcomes (Declined / Superseded) · [ ] 29,999.99 vs 30,000.00 gate · [ ] board privacy and window

### H6 Booked: address, chat, schedule, extra costs

*Depth:* MT-10 (chat), MT-11 (photos). *Data:* the JA1 job booked with TR-A, rate $80.00.

1. **Privacy:** before accepting, TR-A's request shows `Ponsonby` only, no street, phone or email. After `Booked`: `8 Ponsonby Road` and HO's phone appear. Any earlier leak is a `[BLOCKER]`.
2. **Chat:** locked before `Booked`; unlocked after. Send with quick replies ("On my way", "Running late") from TR-A; the messages list shows avatar, preview, time and unread in realtime.
3. **Schedule:** from the job screen, one side proposes a new date and time slot while `Booked`; the other confirms; the other party is pushed. A proposal after `InProgress` is refused.
4. **Extra costs (TR-A):** propose **Materials** `Replacement mixer tap cartridge and two flexi hoses`, **$120.00**, with a photo. HO gets a push and sees it. Propose a second one, **Travel** `$45.00`, and HO **declines** it with a note. Propose a third and TR-A **withdraws** it. Try amount `0` and a 501-character description: both refused.

Expect: only the approved adjustment counts toward the total; every proposal and decision is recorded; `scope_change_declined` carries no penalty.

- [ ] suburb-only then full address · [ ] chat lock/unlock · [ ] schedule propose/confirm · [ ] approve/decline/withdraw · [ ] validation errors

### H7 Complete, approve and pay

*Auto:* full v2 path via API. *Data:* §1.5 rows 1–2, receipt file, `PaymentOptions` bank details configured.

1. TR-A checks in, works, checks out with **3.5 h**. HO sees an itemised summary: labour $280.00, Materials $120.00, **total $400.00**, with the "higher than estimate" banner (limit $276.00).
2. Approve is blocked (409 copy) while an adjustment is still Pending; resolve it first, then approve. Repeat a second job at **3.25 h**, no adjustment: total $260.00, **no banner**.
3. HO taps **Approve & pay**: bank details copyable, a unique reference code shown, no placeholder account (missing details show a "contact support" state). Upload `receipt-400.00.png`: copy says "under review", not "verified".
4. STAFF Payments queue: expected **$400.00** beside the receipt, age colour, reference. **Reject** with a reason; HO sees the reason and the job returns to `AwaitingPayment`; HO re-uploads.
5. Upload the **same file** on a different job: rejected as a duplicate.
6. STAFF **Verify**: job `Completed` on both devices; payout `Pending` for TR-A: gross **$400.00**, commission **$35.00**, net **$365.00**. Commission is visible only on the tradie side.

Expect: one `Payment` row reused across re-uploads; no float artefacts (e.g. `150.0001`); history rows for every step.

- [ ] summary + banner · [ ] approve blocked while pending · [ ] no banner within tolerance · [ ] bank details/reference · [ ] "under review" copy · [ ] reject/resubmit · [ ] duplicate receipt · [ ] verify → Completed + payout maths

### H8 Blind reviews

*Auto:* eligibility. *Data:* completed job from H7.

1. HO submits 5 stars with `Arrived on time, tidy work.` TR-A **cannot** see it yet.
2. TR-A submits 4 stars; both reviews now visible.
3. Open a tradie with no reviews: shows "New to TradieHunter", never `0.0`.
4. Dev shortcut for the 7-day path: backdate `VisibleAfterUtc` and trigger `RevealReviewsJob`.

- [ ] hidden until both submit · [ ] reveal on both · [ ] no-review copy · [ ] 7-day reveal

### H9 Cancel, dispute, no-show

*Auto:* cancellations, dispute with evidence, review. *Depth:* MT-04 to MT-06.

Cancel
1. `Requested`: cancel the job; any pending offer closes as `JobClosed`, tradie told. No fee.
2. `Booked` within 30 min of booking: free. Otherwise, with reason `homeowner_changed_mind`, the sheet discloses the fee: **$24.00** on a $240.00 estimate (tradie $19.20, platform $4.80). With reason `emergency` or `tradie_unavailable`: no fee. More than 24 h before a scheduled start: free.
3. `InProgress` cancel: fee uses elapsed time rounded up to 0.25 h, minimum 1 h × $80.00, capped at the estimate. Confirm the line items sum exactly to the fee.
4. TR-A cancels a `Booked` job: confirmation sheet warns about the account flag; the flag counter rises.

Dispute
5. From `AwaitingConfirmation`, HO disputes the amount: confirm stays disabled until details are entered; attach a photo and a text note. STAFF sees chat and evidence, resolves to `Completed` or `Cancelled` with outcome full/partial/none; both users notified.

No-show
6. Reporting is only possible 15 minutes after a scheduled start (time-gated, see §6): check the button state before and after.

- [ ] cancel disclosure matches rules · [ ] fee maths · [ ] waived codes · [ ] tradie flag warning · [ ] dispute evidence/resolve · [ ] history on every cancel

### H10 Safety, notifications, profile and settings

*Depth:* MT-02, MT-09, MT-13. *Data:* HO-1 and TR-B.

1. From TR-B's public profile, **block** TR-B. TR-B no longer appears in the list or quick match; TR-B is never told they were blocked. Report TR-B from chat: STAFF sees an `Abuse` flag.
2. Notification inbox lists each event once; each push opens the right screen from foreground, background and terminated.
3. Profile and Settings rows each open a real destination (none dead); Settings does not repeat Profile items; Region with API down shows "Unavailable offline".

- [ ] block effect · [ ] block not disclosed · [ ] report flag · [ ] inbox/deep links · [ ] profile/settings destinations

---

## 4. Tradie journeys

### T1 Sign up and get to "live" (setup checklist)

*Auto:* persona provisioning (readiness `live`). *Data:* TR-NEW, address JA3 base, hours, rates, documents, payout §1.3.

1. Sign up as a tradie: you land on `/tradie/setup` (state `incomplete`) listing: work area, hours, trades and rates, credentials, payout. Business profile is optional.
2. **Work area:** type `1 Queen Street`, select it; radius default 25 km. Then change it to `999 Nowhere Road, Atlantis`: save fails with the server message and **nothing is saved**.
3. **Hours:** Mon–Fri 08:00–17:00, Sat 09:00–13:00 via the time pickers. Set an end before the start: save is refused.
4. **Trades and rates:** services are grouped by trade, "Licence needed" tag on Plumbing, Gasfitting and Electrical Wiring. Tick Plumbing, enter `80.00`, untick, re-tick: the rate box is **empty**. Read the GST hint (enter the rate including GST if registered). Pick a headline trade from the picker (no free text).
5. **Credentials:** the type picker offers Photo ID and proof of address, Licence, Insurance, Certification, Other. Upload a PDF ≤ 10 MB; an 11 MB file shows an error, not a crash. Status becomes `waiting_for_review`.
6. **Payout:** enter account name, number, business name, registration number (≤ 30 chars), GST on. Save with empty text boxes: stored values are **kept**.
7. Banner "Not verified yet" on the tradie home opens `/tradie/setup`; the checklist shows "Go to home" once nothing is missing. Sign out and in as `incomplete` / `action_needed` / `waiting_for_review` / `live`: landing route is `/tradie/setup` for the first two, `/tradie` for the others.
8. Airplane mode on Next: the step keeps your input and offers retry. Kill and reopen: saved step restores.

Expect: coordinates exist only after a confirmed address; changing bank details later clears the bank check; a failed readiness read falls back to `/tradie` and never blocks sign-in.

- [ ] checklist rows · [ ] 422 address, nothing saved · [ ] hours validation · [ ] grouped rates + licence tag + re-tick + GST hint · [ ] document types + size · [ ] payout empty text keeps values · [ ] banner → checklist · [ ] route per readiness · [ ] offline retry

### T2 Verification outcomes

*Depth:* run alongside S2. *Data:* TR-A documents.

1. After STAFF approves Identity, TR-A is verified. A **rejected** document shows the standard wording for its code, plus the note when one was added (`other` shows only the note).
2. TR-A resubmits the rejected document: it re-enters the queue as Pending.
3. STAFF rejects a **licence** while TR-A already has an approved Identity: TR-A stays verified and keeps access during a re-check (only a rejected Identity unverifies, unless staff set an override).
4. After the licence-expiry job (see §6), the `licence_expiring` push opens the documents step (`/tradie/onboarding?step=2`).

- [ ] reason wording · [ ] resubmit · [ ] verified stays during re-check · [ ] expiry push routing

### T3 Receiving and answering requests

*Depth:* TESTING MT-03 (presence), MT-07 (races), MT-08 (full-screen alert, device only), MT-09 (notifications), MT-12 (error copy). *Data:* TR-A, TR-B with the app open.

Spot-check here (then run the MT cases on hardware):
- [ ] A request shows suburb only, rate snapshot, optional message, countdown from the server expiry (change the phone clock by +10 min: countdown unchanged)
- [ ] Accept and Decline share one command; a second tap on a handled or expired offer shows friendly copy, no raw status
- [ ] Paused tradie (`isAvailable=false`) receives nothing
- [ ] Decline, withdraw and timeout each clear the request from the tradie's screen and alert without a refresh

### T4 Quote on a project

*Depth:* H5. *Data:* TR-D and TR-E, board job at JA3.

1. Open the quote sheet from a request and from the open board. GST switch is locked to the profile (TR-D off, TR-E on).
2. Submit Fixed $9,500.00 (TR-D); EstimateRange $9,000.00–$11,000.00 (TR-E). Quote cap below the rate is refused.
3. A tradie who was not licensed or insured for a gated service cannot quote (friendly refusal).
4. After the homeowner accepts another quote, your quote shows Declined and you cannot check in.

- [ ] GST locked · [ ] quote validation · [ ] gated tradie refused · [ ] losing quote state

### T5 Execution and extra costs

*Depth:* MT-10. *Data:* H6 job.

1. **Navigate / Message / Call** buttons are ≥ 48 dp and work (maps and tel need a physical device).
2. Check in, then propose the $120.00 Materials adjustment with a photo (H6); watch HO's decision arrive without refresh.
3. Check out with **3.5 h**: the summary matches H7. Cancel is behind the overflow with a confirmation sheet and the flag warning.

- [ ] action targets · [ ] check-in/out · [ ] adjustment decision realtime · [ ] cancel sheet

### T6 Earnings and payout (incl. held payout)

*Auto:* payout row created on verify. *Data:* TR-A with a verified bank account; TR-D with an **unchecked** one.

1. Earnings tiles (earned net / processed / pending / failed) for the Monday-start Auckland week show exact decimals; missing values show "—", never `$0.00`. Gross bookings are never labelled "paid".
2. Complete one job each for TR-A and TR-D. Trigger `PayoutBatchJob` in Hangfire. TR-A's payout joins a batch (`Scheduled`); **TR-D's stays `Pending`** and STAFF gets an alert.
3. STAFF marks TR-D's "Account name matches". Trigger the batch again: TR-D's payout joins a batch.
4. STAFF marks TR-A's payout `Processed` with a reference: TR-A is pushed and the processed tile updates.
5. Bank details are visible only to the owner on the tradie side.

- [ ] tiles exact/"—" · [ ] unchecked payout held · [ ] joins after check · [ ] processed push · [ ] bank owner-only

### T7 Availability and presence

*Depth:* MT-03 (full table).

- [ ] Toggle off: hidden from all lists at once; with active jobs a confirm sheet appears
- [ ] Cold start shows the server's effective online state, never a stale cached toggle
- [ ] Sign-out stops offers and pushes on that phone

---

## 5. Staff journeys (web)

Use Chrome plus one other browser; Staff and Superadmin in separate profiles.

### S1 Access and invites

*Auto:* sign-in and RBAC smoke. 

1. Signed out, open `/dashboard`: redirected to `/login`. Wrong credentials: friendly error. A non-staff account reaches `/403`.
2. SUPER invites `qa+<run>-staff2@fixo.test`; the invite email arrives; the token works within 24 h and then signs in. STAFF cannot invite (403). `/hangfire` unauthenticated is refused; works for SUPER.
3. No token in `localStorage`; logout is in the top bar; tab and sidebar say TradieHunter.

- [ ] redirect/403 · [ ] invite flow · [ ] staff cannot invite · [ ] hangfire gate · [ ] cookie auth

### S2 Applications review (13b)

*Data:* TR-A documents and a second pending tradie. 

1. **Applications** lists tradies with a pending document, oldest first, with an SLA colour. To see amber and red set `"SubmittedAtUtc"` on the oldest pending credential back 25 h and 49 h.
2. In browser 1 open TR-A's application and **claim** it. In browser 2 (other staff) open it: approve is disabled and shows who holds the claim; **take over** works; a claim lapses after 60 min.
3. Approve the **Identity** document: TR-A becomes verified. Approve a **Licence** with no fields: the dialog keeps Confirm disabled until board (suggests EWRB, PGDB, LBP), number `PL-204518`, optional class, and an expiry of **today or later** are filled in; yesterday is refused. The stored board is upper-case.
4. Approve an **Insurance** document: the expiry date is required; the insured badge appears.
5. **Reject** a document with each code (`unreadable`, `name_mismatch`, `wrong_document`, `wrong_board`, `expired`, `incomplete`) and with `other`: `other` with no note is refused; a code alone shows the standard wording to the tradie.
6. **Verify manually** (reason required). Then reject the Identity document: the tradie stays verified. **Remove** the override (reason required).
7. Bank: with payout details present, tick "Account name matches"; editing the bank details later clears it.
8. Audit log shows each action with old and new values (`user.verify_override`, `bank.verify`, credential decisions).

- [ ] SLA colours · [ ] claim/take over · [ ] Identity verifies · [ ] licence dialog rules · [ ] insurance expiry + badge · [ ] reject codes and `other` · [ ] override survives · [ ] bank check · [ ] audit

### S3 Service requirements and eligibility gates (13b)

*Data:* TR-C (wrong board), TR-D (uninsured), TR-E. **Restore every requirement you change.**

1. **Services** (`/settings/services`): open **Edit** on a service for its licence switch, board field and insurance switch.
2. Give TR-C only a `PGDB` licence: Electrical Wiring (needs `EWRB`) must not match TR-C in quick match, the tradie list or the open board; the admin user page eligibility card shows `not_licensed`. Approve an `EWRB` licence: TR-C appears.
3. Turn **insurance** on for Decking: TR-D (uninsured) drops out and the card shows `no_insurance`; a quote from TR-D is refused; TR-E stays. Turn it off again.
4. Turn on a licence for Carpentry with board `LBP`: TR-E drops from carpentry matching; turn it off and watch it return.
5. Check the other reason codes on the user page: pause TR-A (`unavailable`), deactivate TR-B (`account_not_active`), remove TR-A's Plumbing rate (`no_rate_for_service`), block (`blocked`), and TR-FAR (`out_of_area`). A tradie with the app closed shows `offline`.
6. Each change appears in the audit log as `service.update`.

- [ ] wrong board excluded · [ ] right board included · [ ] insurance gate · [ ] licence toggle follows matching · [ ] reason codes · [ ] audited · [ ] requirements restored

### S4 Payments queue, overdue view

*Depth:* H7 steps 4–6.

- [ ] Expected amount beside receipt · [ ] amber > 15 min, red > 30 min (backdate `submitted` time) · [ ] reject needs a reason · [ ] duplicate receipt refused · [ ] `/payments/overdue` lists only past-due v2 jobs

### S5 Payouts and refunds

*Data:* T6 payouts; a dispute resolved for the homeowner after payment.

- [ ] Bank number masked except last 4 · [ ] Process disabled without bank details · [ ] reference required · [ ] unchecked tradie links to the application · [ ] batch detail totals exact
- [ ] Refund queue: amounts exactly 2 dp, proof upload required, homeowner pushed the amount and reference; a v2 job has no pre-completion refund

### S6 Disputes

- [ ] Dispute detail shows chat and evidence (images load) · [ ] resolve confirmation modal · [ ] outcome full/partial/none recorded · [ ] audited

### S7 Users and flags

*Data:* HO-1, TR-B.

1. Users list, flagged filter (threshold hit), user page: profile, reviews, eligibility, online / last seen (unknown last seen shows no made-up time).
2. **Warn**, **Suspend**, **Resolve flags** work, are audited (actor, old → new) and the user is told.
3. **Deactivate** requires a note, which is stored in the audit log, shown on the user page and **not** in the email; the user cannot log in and drops out of matching, quick match, board notify and direct requests. **Reactivate** also needs a note and emails the user.
4. RBAC: Staff versus Superadmin actions as in QA.md §5.

- [ ] list/filter · [ ] warn/suspend/resolve · [ ] deactivate note not emailed · [ ] excluded from matching · [ ] reactivate · [ ] bounced-email flag

### S8 Job page (stepper, chat, Offers card)

*Data:* a quick-match job with offers, an older job from before R2.

- [ ] Stepper shows the right active step per status and is not nested in a card
- [ ] Chat transcript left, timeline right; photos load, broken ones show a fallback
- [ ] **Offers** card: each offer shows tradie, response, stage, score; expand **Why this tradie (rule v1)**: reason badges and a factor table you can sanity-check against the tradie's rating and distance (Flexible job shows a dash for hours and load)
- [ ] An older offer says "No match details were saved"; none of this appears in the homeowner or tradie apps

### S9 Settings and audit

*Auto:* quote-settings. 

- [ ] Staff sees Quotes settings read-only; Superadmin saves `1`–`720` hours; `0` and `721` are refused; new jobs use the new window and existing jobs are unchanged
- [ ] Audit log lists `settings.quotes.update` with old/new JSON, newest first

---

## 6. Time-gated checks, not built, doc conflicts

### 6.1 Forcing time (dev only; restore afterwards)

| Check | How to force | Expect |
|---|---|---|
| Offer expiry | Set the offer's `ExpiresAtUtc` into the past; trigger `OfferTimeoutJob` | Offer `TimedOut`, both sides told, job not cancelled |
| Presence grace | Edit the `Presence.GraceMinutes` row in `PlatformSettings` | Tradie drops out of lists after the grace |
| Hold expiry | See H4 step 6 | `no_tradie_found` cancellation |
| Licence reminders | Set `TradieCredentials."LicenceExpiresUtc"` to now + 20 d, run `licence-expiry-job`; then now + 5 d; then yesterday | 30-day `licence_expiring` once; 7-day once; then `licence_expired` naming the paused services plus a staff alert; no repeats on re-run |
| Insurance expiry | Same with an Insurance document | Badge drops on expiry unless another current certificate exists |
| Adjustment expiry (48 h) / reminder (24 h) | Backdate the pending adjustment; trigger `AdjustmentExpiryJob` | Status `Expired`, never billed |
| Auto-approve (48 h) | Backdate check-out; trigger `AutoCompleteJob` | Auto-approves only with no pending adjustments and inside tolerance, otherwise escalates to staff |
| Overdue payment | Backdate approval 25 h, then 73 h; trigger `PaymentExpiryJob` | Reminders, then `OverduePayment` flag, posting blocked, job stays payable |
| Payout batch | Trigger `PayoutBatchJob` | See T6 |
| Blind reveal (7 days) | Backdate `VisibleAfterUtc`; trigger `RevealReviewsJob` | Reviews revealed, users notified |
| No-show | 15 min after a scheduled start | Button becomes available; reassign or cancel; flags logged |

### 6.2 Not built or out of scope: do not file as bugs

P11 data lifecycle (purge, anonymisation) · in-app card payments, deposits, milestones · pre-booking chat · staff "re-run matching" button (decided not to build) · choose-tradie card labels like "Declined" (the block shows on tap) · Help Center (stub) · Google login on device (cannot be driven natively) · P9 leftovers (release logging, interceptor queue, in-memory access token) · materials billing outside price adjustments.

### 6.3 Doc conflicts found while writing this

| Conflict | Followed |
|---|---|
| `TESTING.md` says the cancellation fee is "not built", but `SPECS.md` §5, `CancellationFeeCalculator` and `P4CancellationFeeTests` exist | Built; H9 tests it. Fix `TESTING.md` |
| `TESTING.md` MT-01 describes four steps with a "Primary trade" step; 13b removed primary trade from matching and added the checklist | T1 |
| `SPECS.md` §12 says `JobFlow:Version` defaults to 1; `backend/appsettings.json` has 2 | Record what your stack runs |
| Sending domain `tradiehunter.co.nz` vs `tradiehunter.nz` (MILESTONES) | Check email links and sender in MailHog |

---

## 7. Sign-off

Bug template and severity: [QA.md §0 and §11](QA.md). Record skipped journeys and why (for example no physical Android 14 device, no LINZ key).

| Run | Build / commit | JobFlow | Tester | Date (UTC) |
|---|---|---|---|---|
| | | | | |

| Journey | Pass / Fail / Skipped | Bugs filed | Notes |
|---|---|---|---|
| H1 H2 H3 H4 H5 H6 H7 H8 H9 H10 | | | |
| T1 T2 T3 T4 T5 T6 T7 | | | |
| S1 S2 S3 S4 S5 S6 S7 S8 S9 | | | |
| §6.1 time-gated rows run | | | |

Settings changed and restored: ____________________

# TradieHunter — Specifications (current state, through v1.7)

> The single functional and technical spec. It describes what the system **does now**, with the v1.7 flow marked where it differs from flow version 1 (legacy). Stack and infrastructure are in [ARCHITECTURE.md](ARCHITECTURE.md); scope in [MVP.md](MVP.md).
>
> **Development rules (all code):** money is `decimal(18,2)`, never float · timestamps are UTC in storage and on the wire, localised on the client · spatial queries use EF Core LINQ + NetTopologySuite, never raw PostGIS SQL · every job status change goes through `IJobStatusService` (history + SignalR) · backend `dotnet` runs inside the `api` container · enums are stored as strings via `HasConversion`.

## 1. Roles and authentication

| Role | Notes |
|---|---|
| Homeowner, Tradie | Self-registration. `RegisterRequestValidator` accepts only these two. |
| Staff, Superadmin | Created only via invite (`POST /api/admin/staff/invite`, Superadmin only; 24 h token). Inviting (including a re-sent invite) is audited as `staff.invite` (actor: the superadmin) and accepting it as `staff.activate` (actor: the invitee). Until accepted the account is inactive with no password, and sign-in answers 401 `invite_pending`: "This invite hasn't been accepted yet. Use the link in your invite email." (a deactivated account still answers "Account is deactivated."). There is no `Admin` role. Passwords are 12+ characters and refused if found in a known breach (skipped with a logged warning if the lookup service is unreachable). |

- **Registration:** email + password → 6-digit OTP email → verified. Google login returns `RequiresRegistration` + a one-time `registrationToken` that `completeRegistration` must present in the request body with `userId` (expired/reused → 400; query values are still accepted for older app builds).
- **Tokens:** short-lived JWT (HS256 pinned, `alg:none` rejected, 30 s clock skew, `MapInboundClaims=false`), refresh tokens stored hashed (SHA-256), 30-day expiry, rotation endpoint and `DELETE /api/auth/refresh` on logout. Secret comes from config and the API refuses to start without it.
- **Auth hardening:** rotation is atomic; reusing a rotated refresh token revokes all of the user's tokens. Auth and upload endpoints are rate limited (`RateLimits:*`, plus a per-email limit). Account state is reported only after a correct password, `admin-login` has one generic error (pending invites excepted), and `resend-otp` always answers 200. Registering an unverified email again replaces its password and sends a new code. Lost concurrent updates on money, job, OTP and token rows answer 409.
- **Secrets at rest:** email codes, registration tokens and staff sign-in codes are stored as HMAC-SHA-256 with a server pepper (`Security:OtpPepper`, at least 32 characters; derived from the JWT secret when unset). Tradie bank account numbers (profile and payout rows) are encrypted with the Data Protection key ring, so losing `DataProtection:KeysPath` loses them. Rows written before this are encrypted once at startup.
- **Outside Development:** `AllowedHosts` and `DataProtection:KeysPath` are required; forwarded headers are read only from `ForwardedHeaders:KnownProxies` / `KnownNetworks`.
- **Browser requests:** an unsafe request carrying the admin cookie without `X-Requested-With` answers 403. `/hubs/*` refuses a browser `Origin` that is neither in `Cors:AllowedOrigins` nor the API's own.
- **Hubs:** a job group admits the homeowner, the matched tradie, a tradie with a pending offer or open quote, and staff; others are removed when their claim ends. Chat sends are limited per user (`RateLimits:ChatMessagesPerMinute`, default 30).
- **Lockout:** Identity lockout enabled; locked accounts get HTTP 429.
- **Staff sign-in:** `admin-login` (password) emails a 6-digit code and returns a `challenge`; `admin-verify-code` opens the session. A code lasts 10 minutes, allows 5 attempts and can be re-sent after 60 s. Refunds, payout processing and batch completion, and staff invites answer 403 `step_up_required` when the last accepted code is older than `StaffSignIn:StepUpMinutes` (10); the console then asks for a new one (`admin-step-up/send`, `admin-step-up/verify`). Outside Development staff get no JWT or refresh token (`/auth/login` answers 401 `staff_use_web`). `StaffSignIn:AllowApiTokens` lifts that for local scripts only. The console signs out after 15 minutes without pointer, keyboard, wheel or touch input (background polling does not count; tabs share the clock). Only a Superadmin is offered quote-settings editing and warn, suspend, deactivate or reactivate on staff accounts.
- **Web admin:** httpOnly `AdminCookie` scheme (`admin-login`, `admin-verify-code`, `admin-logout`, `admin-me`), SameSite=Strict, custom-header CSRF check, CSP, credentialed CORS for admin origins only. No tokens in `localStorage`.
- **Hangfire dashboard** (`/hangfire`) requires a Superadmin signed in to the web admin (admin cookie) in every environment.
- **Android:** cleartext traffic allowed only in the debug network-security config.

## 2. Data model

Core tables (decimal columns are `(18,2)`):

| Table | Key fields |
|---|---|
| `users` (Identity) | email, phone, role, OTP verified, `IsActive`, `EmailBouncedAtUtc` |
| `tradie_profiles` | base address + geo point (GiST index), service radius, verification status, cancel/no-show counters, `IsVerified`, `IsAvailable`, `HasInsurance`, `IsGstRegistered`, bank account name/number (encrypted) + `BankAccountVerified` (+ `BankVerifiedById/AtUtc`), manual-verification override (`VerifiedOverrideById/Reason/AtUtc`), `VerificationSource` (Staff/Auto, [§16](#16-community-verification-p14-built)), review claim (`ReviewClaimedById/AtUtc`) |
| `tradie_credentials` | type (Identity, Licence, Insurance, Certification, Other), file key, status, reviewer, `SubmittedAtUtc`, nullable `ServiceId` (the service it covers), licence `LicenceBoard` / `LicenceClass` / `LicenceNumber` / `LicenceExpiresUtc`, `RejectReasonCode`, expiry-reminder state (`ExpiryReminderStage`, `ExpiredNoticeSentUtc`) |
| `tradie_schedules` | weekday, start, end |
| `service_categories` | flat list: name, description, `SortOrder`, `IsActive`, stable `Code`; `ParentId` retained but always null (see §3 **Service categories**) |
| `services` | name, `CategoryId`, `RequiresLicence`, `LicenceBoard` (e.g. EWRB / PGDB), `RequiresInsurance`, `RequiredCredentialTypes` (Certification and/or Other). Staff manage categories and services on the admin Services page; changes are audited. |
| `tradie_rates` | tradie, service, hourly rate, currency (one per service) |
| `jobs` | homeowner, service, title, description, photos, urgency, location, status, assigned tradie, `ReferenceCode`, `StartedAtUtc/EndedAtUtc`; **v1.7:** `JobType` (Hourly/Project), `TimingPreference`, `ScheduledStartUtc?`, `ScheduledEndUtc?`, `EstimatedHours?`, `EstimatedTotal?`, `HourlyRate` (snapshot at request), `FinalHours?`, `LabourAmount`, `AdjustmentsTotal`, `FinalAmount`, `CompletionSubmittedAtUtc`, flow version, project fields (`BudgetMin/Max`, `MaterialsBy`, `SiteVisitWelcome`, `ScopeNotes`), agreed `PricingModel`. **Job DTO quote progress (plan 10):** `QuotesRequested?` / `QuotesReceived?`, set only for the homeowner of a Project job in `Requested` (requested = QuoteRequest offers `Pending`/`Accepted`; received = `Accepted` quote + `Submitted` quotes not past `ValidUntilUtc`), otherwise null. **Open board (plan 10 Q7):** `OpenToBoard` (bool, default false = invite-only) and `QuotesCloseAtUtc?` stamped at posting from the admin setting `Quotes.BoardWindowHours` (later changes never alter existing jobs); the create request takes `openToBoard?` (project only; absent = false) |
| `PlatformSettings` (plan 10 Q7.1) | key (PK, e.g. `Quotes.BoardWindowHours`, `Quotes.ValidityHours`), value (string), `UpdatedAtUtc`, `UpdatedByUserId`. Admin-editable; a missing or unusable row falls back to `JobFlow:QuoteBoardWindowHours` / `JobFlow:QuoteWindowHours` (both 72). Hours are 1-720. `GET /api/admin/settings/quotes` (staff), `PUT` (Superadmin, audited as `settings.quotes.update`); web: Settings > Quotes |
| `job_offers` | job, tradie, offered/expires, response (Pending/Accepted/Declined/TimedOut), stage (Auto/Broadened), Hangfire id; **v1.7:** `HourlyRateSnapshot`, `Message?`, `Kind` (Instant/QuoteRequest); **13b:** `RespondedAtUtc`, `MatchScore?`, `MatchFactorsJson?` (ranking snapshot written once with the offer; staff read it on `GET /api/admin/jobs/{id}` as `offers[].match`, never sent to homeowners or tradies) |
| `quotes` (v1.7) | offer, pricing model (Fixed/EstimateRange/HourlyWithCap), amount or min/max, cap, inclusions/exclusions, materials/GST flags, proposed start, duration, valid-until, status |
| `job_price_adjustments` (v1.7) | job, proposing tradie, kind (Materials/ExtraLabour/Travel/Other), description ≤500, amount > 0, evidence key, status (Pending/Approved/Declined/Withdrawn/Expired), response note |
| `job_status_history` | from, to, actor id + role, reason code, note, timestamp |
| `payments` | job, amount, provider, provider reference, status (pending/submitted/verified/rejected), receipt key, **unique** receipt SHA-256, verifier, reject reason |
| `refunds` | job, payment, amount, penalty, hours-worked amount, status (none/pending/processed), processor, transfer reference, proof key |
| `tradie_payouts` / `payout_batches` | gross, commission %, commission, net, status (Pending/Scheduled/Processed/Failed), batch, transfer reference; **unique index on JobId** |
| `disputes`, `dispute_evidence` | opener, status, outcome, decider, note; evidence file or text |
| `reviews` | job, from, to, stars 1–5, comment, status, `VisibleAfterUtc` |
| `account_flags` | user, type (RepeatCanceller, RepeatNoShow, Abuse, Manual, LowRating, **OverduePayment** v1.7), counter, threshold hit, resolved, note |
| `job_credential_checks`, `tradie_reports`, `user_warnings` | community verification, see [§16](#16-community-verification-p14-built) |
| `user_blocks`, `audit_logs`, `messages`, `device_tokens`, `refresh_tokens` | as named; audit log stores old/new JSON and IP |

Reason codes: `homeowner_changed_mind`, `tradie_unavailable`, `tradie_no_show`, `homeowner_no_show`, `scope_change_declined` (no penalty, v1.7), `homeowner_issue`, `tradie_issue`, `emergency`, `no_tradie_found`, `no_payment`, `system_failure`, `dispute_outcome`. Cancellations store `cancelled_by` (homeowner / tradie / admin / system) plus a reason code. Flags attach to users, not jobs.

## 3. Matching and offers

Matching is by **service**, not category: a candidate needs a rate for the job's `ServiceId`. Categories organise and label services; they are not a matching gate or score factor.

### Service categories

- **Two levels.** Category, then service. A service belongs directly to a category. Seeded: the six trades (Plumber, Electrician, Builder, Painter, Landscaper, General).
- **Wire value.** `category` in API responses, `Job.Category` and the tradie's `TradeType` hold the **code** of the category. Codes never change, so a rename breaks nothing and older app builds keep reading the same values. `Job.Category` is a snapshot taken at posting. `categoryId` / `categoryPath` describe where the job's service sits **today**; `categoryPath` has one entry under the two-level catalogue.
- **Legacy labels.** Plumbing, Electrical, Carpentry, Painting, Landscaping, Handyman and Cleaning still resolve (`TradeCodes.LegacyLabels`) when a tradie saves a primary trade. A new category never takes one of these as its code. `category` on job creation is ignored; it comes from `serviceId`.
- **Built-in trades** can be renamed, reordered and deactivated, but not moved or deleted.
- **Sub-categories** are not supported: `parentId` must be null and the database rejects any other value. Category names are unique.
- **Deactivating** hides the category's services from `GET /api/tradie/services` and rejects new jobs for them. Existing jobs, rates and matching of open jobs are unaffected.
- **Deleting** a category needs no services and no job or profile using its code. Deleting a service needs no job, tradie rate or credential referring to it. Otherwise 409 with the reason.
- **API.** `GET /api/tradie/services` returns a flat list in category order, each row with `categoryId`, `categoryPath`, `categoryPathIds`; clients group by category from it. Staff: `GET|POST /api/admin/service-categories`, `PUT|DELETE /api/admin/service-categories/{id}`, `GET|POST /api/admin/services`, `PUT|DELETE /api/admin/services/{id}`. `PUT /api/admin/services/{id}/requirements` is kept. Admin category payloads still carry `parentId`/`children` for older clients; they are always null/empty.

1. With staff verification off (the default, [§16](#16-community-verification-p14-built)), a `Declared` credential counts wherever `Approved` is required below.
   Candidates: verified, available, not blocked, serving the service within radius (default 25 km, max 50), holding an Approved, unexpired `License` credential from the service's `LicenceBoard` when the service `RequiresLicence` (a service with no board accepts any board). The licence must also cover the service, and every type in the service's `RequiredCredentialTypes` must be approved (see **Credential ↔ service link**).
2. Score (`MatchScoring`, 13b R1): a weighted sum of seven factors, each 0 to 1 — distance 30% (against the tradie's own radius), rating 25%, hours fit 15%, responsiveness 10%, reliability 10%, trust extras 5%, current load 5%. Weights are starting values to tune. **Hours fit:** 1 when the job sits inside one of the tradie's working windows that day, 0.5 on a working day but outside the hours, 0 on a day off; compared in New Zealand time, a job with no end counts as one hour. **Responsiveness:** 70% answered share (accepted or declined offers out of those answered or timed out; withdrawn, superseded and closed offers are ignored) and 30% speed (1 for an instant reply, 0 at the end of that offer's window, from `JobOffer.RespondedAtUtc`, set only when the tradie answers). Only offers and jobs from the last 365 days count. **Reliability:** completed jobs out of completed plus jobs the tradie cancelled after being matched. Both are pulled toward a prior (0.75, 0.85) until about five outcomes exist, so a new tradie is neutral, not zero. **Trust:** insurance 0.6 plus approved certifications up to two for the other 0.4. **Load:** 1 / (1 + other booked, in-progress or awaiting-confirmation jobs that New Zealand day). **New tradie boost:** up to +0.05, fading over the first 60 days of the account and ending at 3 completed jobs; added to the score, never to a gate. With no scheduled time (v1.7) hours fit and load are dropped and the other weights scale up to still sum to 1. Ratings count only reviews past the blind window on jobs that are not flagged and unresolved; a tradie with none scores as 3.5 stars (shown rating and count stay 0). Each ranked row carries its factor values (`Factors`, `HoursFit`). **Why this tradie (13b R2):** each ranked row and each row of the homeowner's tradie list also carries up to three plain-language `Reasons` (`code`, `text`) built by `MatchExplanation` from the factors: good news only, strongest weighted factor first, nothing said about a weak factor. When an offer is created (auto, broadened or a direct request) the score and factor values are saved on it as `JobOffer.MatchScore` and `MatchFactorsJson` (versioned by `MatchSnapshot.Version`), staff-facing and never changed afterwards.
3. **Quick match / legacy:** create a `JobOffer` for the top candidate, push (FCM) + SignalR, Hangfire `OfferTimeoutJob`; on decline/timeout offer the next; after the strict list is exhausted a **Broadened** stage widens the radius; when all are exhausted (13b R3) the job is **held open** instead: it stays `Requested` and is stamped (`Job.MatchingExhaustedAtUtc`), the homeowner is told (`no_tradie_available`), staff are alerted by email (`no_tradie_available_staff_alert`), and `MatchingHoldExpiryJob` cancels it with `no_tradie_found` only if it is still unmatched after `Matching:ExhaustedHoldHours` (default 24). A new offer or a retry that finds someone clears the hold.
4. **Direct request (v1.7):** `POST /api/jobs/{id}/request {tradieId, message?}` creates an offer for exactly that tradie, snapshotting their rate. One pending request per hourly job (409 otherwise). Decline/timeout leaves the job `Requested` and returns the homeowner to the list (no auto-broaden). Expiry is urgency-aware and configurable (about 15–30 min for ASAP, 2–4 h for flexible). The optional message is the only contact before `Booked`. **Guard (QA §7a/7d):** accepting an offer after `ExpiresAtUtc` returns `409 offer_expired`; a Broadened-stage timeout no longer re-queues a new offer for a Direct-request job. **Decline notification (QA §7b):** when a tradie declines, the server emits `offer_declined` to both tradie (confirmed) and homeowner (back in queue / try another tradie). **Offer lifecycle & withdrawal (QA P1 §2A/2B):** homeowners can withdraw a pending offer via `POST /api/jobs/{id}/offers/{offerId}/withdraw` (sets `Withdrawn`, keeps job `Requested`, notifies tradie). Accepting an offer is atomic (`ExecuteUpdate` on relational DB) and transitions the job, closing sibling `Pending` offers as `Superseded` (or `JobClosed` on cancel/expire). Re-asking the same tradie is idempotent while `Pending`, allowed after `Withdrawn`/`TimedOut` (filtered unique index on `Response = 'Pending'`), and blocked (`tradie_already_declined`) after `Declined`.
5. **API error contract (QA §2C):** all business-rule conflicts return `409 { "code": "<machine_code>", "message": "<human string>" }`. Known codes: `offer_expired`, `offer_not_pending`, `job_already_booked`, `job_not_requestable`, `pending_request_exists`, `tradie_already_declined`, `tradie_unreachable`, `tradie_not_licensed`, `tradie_out_of_area`, `tradie_not_verified`, `job_not_available`. Clients read `code` for conditional routing and `message` for display.
6. **Photo URLs (QA §4):** job photos are stored in Azure Blob Storage (`fixo-photos`). URLs returned in DTOs are pre-signed SAS tokens valid for `Photos:SasTtlMinutes` (default 30 min), generated per request by `IPhotoUrlSigner`. Clients must not cache these URLs beyond the TTL; re-fetch the DTO for a fresh URL.
7. **Incoming request alert (QA §3):** `GET /api/offers/pending/mine` (Tradie only) returns the caller's `Pending`, unexpired offers on `Requested` jobs, earliest expiry first; each carries `serverNowUtc` so clients correct countdowns for clock drift. Offer pushes (quick-match and direct) carry `channel=incoming_requests` and `expiresAtUtc`; FCM routes them to the Android `incoming_requests` channel and marks iOS `interruption-level: time-sensitive`. The mobile app shows an in-app full-screen alert (not a toast) for every live offer while it is open. Outside the app an offer is a high-importance heads-up notification (time-sensitive on iOS, when allowed); Android `USE_FULL_SCREEN_INTENT` is not requested.
8. Tradie list: `GET /api/jobs/{id}/matches` returns id, name, badges (verified, insured), rating + count, distance, availability, the **final consumer rate** for the job's service, completed jobs, `IsGstRegistered`; sort `best|rating|distance|rate`, filters `verified|insured|availableNow`.
9. **Open project board (plan 10 Q7):** Project jobs only (`OpenToBoard = true` by default; `Hourly` stays off the board). `GET /api/tradie/available-jobs` returns paged open projects matching the tradie's offered services, radius, licence board, non-blocked, not yet quoted, and before `QuotesCloseAtUtc`. Full project details are shown (scope, notes, budget range, materials-by, site-visit-welcome, timing, photos, suburb, distance); **privacy rule:** exact street address and homeowner contact remain masked to suburb until `Booked`. Tradies submit quotes via `POST /api/jobs/{id}/quotes` without an offer (`OfferId = null`), valid for `Quotes.ValidityHours` (default 72 h, DB-backed in `PlatformSettings`). When `QuotesCloseAtUtc` passes with no valid quote remaining, `ExpirationWorker` transitions `(Requested, Expired)` and notifies the homeowner. `GET /api/jobs` also accepts `sort=recent` (order by last activity instead of creation date); the tradie home uses it with `status=Completed&pageSize=3` for its "Recent jobs" block.

### Credential ↔ service link

- `License`, `Insurance` and `Certification` uploads take an optional `serviceId` (`POST /api/tradie/credentials`); `Identity` and `Other` are rejected with one. The mobile upload asks for it from the tradie's priced services and allows "not for one specific service". Staff can set or change the link when reviewing.
- A linked licence or certification counts only for its service. An unlinked one counts for any service (a licence still has to match the board) while `Matching:LegacyLicenceFallback` is true, the default. The fallback stays until existing credentials are linked and the flag is switched off; it has no fixed end date. `Other` always counts.
- A missing required type refuses with `missing_credential` (offer accept: `tradie_missing_credential`).
- For a `RequiresInsurance` service the tradie needs `HasInsurance`, and their current certificates must include one with no service (general cover) or one linked to that service. This does not depend on the fallback flag. The insured badge and list filter stay tradie-wide.
- Admin credential views show the linked service and warn when the credential cannot satisfy any service the tradie prices, or its board does not match.

## 4. Job state machine

Statuses (unchanged enum): `Requested`, `AwaitingPayment`, `PaymentReview`, `Booked`, `InProgress`, `AwaitingConfirmation`, `Completed`, `Cancelled`, `Expired`, `Disputed`.

### Flow version 2 (v1.7, pay at completion)

| From → To | Actor | Guard |
|---|---|---|
| Requested → Booked | Tradie | Accepts before offer expiry; rate snapshot copied to job; ≥ NZD 30k quote requires contract confirmation |
| Booked → InProgress | Tradie | Check-in (any time when no start time exists) |
| InProgress → AwaitingConfirmation | Tradie | Check-out with `finalHours`; server computes labour + approved adjustments |
| AwaitingConfirmation → AwaitingPayment | Homeowner | **Approve & pay**; blocked while any adjustment is Pending. Or system auto-approve after 48 h only if no pending adjustments and within tolerance |
| AwaitingConfirmation → Disputed | Homeowner | Disputes the amount |
| AwaitingPayment → PaymentReview | Homeowner | Receipt uploaded |
| PaymentReview → Completed | Staff/Superadmin | Receipt verified; payout created `Pending` |
| PaymentReview → AwaitingPayment | Staff/Superadmin | Receipt rejected with reason |
| Any pre-Completed → Cancelled | Homeowner / Tradie / Admin / System | Reason code; no refund (nothing paid); v2 homeowner cancel in `Booked`/`InProgress` assesses `CancellationFee` |
| Any active → Disputed | Either party | Evidence opens |
| Disputed → Completed / Cancelled | Admin | Outcome recorded (a dispute does not move the job to `Disputed`; Direct jobs waiting for payment follow §15) |

Removed in v2: `Requested→AwaitingPayment`, `PaymentReview→Booked`, `AwaitingConfirmation→Completed`, and expiry of `AwaitingPayment`/`PaymentReview`. `Completed` now means *work approved and paid*.

### Flow version 1 (legacy, in-flight jobs only)

`Requested → AwaitingPayment (tradie accepts) → PaymentReview (receipt) → Booked (verified) → InProgress → AwaitingConfirmation → Completed (confirm or auto-complete)`. Unpaid jobs expire after the payment window (`Expired`, tradie released). The flow version is **stamped on the job at creation**, so flipping the flag never changes in-flight jobs.

Every transition writes `JobStatusHistory` and publishes SignalR `JobStatusChanged`; all three must happen or it is a bug.

## 5. Money

```
LabourAmount  = FinalHours × HourlyRate (snapshot at request)
FinalAmount   = LabourAmount + Σ APPROVED adjustments        ← what the homeowner pays
Payment.Amount = FinalAmount;  Payout.Gross = FinalAmount
Commission    = CommissionPercent × (LabourAmount | LabourAmount + adjustments)  // PayoutOptions:CommissionAppliesTo, default LabourOnly
Net           = Gross − Commission
```

- Fixed quotes: final = agreed price + approved adjustments. EstimateRange / HourlyWithCap are validated against range/cap; above-cap needs an approved adjustment.
- "Higher than estimate" banner when `FinalAmount > EstimatedTotal × (1 + tolerance)` (default 15%).
- Legacy refund suggestion: `paid − penalty − (rate × hours worked)`, editable by admin. Legacy homeowner pre-work cancellation carries a 10% flat penalty. v2 has no pre-completion refunds (a refund exists only for a post-payment dispute resolved for the homeowner), but v2 homeowner cancellations in `Booked` or `InProgress` incur a formula-driven cancellation fee (`CancellationFeeCalculator`, stamped at booking, configurable in admin; billed manually with `TradieSharePercent` paid out once verified).
- Commission is visible to tradies only. Historical payout snapshots take precedence over current config.

## 6. Payments, payouts, refunds

- **Manual payment:** `IPaymentProvider` (`ManualReceiptProvider` only; `ProcessRefundAsync` throws because a human reverses a bank transfer). `IPaymentService` handles instructions, receipt hashing/storage, duplicate detection, the staff queue and status transitions.
- Bank details, account name and reference format come from `PaymentOptions`, never hard-coded. Missing or sentinel details show a "contact support" state, not a transferable placeholder. A unique reference code per job goes in the transfer reference.
- One `Payment` row per job, reused across re-uploads; receipt SHA-256 is unique-indexed so one bank confirmation cannot back two payments.
- **Staff queue:** shows expected amount beside the receipt and age since submission: amber over 15 min, red over 30 min, Hangfire escalation after 30 min (`PaymentSlaJob`).
- **Overdue payment (v2):** `PaymentExpiryJob` no longer cancels. When the payment window (24 h after approval) ends, the homeowner is notified and gets an `OverduePayment` flag, and staff are notified. `PaymentReminderJob` warns the homeowner 12 h before the deadline (v2 only) and reminds them 24 h and 72 h after the deadline while the job is still `AwaitingPayment`. A flagged homeowner cannot post or request jobs until the payment is verified.
- **Payouts:** created when a job reaches `Completed` (v2: on verify). Weekly `PayoutBatchJob` (default Monday 02:00 UTC, `0 2 * * 1`) groups `Pending` payouts into a batch (`Scheduled`); admin transfers manually and marks each `Processed` with a reference; the tradie is pushed. Processing is disabled when bank details are missing. Financial records are never purged.
- **Refunds (legacy and disputes):** admin queue `GET /api/admin/refunds/pending`, `POST /api/admin/refunds/{id}/process` (multipart proof); homeowner is pushed the amount and reference.
- **Tradie earnings** (`GET /api/tradie/earnings`): server-computed decimals for the Pacific/Auckland Monday-start week: earned net, processed net, pending, failed. Gross bookings are never labelled as paid. The response also carries `periodStartDate` and `periodEndDate` (inclusive Pacific/Auckland calendar dates, `yyyy-MM-dd`); clients show these without time-zone conversion.

## 7. Job execution

- **Address privacy:** the assigned tradie sees suburb/city only until `Booked`; exact address and phone appear from `Booked`.
- **Chat:** job-scoped, unlocked at `Booked` and after; readable by staff during disputes. Quick replies for tradies ("On my way", "Running late").
- **Check-in/out:** tradie only; timestamps recorded for hours worked. Check-out in v2 includes final hours and notes; a reference duration is shown.
- **Reminders:** Hangfire pre-job reminder only when a start time exists.
- **Auto-approve (v2):** 48 h after check-out, only with no pending adjustments and amount within tolerance (or under a configured cap when no estimate was given); otherwise escalate to staff. Legacy auto-complete uses `AutoCompleteWindowHours`.
- **Editing:** no `PUT /api/jobs/{id}` once an offer exists.

## 8. Reviews, disputes, flags, safety

- **Reviews:** both parties, 1–5 stars + optional comment. Hidden until both submit or 7 days after completion (`RevealReviewsJob` flips visibility and notifies). Homeowner aggregate is visible to tradies on job detail only. Zero reviews renders "New to TradieHunter", never 0.0.
- **Low rating:** average below 3.0 after at least 3 reviews creates a `LowRating` flag; admins decide.
- **Disputes:** either party opens with reason, details and evidence (private blobs). Admin sees chat and evidence, resolves to Completed or Cancelled with outcome (full / partial / none). No automated resolution.
- **No-shows:** homeowner reporting a tradie no-show may reassign or cancel (legacy: full refund); tradie reporting a homeowner no-show after the grace period cancels the job (legacy: partial refund). Both log flags.
- **Flags:** `AccountFlagService` increments counters and sets `ThresholdHit`; admin can warn, suspend or resolve. v2 replaces monetary penalties with counters, flags, suspension and a visible reliability score.
- **Report/block:** blocked users are excluded from matching; reports create `Abuse` flags.
- **Warnings and reports:** while staff verification is off, homeowners can report a tradie and a warning can be disputed once ([§16](#16-community-verification-p14-built)).
- **Audit log:** admin actions (credential decisions, refunds, status overrides, suspensions) store old/new JSON.
- **Private storage:** credentials, receipts, evidence and proofs are never public; reads use short-lived SAS URLs (15 min).
- **Push with email fallback:** critical notifications always email; non-critical status/offer/quote/adjustment/receipt notifications fall back to email when push is unavailable or fails; time-sensitive reminders and review events are push-only. Staff alerts persist as `StaffNotification` rows (polled in the admin bell) and always email. Source of truth: `backend/Services/Notifications/NotificationPolicy.cs`.
  - **Accepted non-goals (MVP):** account deactivation is email-only (user is locked out); chat messages are push + SignalR only with no email fallback.
- **Deactivate / reactivate:** staff must enter a note for both; it is stored in the audit log (`user.deactivate` / `user.reactivate`), shown on the admin user page, and never included in the email to the user. Deactivation locks the account and revokes live refresh tokens; reactivation clears the lockout and emails the user. The admin page flags a user whose email has bounced.
- **Licence expiry (`LicenceExpiryJob`, daily 19:00 UTC):** 30-day and 7-day reminders to the tradie (`licence_expiring`), then on expiry a critical notice naming the services that paused (`licence_expired`) and a staff alert (`licence_expired_staff_alert`). The pause itself needs no job: an expired licence stops counting wherever `LicenceRules` is applied. Each message is sent once (state on the credential); a licence that lapsed more than 7 days before the job first ran is not announced. **Insurance (A9):** approving an `Insurance` document needs an expiry date (stored in the same `LicenceExpiresUtc` field); the same job sends the reminders (same events, insurance wording) and on expiry removes the insurance badge unless another current certificate remains. **Insurance gate (A10):** a service with `RequiresInsurance` is only offered to tradies with `HasInsurance` (`no_insurance` reason code). **Bank check (A11):** payouts join a batch only when `BankAccountVerified` is true; unchecked ones stay Pending and staff get a daily alert. **One rule (G1/G3):** quick match, list, ranked offers and the board notification finish with `TradieEligibility`, and who can take a job comes from the services the tradie has priced; `TradeType` is only the display headline.
- **Tradie eligibility:** a tradie is suggested, offered, notified of board jobs, shown the open board, or allowed to quote only when `IsVerified`, the account `IsActive` and (for matching) `IsAvailable`; licence-gated services also need an approved, unexpired licence from the service's board. **Verification:** an approved `Identity` document verifies a tradie (rejecting the last one removes it) unless staff have verified them by hand: that override needs a written reason, is stored on the profile, audited (`user.verify_override`, `user.verify_override_revoke`) and survives every later review until staff remove it. Reviewing a licence, insurance or other file never changes `IsVerified`, so a verified tradie keeps access during a re-check. The admin user page and the application review list the reasons a tradie is excluded with the same codes as `TradieEligibility` (`account_not_active`, `unavailable`, `no_rate_for_service`, `not_licensed`, plus the profile-only `offline` and `no_location`). On those pages "Job suggestions" is Active when no profile-level block applies and at least one listed service passes its licence/insurance gates — per-service blocks are listed separately, so a tradie can be Active for some services while others stay hidden. One rule (`TradieEligibility`: account, availability, rate, licence, block, radius) gates direct requests and invited quotes; offer accept and quote accept re-check account, licence and block. Blocks are never disclosed. The service search (`/api/services/search`) applies the licence gate but not blocks, which apply when the request is made.  Quick match, the tradie list, ranked offers, the open board and board notifications all finish with this rule (G1).

## 9. Admin web (React, Staff + Superadmin)

Dashboard (credential queue count, timing metrics shown as "—" when unavailable), users + flags, credential queue (approve/reject with reason, linked service and warning), user page credentials (reject reason under the status, document viewer), applications (tradies with documents waiting, oldest first, SLA colour green under 24 h / amber from 24 h / red from 48 h; a soft claim that lapses after 60 min; documents, setup checklist, eligibility reason codes, standard rejection reason codes, audited manual verification, payout account name check), payment queue (SLA colours; read-only details with receipt before verify or reject; v2 rows show itemised amount and completion date, plus overdue view), refund queue, payout queue + batch detail (masked bank details, process modal), disputes, audit, Services (categories + service CRUD), Settings (General, Quotes and Cancellation tabs), job detail with progress stepper. The user and application detail pages subscribe to the jobs hub: staff connections join the `staff` group and profile/availability/presence-offline changes push `UserProfileChanged`, which invalidates the admin queries so the page refreshes live (the hub accepts both the mobile JWT and the admin session cookie). Community verification adds homeowner reports and warnings on the user page, and hides the credential and application queues while staff review is off and nothing is pending ([§16](#16-community-verification-p14-built)). Superadmin-only: staff invites, Hangfire. The invite email links to the public page `/staff/activate?token=…` (email, new password, confirmation; `POST /api/admin/staff/set-password`), after which the invitee signs in on `/login`.

## 10. Mobile UX contract (v1.5 → v1.6)

Single Flutter app, role-based. Source of visual truth is [DESIGN.md](DESIGN.md).

- **Job progress** is the same for homeowner, tradie and web admin, mapped from server states (display only, never used for permissions). Flow v2: Requested → Booked → In progress → Review & approve → Pay → Completed. Flow v1: Requested → Booked → In progress → Done. The highlighted step is the one the job is on; Completed marks every step done. Cancelled/Expired/Disputed never appear as Done (mobile hides the bar, web halts it); unknown states show "Status unavailable".
- **Truthful trust and money:** badges only with server evidence; real name and photo or initials; amounts from snapshotted rate; no invented surcharge, estimate range, net/paid claim or escrow guarantee; "Receipt uploaded" is not "Payment verified"; materials/extras copy comes from config.
- **Leads:** price, distance, schedule and a countdown driven by server `expiresAtUtc` (never extended client-side); direct Accept/Decline share one command; stale/expired offers refresh with a clear outcome.
- **Components and rules:** control 16 px, card 20 px, sheet 32 px radii; 44 dp minimum tap targets, 54 dp buttons; one gold (`accent`) CTA per screen, sticky bottom action bar respecting safe area and keyboard, 1.0–2.0 text scale and 320 px width without clipping, light/dark themes by token swap, iPad master-detail ≥ 744 pt and rail ≥ 1024 pt.
- **Feedback:** all transient messages use `THNotice` (info/success/warning/error/push); no raw `SnackBar`. See [DESIGN.md](DESIGN.md#7-feedback-notices).
- **Address:** service → address search → coordinates hidden; editing the address invalidates prior coordinates and rate results.

## 11. v1.7 job-flow revision (Phase 12)

### Requested changes
Optional timing · total price decided at completion · on-demand price adjustments · tradie selection moves to its own screen · project jobs on the same Post Job screen · GST-inclusive consumer pricing.

### Decisions of record (owner, 2026-11-16)

| ID | Decision |
|---|---|
| D1 | Pay-at-end stays, platform-mediated; **no deposits** (manual deposits would double admin verification). Safeguards: payout withheld until verified, overdue flags, posting block. Revisit when a gateway exists. |
| D2 | Milestone payments **deferred** (P12-26 not in Phase 12). |
| D3 | Request + optional message only; **no pre-booking chat**. |
| D4 | ~~Non-monetary cancellation consequences only.~~ **Reversed (2026-11-28):** v2 homeowner cancellations in `Booked` / `InProgress` incur a configurable, formula-driven cancellation fee (`CancellationFee`), with `TradieSharePercent` paid to the tradie once verified. |
| D5 | Commission on labour only by default; `LabourAndAdjustments` toggle retained. |
| D6 | Pre-approved materials allowance **cut**; one-tap approve/decline only. |
| D7 | Single pending hourly request with urgency-aware expiry. |
| D8 | GST-inclusive final prices; `IsGstRegistered` flag; labels "Incl. GST" / "No GST charged" (NZ Fair Trading Act; sub-$60k businesses can't charge GST). |
| R1 | Risk: state-machine change touches payments, payouts, refunds, reminders, stepper → feature flag + staged rollout. |
| R2 | Risk: NZ-law summaries are from government guidance → legal review before projects go live. |

### What shipped (P12-01 … P12-28 except P12-26)

| Area | Behaviour |
|---|---|
| Data (01–03) | Migration `P12JobFlowV17` back-fills existing rows (`EstimatedTotal = TotalAmount`, `FinalAmount` for completed jobs). `CreateJobRequest` drops rate; hours and dates optional; `SpecificDate`/`DateRange` require future dates, `Flexible`/`Asap` must have none. Legacy `TotalAmount` is a deprecated alias of `FinalAmount ?? EstimatedTotal` for one release. All schedule consumers are null-safe ("date TBC"). |
| Post → browse → request (04–09) | Post Job drops the rate picker; submit goes to `/jobs/:id/tradies`. Profile route accepts `jobId` for in-context rate and sticky "Request this tradie". Request-sent screen shows who was asked, rate, countdown, Cancel, Pick someone else. The old behaviour where the chosen tradie was ignored (mobile sent only a rate) is fixed. |
| Payment at completion (10–16) | State machine rewired (§4); completion summary and approval; auto-approve and overdue policy; payment/payout on `FinalAmount`; cancellation rework; stepper/copy; admin web. |
| Adjustments (17–20) | Tradie `POST /api/jobs/{id}/adjustments` during Booked/InProgress/AwaitingConfirmation; owning homeowner `…/{adjId}/respond {approve, note?}`; tradie may `…/withdraw` while Pending; `GET` lists. Only Approved count. Every proposal/decision is audited ("in writing"). SignalR `JobAdjustmentChanged` + push; Pending expire after 48 h (reminder at 24 h); caps on pending count and per-adjustment amount trigger staff review. Declined → tradie continues original scope or cancels with `scope_change_declined`. |
| Projects (21–25) | `JobType` segmented control on the same Post Job screen; project fields; up to 10 attachments (config) vs 5 photos for hourly. Up to **3 concurrent quote requests**; quote window 72 h; accepting one declines the rest atomically and books with the pricing model snapshotted. GST rule enforced on quotes. Accepted quote ≥ NZD 30,000 incl. GST (config) shows the written-contract notice (Building Act s362F) and blocks booking until the homeowner confirms or attaches one. **Homeowner quote entry points (plan 10):** a Project job in `Requested` with at least one quote request sent shows a `Quotes` badge and "N of M quotes in" on the jobs list and home cards and opens `/jobs/:id/quotes` (no request sent yet: `/jobs/:id/tradies`); a received quote lifts the job into home "needs your attention" ("Review quotes" / Compare); the `quote_submitted` push (data `jobId`) opens that job's quotes screen, and a foreground one refreshes the jobs list and quotes. Counts absent (older server) fall back to the "Requested" copy. The quotes screen lists compact cards (`View quote` opens a detail sheet, `Accept` runs the same accept and written-contract path). The tradie quote builder is a bottom sheet (GST switch locked to the profile, hourly cap must be ≥ rate). |
| Rollout (27–28) | `JobFlow:Version = 1 | 2` (default 1), stamped per job. Tests: `JobFlowTransitionTests`, `JobMoneyTests`, `JobValidatorTests`; `scripts/p12-smoke.sh`; QA-14 ([QA.md](QA.md)). |

### NZ regulatory context used
Quote vs estimate (estimate should land within 10–15%; a quote can't rise without agreement), variations recorded and agreed before extra work, charge-up jobs pay for actual use, written contract for residential building work of NZD 30,000+, default monthly progress payments, Construction Contracts Act adjudication and Disputes Tribunal for disputes. Sources: Builderscrack, Airtasker, Consumer Protection NZ, business.govt.nz, building.govt.nz, Consumer NZ, Master Plumbers NZ. Not legal advice.

## 12. Configuration reference

| Section / key | Purpose |
|---|---|
| `Jwt:Secret` | Required; app fails fast if missing |
| `PaymentOptions` | `AccountName`, `AccountNumber`, `ReferenceFormat`, `WindowHours` (24), `DueSoonHours` (12, counted back from the deadline), `FirstReminderHours` (24) and `SecondReminderHours` (72), both counted from the deadline, 0 = off, `PaymentsContainer` |
| `PayoutOptions` | `CommissionPercent` (12.5), `PayoutDay`, `MinimumPayoutAmount`, `PayoutBatchCron`, `CommissionAppliesTo` |
| `OfferTimeoutMinutes`, `AutoCompleteWindowHours` | Legacy offer and confirm windows (v2 adds urgency-aware offer expiry, 48 h auto-approve, 15% tolerance, contract threshold 30,000, quote window 72 h, adjustment expiry 48 h) |
| `JobFlow:Version` | 1 or 2 for newly created jobs |
| `Payments.*`, `Fees.*` (PlatformSettings) | Direct payment mode and platform fee settings, **partly built**: see [§15](#15-direct-payment-mode-p13-partly-built) |
| `Verification.*` (PlatformSettings) | `AdminEnabled`, `DisputeWindowDays`, `CheckReminderHours`: see [§16](#16-community-verification-p14-built) |
| `Locale` | `DefaultCurrency`, `CurrencySymbol`, `PhoneCountryCode`, `DefaultTimezone`, `DistanceUnit`, `PilotRegion`, `Max/DefaultSearchRadiusKm`, `LegalEntityName/Country`, Terms/Privacy URLs, `materialsDisclaimer` (served by `GET /api/config/locale`) |
| `Brand` | `AppName`, `SupportEmail`, `SupportHoursDisplay`, `FrontendBaseUrl`, `EmailLogoUrl`, `PostalAddress` |
| `Matching` | `LegacyLicenceFallback` (default true): unlinked credentials count for any service |
| `AzureBlob` | `ServiceUrl`, `ExternalServiceUrl`, account, containers `fixo-photos` / `fixo-credentials` / `fixo-payments` |
| `Photos:SasTtlMinutes` | Signed-URL TTL for job photo reads (default 30 min). Regenerated per DTO fetch via `IPhotoUrlSigner`. |
| `AddressResolution` | Provider, LINZ key (server only), layer id |
| `EmailSender` | See [OPERATIONS.md](OPERATIONS.md) |
| `RetentionPolicy` | Specified (financial 7 yrs, chat/photos 2 yrs, device tokens, inactive accounts) but **not implemented** |

## 13. Address resolution (LINZ)

`IAddressResolver` is the provider seam; `LinzAddressResolver` queries the LINZ WFS (new NZ Addresses layer, not the deprecated one). `GET /api/addresses/search?query=…` is authenticated, accepts 3–160 characters, returns up to 8 addresses with source attribution (CC BY 4.0, displayed with results), rate-limited to 30/min per user, 10 s upstream timeout, 1 MB limit, safe 503s. The LINZ key is server-only (`AddressResolution__Linz__ApiKey`), request logging is disabled because the key sits in the URL, redirects are off, and search text is sent to LINZ so the Privacy Policy must say so. Flutter talks only to the application API.

## 14. Deferred

See [MVP §5](MVP.md#5-explicitly-out-of-scope). **P11 data lifecycle** is built apart from account anonymisation and deletion: `DataRetentionJob` purges chat messages and job photos on closed jobs after `DataRetention:ChatAndPhotoMonths` (24) and device tokens after `DeviceTokenStaleDays` (270), holding jobs with an open dispute, flag or tradie report. It is a dry run until `DataRetention:Enabled` is true. Monthly it reports accounts inactive for `InactiveAccountMonths` (24) to staff and changes nothing. Financial records are never purged. Still unbuilt: the open checks of **P13 direct payment mode** ([§15](#15-direct-payment-mode-p13-partly-built)).

## 15. Direct payment mode (P13): partly built

**Built (API):** settings, config endpoint and admin Payments tab; job stamping and fee amounts at approval; mobile config client; Direct receipts with tradie confirm or reject, auto-confirm and escalate; the fee ledger and the Direct exclusions (no payout, commission, cancellation fee or staff queue); weekly fee statements with tradie receipts, staff verify or reject, part and over payment, credit carry-over and the `Overdue` status. reminders, the freeze (`fees_overdue`) and staff resolution of a disputed Direct payment (backend and mobile tests pass in CI at `c256ebd`; `P13` migrations against a database and QA §7a are still to be run). The admin web is built too: fee statement list and detail with verify and reject, the fee ledger, mode-aware hiding (menu plus the money routes themselves, dashboard payment metrics, fee-only settings fields and pay-to bank-details copy), and payment info on the job detail (web checks and backend tests pass in CI). **Mobile is built too** (`analyze` clean, `flutter test` 734/734): the homeowner approval fee line and pay-to screen with receipt upload, resubmit and escalate; the tradie receipt list with confirm, reject-with-reason, auto-confirm countdown and escalate; the tradie Fees screen (profile row, home hero, push; not a dock tab) with statements, fee account, receipt upload and the freeze banner; mode-aware hiding of commission and earnings copy. Before approval the app shows that a fee is added but no figure, because the server states `homeownerFee` only at approval. **Not done:** mobile widget and golden checks (M8.6), and a legal read of the "Need help?" wording. Keep `Payments.Mode` on `Platform` until QA §7a passes.

First-stage mode for while the business is not yet registered: **homeowner and tradie settle the job directly, the platform collects only a small fee.** It is a second payment mode beside the platform-mediated flow (§4–§6), switched by config. It changes who verifies a receipt and what money the platform handles; it does not change matching, chat, adjustments, reviews or the job statuses.

### Decisions of record (owner, 2026-12-15)

| ID | Decision |
|---|---|
| P13-D1 | `Payments.Mode` = `Platform` (default, §4–§6 unchanged) or `Direct`. Global setting, edited by Staff or Superadmin in the admin web, audited. |
| P13-D2 | The mode is **stamped on the job at creation** (`Job.PaymentMode`) like `FlowVersion`. Flipping the setting never changes an existing job. Direct requires flow version 2; saving `Direct` while `JobFlow:Version` is not 2 returns `409 flow_version_required`. |
| P13-D3 | Platform fee = **labour only** (adjustments and materials are never charged), default **1% homeowner + 1% tradie**. Both percentages are settings. The homeowner pays the job price plus their 1% **to the tradie**; the tradie owes their 1% plus the homeowner's 1% to the platform, remitted weekly. |
| P13-D4 | **Free period:** `Fees.TrialActive` waives both portions. The flag and the percentages are stamped on the job at creation. A waived job still gets a ledger entry (zero fee, `Waived = true`). No retroactive fees when the trial ends. |
| P13-D5 | Homeowner pays the tradie directly and uploads a receipt (image). The **tradie** confirms or rejects it. Part payments are allowed. The job is `Completed` when confirmed receipts cover the amount due. |
| P13-D6 | The tradie pays fees on a **weekly statement** (period closes on a configured weekday, due after a configured number of days), uploads one receipt per payment; **staff verify** the amount actually received. A statement covers **Completed jobs only**. |
| P13-D7 | **Overdue statement = frozen:** no offers, suggestions, board jobs or quotes. The tradie can still use the app and finish active jobs. The freeze lifts when no statement is overdue and unpaid. |
| P13-D8 | Receipt disputes stay between the two users first; either side can escalate to staff, which opens the normal `Dispute`. Staff are never queued automatically. |
| P13-D9 | Cancellation fees (`CancellationFee`) are off for Direct jobs. No `TradiePayout` and no commission are created for Direct jobs. |

### Money

```
HomeownerFee = round(LabourAmount × Fees.HomeownerPercent / 100)     // 0 when FeeWaived
TradieFee    = round(LabourAmount × Fees.TradiePercent    / 100)     // 0 when FeeWaived
AmountDue    = FinalAmount + HomeownerFee                            // what the homeowner transfers to the tradie
PlatformOwed = HomeownerFee + TradieFee                              // what the tradie owes the platform for this job
```

- Computed once, when the homeowner approves (`AwaitingConfirmation → AwaitingPayment`), from the percentages stamped on the job, and stored on the job. Later setting changes never alter them.
- Rounding: each portion is rounded to the cent (away from zero) at that moment, because the homeowner must transfer a real amount. Statement totals are sums of whole cents. 🟡 Owner asked for no rounding; confirm (MILESTONES open item).
- Fees are not part of `FinalAmount`, so they do not change `Payment.Amount`, reviews or the "higher than estimate" check. Tradie-facing earnings screens show fees; homeowner screens show the homeowner's fee as its own line ("TradieHunter fee"), never inside the labour price, and nothing when waived. Missing data is shown as unavailable, not zero.

### State machine (Direct jobs, v2 only)

| From → To | Actor | Guard |
|---|---|---|
| AwaitingConfirmation → AwaitingPayment | Homeowner | Approve; fees computed and stored; tradie's pay-to details shown to this homeowner only |
| AwaitingPayment → PaymentReview | Homeowner | A receipt is submitted (amount + image); sum of Submitted + Confirmed receipts may not exceed `AmountDue` (`409 overpayment`) |
| PaymentReview → AwaitingPayment | Tradie | Rejects the last pending receipt with a reason, or confirms a part payment with a balance left |
| PaymentReview → Completed | Tradie, or System (auto-confirm) | Confirmed receipts total at least `AmountDue`; the ledger entry is written in the same transaction |
| Any active → Disputed | Either party | Existing dispute; staff decide only when asked |

- **Auto-confirm:** a Submitted receipt with no tradie action after `Fees.AutoConfirmHours` (default 72) is confirmed by the system (`AutoConfirmed = true`) and both users are told. A tradie who disagrees must reject or escalate. Auto-confirm is paused while a dispute is open.
- **Auto-confirm cap:** the system confirms at most NZ$500 per job without the tradie (the sum of auto-confirmed receipts, so splitting does not get past it). A receipt that would exceed it stays `Submitted`, shows no auto-confirm time, and staff are alerted once after the window passes.
- **Bank reference:** the job's transfer reference is shown to both parties and named in the tradie's "receipt to confirm" notice.
- **Duplicate receipts:** every upload path refuses a reused image with the same message.
- **Staff resolving a disputed payment.** A dispute never changes the job's status, so a job in `AwaitingPayment` or `PaymentReview` would carry on once the dispute closed (auto-confirm would pick up an old receipt). Staff therefore choose a payment decision with the resolution: **Paid** (pending receipts confirmed, job `Completed`, fee charged; a note is required when receipts are short of the amount due), **NotPaid** (pending receipts rejected with the note, job back to `AwaitingPayment`, payment due again), or **CloseUnpaid** (pending receipts rejected, job `Cancelled`, no fee). `POST /api/admin/disputes/{jobId}/resolve` takes `paymentDecision` and refuses without it; the settlement and status change commit together before the dispute is marked resolved. For this the staff actor may move a Direct job `AwaitingPayment → Completed` and `AwaitingPayment` or `PaymentReview → Cancelled`; Platform jobs are unchanged.
- **Resubmit:** the homeowner can submit a new receipt after a rejection. After two rejections on one job, the app offers "Escalate to staff" prominently; it is available at any time.
- **Overdue homeowner:** the `OverduePayment` flag and homeowner reminders apply as in §6, but the tradie (who may escalate) is told about the overdue payment instead of staff.
- Every transition still goes through `IJobStatusService` (history + SignalR). Statuses, reason codes and the Platform path are untouched.

### Fee statements

1. **Ledger.** On `Completed` a `fee_ledger_entries` row is written (one per job, unique on `JobId`): labour base, homeowner fee, tradie fee, `Waived`, `CompletedAtUtc`, `StatementId` (null until assigned).
2. **Close.** `FeeStatementJob` runs weekly on `Fees.PeriodDay` (02:00 UTC, like `PayoutBatchJob`). For each tradie it assigns the unassigned non-waived entries to a new `fee_statements` row, sets `DueAtUtc = now + Fees.DueDays`, applies any carried credit, and notifies the tradie. No owed amount, no statement.
3. **Pay.** The tradie pays the platform account from the editable payment details (`Fees.AccountName`, `Fees.AccountNumber`, `Fees.ReferenceFormat`; missing details show a "contact support" state, never a placeholder) and uploads a receipt with the amount sent. One receipt can cover a whole statement; several are allowed.
4. **Verify.** Staff see the statement beside the receipt, enter the amount actually received and verify, or reject with a reason (the tradie resubmits). Receipt SHA-256 is unique, as for job payments. Statement status: `Issued` → `Submitted` → `Settled`; `Overdue` when `DueAtUtc` passes with balance left.
5. **Part and over payment.** A verified part payment reduces the balance but the statement stays `Overdue` until the balance is zero. An over-payment becomes credit applied to the tradie's next statement.
6. **Freeze.** A tradie with any `Overdue` statement is ineligible: `TradieEligibility` returns `fees_overdue` for offers, suggestions, board, quotes and the notification fan-out. The reason code also appears on the admin user page. Eligibility is derived from statements (due date passed and balance above zero), not from the stored status, so the freeze starts at the due moment and the lift is automatic when the last overdue balance reaches zero. It also covers accepting a quote or offer already received, and the board response carries `blockedReason: fees_overdue`; the tradie readiness response lists `fees_overdue` under `blocks`. Homeowners are never told why a tradie is unavailable. `FeeReminderJob` runs hourly (past-due statements are marked `Overdue`, then reminders go out; push with email fallback): at issue, 24 h before due, at due (the notice that says new work is paused), then daily while overdue, one overdue notice per tradie however many statements are behind. Staff get one alert (`fee_tradie_frozen_staff`) when a tradie becomes frozen.

### Data (new or changed)

| Table / column | Fields |
|---|---|
| `jobs` (new columns) | `PaymentMode`, `FeeHomeownerPercent`, `FeeTradiePercent`, `FeeWaived` (stamped at creation); `FeeHomeownerAmount`, `FeeTradieAmount` (stored at approval) |
| `direct_payment_receipts` | job, submitting homeowner, declared amount, receipt key, unique receipt SHA-256, status (Submitted/Confirmed/Rejected), reject reason, `AutoConfirmed`, submitted/reviewed UTC, reviewing tradie |
| `fee_ledger_entries` | job (unique), tradie, labour base, homeowner fee, tradie fee, `Waived`, completed UTC, statement id? |
| `fee_statements` | tradie, period start/end UTC, total due, credit applied, amount verified, due UTC, status (Issued/Submitted/Settled/Overdue), when the due-soon and overdue reminders last went out |
| `fee_statement_receipts` | statement, declared amount, receipt key, unique SHA-256, status (Submitted/Verified/Rejected), verified amount, verifier, reject reason |
| `PlatformSettings` keys | see config below |

Decimals are `(18,2)`, timestamps UTC. The tradie's existing bank details (name and number, encrypted) are the pay-to details shown to the assigned homeowner from `AwaitingPayment` in Direct mode; a tradie without them is ineligible in Direct mode (`no_payment_details`). 🟡 Confirm reuse of the payout account (privacy).

### Configuration (admin web: Settings > Payments; Staff and Superadmin edit; every change audited with old and new value)

| Key | Default | Notes |
|---|---|---|
| `Payments.Mode` | `Platform` | `Platform` or `Direct`; Direct needs `JobFlow:Version = 2` |
| `Fees.HomeownerPercent` | 1 | Share added to the homeowner's price |
| `Fees.TradiePercent` | 1 | Share owed by the tradie |
| `Fees.TrialActive` | true | Waives both portions for jobs created while on |
| `Fees.PeriodDay` | Monday | Weekday the statement period closes |
| `Fees.DueDays` | 3 | Days from issue to due date |
| `Fees.AutoConfirmHours` | 72 | Tradie confirmation window |
| `Fees.AccountName`, `Fees.AccountNumber`, `Fees.ReferenceFormat` | blank | Where tradies send fees; `{TradieCode}` (first 8 letters or digits of the user id, upper case) and `{PeriodEnd}` placeholders. A blank format means `FEE{TradieCode}`: NZ bank reference fields hold 12 characters, so the default stays short |

Percentages are 0 to 20 with at most two decimals. A missing row falls back to the default. Clients read `GET /api/config/payments` (mode, trial flag, percentages, no account numbers). Pages that do not belong to the active mode are hidden: in Direct, tradie earnings/payout screens and the admin payout, refund and job-payment queues are hidden unless they still hold open items from Platform jobs; in Platform, the fee screens and queue are hidden.

### API (new)

| Endpoint | Who |
|---|---|
| `GET /api/jobs/{id}/direct-payment` | Homeowner, assigned tradie: amount due, confirmed, remaining, receipts, pay-to details (homeowner only) |
| `POST /api/jobs/{id}/direct-receipts` (multipart: amount, image) | Homeowner |
| `POST /api/jobs/{id}/direct-receipts/{rid}/confirm`, `…/reject {reason}` | Assigned tradie |
| `POST /api/jobs/{id}/direct-payment/escalate {note?}` | Either party; opens a `Dispute`, audited `direct_payment.escalate` |
| `GET /api/tradie/fees`, `GET /api/tradie/fees/statements/{id}` | Tradie: accrued, statements, freeze state |
| `POST /api/tradie/fees/statements/{id}/receipts` (multipart) | Tradie |
| `GET /api/admin/fee-statements`, `GET …/{id}` | Staff |
| `GET /api/admin/fee-ledger?tradieId&fromUtc&toUtc&waived&page&pageSize` | Staff; rows newest first with totals over every match |
| `GET /api/admin/open-items` | Staff; counts of pending payments, refunds, payouts and fee receipts and overdue statements, for the menu |
| `POST /api/admin/fee-statements/{id}/receipts/{rid}/verify {amountReceived}`, `…/reject {reason}` | Staff; audited `fee_statement.verify`, `fee_statement.reject` |
| `GET|PUT /api/admin/settings/payments` | Staff, Superadmin; audited `settings.payments.update` |
| `GET /api/config/payments` | Any signed-in user |

The admin menu follows the mode: in Direct the payments, payouts and refunds queues are hidden while empty and the fee pages shown; in Platform the fee pages are hidden unless fee receipts or overdue statements are still open (a queue that holds items is always shown, so a mode switch strands nothing). The admin job detail returns `paymentMode`, and for Direct jobs the stamped fees, `amountDue`, the receipts with image links and `hasDispute`.

Using a Direct endpoint on a Platform job (or the reverse) returns `409 payment_mode_mismatch`. New jobs: `FeeStatementJob`, `FeeReminderJob`, `DirectReceiptAutoConfirmJob`.

### Help for disputes

The escalate sheet and the job's payment screen carry a static "Need help?" card that names NZ options for unpaid-work disputes (Disputes Tribunal, Citizens Advice). Agreed draft wording: "Can't agree on payment? Citizens Advice Bureau can explain your options. You may also be able to take a claim to the Disputes Tribunal." It carries no dollar limit, so it does not go stale when the Tribunal limit changes. The tradie's bank details screen says homeowners will see the account name and number. Tradies on a marketplace are normally independent contractors, so employment-law bodies usually do not apply. 🟡 Wording and limits need a legal check before launch; no legal-entity wording appears in the app in this stage.

### Known limits

The platform does not see the transfer between homeowner and tradie, only receipts and confirmations. Fee collection relies on the weekly statement, reminders and the freeze. Off-platform dealing after an introduction cannot be detected. Reconsider commission vs subscription if diversion appears ([MVP §5](MVP.md#5-explicitly-out-of-scope)).

## 16. Community verification (P14): built

For the initial stage staff do not check tradie credentials before they work. Tradies declare them, the homeowner checks them on the job, and staff act on reports. The existing staff review (§3, §8, §9) stays in the code and is turned on or off by one setting.

### Decisions of record (owner, 2026-12-22)

| ID | Decision |
|---|---|
| P14-D1 | `Verification.AdminEnabled` turns staff credential verification on or off. It starts **off**. No existing feature is deleted. |
| P14-D2 | The setting is **not stamped** on jobs or profiles. A change applies at once, to jobs already in progress too. |
| P14-D3 | Identity is auto-approved. The homeowner confirms it on the job. |
| P14-D4 | Licensed work: the tradie declares the licence, and the homeowner checks it before work starts. |
| P14-D5 | A homeowner who rejects the credential cancels the job with no fee and no strike. A report goes to staff. |
| P14-D6 | Reports are handled by hand. Staff are notified in the app, and reports are collected on the tradie's admin profile. No automatic penalty or threshold. |
| P14-D7 | Staff warn first and the tradie can dispute. Suspension stays as it is today. |
| P14-D8 | The homeowner is asked to confirm identity on every job. It blocks the start only on licensed work. |
| P14-D9 | On licensed work the job stays `Booked` until the homeowner answers. Reminders only: no auto-confirm and no auto-cancel. |
| P14-D10 | An insurance answer of "No" creates a report only if the tradie declared insurance. |
| P14-D11 | A warning is not required before suspension, so staff can act on urgent cases. |
| P14-D12 | Staff alerts go to the admin bell and email, as existing staff alerts do. |
| P14-D13 | Flow version 1 jobs have no homeowner check. |
| P14-D14 | Time limits and reminder intervals are settings. |

### Settings (admin web: Settings > Verification; Staff and Superadmin; every change audited with old and new value)

| Key | Default | Notes |
|---|---|---|
| `Verification.AdminEnabled` | `false` | Off: the rules in this section apply |
| `Verification.DisputeWindowDays` | 7 | 1 to 90. Fixed on each warning when it is issued, so later changes do not move an existing deadline |
| `Verification.CheckReminderHours` | 24 | 1 to 168. How often the homeowner is reminded while a licensed job waits for their check |

Stored in `PlatformSettings`; a missing row means the default.

### Declared credentials (setting off)

- **Identity.** A new tradie is `IsVerified` at registration with no ID upload (upload stays optional). Switching the setting off also approves existing unverified tradies, except those whose Identity document was rejected.
- **How approval happened.** `tradie_profiles.VerificationSource` = `Auto` or `Staff`.
- **Licence.** For a `RequiresLicence` service the tradie enters board, licence number and expiry date; all three are required and the file is optional. Saved as a credential with new status `Declared`.
- **Insurance and required certificates.** A `Declared` credential is enough to be matched. Insurance takes an expiry date and sets `HasInsurance`.
- **Gates.** `TradieEligibility`, matching, the tradie list, the board, quotes and notifications accept `Approved` or `Declared`. Board, service link and expiry rules are unchanged, and the expiry job covers declared items.
- **Existing items.** Pending licence, insurance and certificate uploads become `Declared` if they have the fields above; otherwise the tradie is asked to complete them. `Rejected` items stay rejected.
- **After a staff rejection.** A later credential of the same type stays `Pending` until staff approve one, and so does an Identity upload after a removed manual verification. A licence number staff rejected on any account, or one another active tradie already holds as `Declared` or `Approved`, stays `Pending` for staff. Numbers match per licence board, however they are punctuated (a rejection with no board matches any board). The uploader is not told why.
- **Automatic approval conditions.** The backfill only approves active accounts with a confirmed email. Identity, certifications and other documents need a file.
- **Payout details.** A changed account name or number clears the staff bank check.
- **Staff queue.** Credential and application queues are hidden unless they hold open items. Bank account checks, payment checks and disputes are unchanged.

### Switching the setting back on

Auto-approved tradies and `Declared` credentials keep counting while staff review them. They appear in the queues, oldest first. Approving sets `Approved` or `Staff`; rejecting removes eligibility as today. New registrations and new uploads need staff approval. The homeowner check stops being asked, including on booked jobs.

### Labels

A badge follows how the item was checked, not the current setting.

| State | Shown as |
|---|---|
| Staff-approved identity | Verified |
| Auto-approved identity | Not yet checked |
| Declared licence or insurance | Licence (self-declared), Insurance (self-declared) |

The landing page and app copy must stop saying tradies are "licence-checked" or that the admin team verifies them. The Terms of Service must say the homeowner does the check.

### Homeowner check before work starts (setting off, flow version 2)

- Offered from `Booked`, at any time before start. Shows the tradie's name and, for licensed services, board, licence number, expiry and a link to that board's public register.
- **Licensed service:** `POST /api/jobs/{id}/check-in` and `/start` return `409 credential_check_required` until the homeowner confirms. Both sides are told, and the homeowner is reminded every `CheckReminderHours` until they answer.
- **Other services:** an identity confirmation is offered but does not block the start.
- **Confirm** stores who, when and what was shown, on the job. It belongs to that tradie: a re-matched job is checked again. A licensed job with no current licence on file cannot be confirmed (`409 licence_unavailable`), only rejected.
- **Reject** stays available while the job is `Booked`, also after a confirm.
- **Reject** (reason required) moves the job `Booked → Cancelled` through `IJobStatusService`, with `cancelled_by = homeowner` and reason code `credential_not_verified`. No cancellation fee in either payment mode, no strike or counter for the homeowner, no automatic flag on the tradie. It creates a report. The tradie is told why the job was cancelled, without the homeowner's words. The general cancel endpoints refuse `credential_not_verified`.

### After completion

- On `Completed` the homeowner is asked "Did you see proof of insurance?": Yes, No or Didn't ask. It is separate from the blind review and optional to answer.
- The homeowner can also add a credential concern in their own words. The answer and the concern are sent together, once per job.
- "No" for a tradie who declared insurance, or any written concern, creates a report. Other answers are only recorded.

### Reports

- Only the homeowner of a job booked with that tradie can file one, at most one per job.
- Each report notifies staff (existing staff alert: admin bell and email).
- The admin user page lists all of a tradie's reports with job, type, text, date and resulting warning. Staff can mark a report reviewed with no action, or warn from it.
- Homeowners and the public never see reports.

### Warnings and disputes

- While staff verification is off, the existing warn action also creates a `user_warnings` row, sends an in-app and push notice besides the email, and sets the dispute deadline.
- The tradie sees the reason, the related report text and the job, with nothing about the homeowner beyond what the job already showed.
- Before the deadline the tradie can dispute once, with text and up to 5 attachments (JPEG, PNG, HEIC or PDF, 10 MB each, private storage). Staff are notified.
- With the setting on, warn behaves as before. Warnings issued earlier can still be disputed and decided.
- A warned homeowner gets the email and a push but has no dispute screen.
- Staff **uphold** or **withdraw**, with a note. Withdrawing lowers the `Manual` flag counter and clears `ThresholdHit` below 3.
- An unanswered deadline changes nothing. The system does not require a warning before suspension.

### Data (new or changed)

| Table / column | Fields |
|---|---|
| `tradie_profiles` | `VerificationSource` (existing verified rows become `Staff`) |
| `tradie_credentials` | status `Declared`; file key optional for it |
| `job_credential_checks` | job (unique), homeowner, result (Confirmed/Rejected), licence details shown, reason, checked UTC, insurance answer, answered UTC |
| `tradie_reports` | job (unique), tradie, homeowner, type (CredentialRejected, InsuranceNotShown, CredentialConcern), text, created UTC, reviewed by/at |
| `user_warnings` | user, report id?, account flag id?, reason, issued by/at, dispute deadline, dispute text and files, disputed UTC, outcome (Upheld/Withdrawn), decided by/at, note |

### API (new)

| Endpoint | Who |
|---|---|
| `GET`/`PUT /api/admin/settings/verification` | Staff, Superadmin |
| `POST /api/tradie/credentials` (existing, multipart) takes an optional file plus `licenceBoard`, `licenceClass`, `licenceNumber`, `expiresOn` while the setting is off | Tradie |
| `GET`/`POST /api/jobs/{id}/credential-check` (body `{result: Confirmed or Rejected, reason?}`) | Booking homeowner |
| `POST /api/jobs/{id}/completion-feedback {insurance?, concern?}` | Booking homeowner, after `Completed` |
| `GET /api/admin/users/{id}/reports`, `POST /api/admin/reports/{id}/review` | Staff, Superadmin |
| Job detail gains `credentialCheck` (required, state) | Both sides of the job |
| `GET /api/tradie/warnings`, `POST /api/tradie/warnings/{id}/dispute` | The warned tradie |
| `GET /api/admin/users/{id}/warnings`, `POST /api/admin/warnings/{id}/decide {outcome, note}` | Staff, Superadmin |
| `POST /api/admin/users/{id}/warn` takes an optional `reportId` | Staff, Superadmin |

### Tests

Setting on behaves as today. Setting off: eligibility with declared items, start blocked until confirmed, reject path (no fee, no strike, one report), dispute window edges, switching in both directions, expiry of a declared licence.

### Known limits

- Nobody at TradieHunter confirms a licence before work. Legal review is needed before launch.
- A homeowner can confirm without really checking.
- Suspending a tradie does not change their booked jobs.
- Flow version 1 jobs have no homeowner check.

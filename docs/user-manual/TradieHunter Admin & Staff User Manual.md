# TradieHunter — Admin & Staff User Manual

*For platform Staff and Superadmins using the TradieHunter admin web app. Reflects product version 1.7 (job flow version 2, "pay at completion"). Written from the project docs (PRD, SPECS, QA, manual-testing journeys) and the admin web source.*

## 1. What this manual covers

TradieHunter is a New Zealand marketplace that connects homeowners with tradies. Homeowners and tradies use the mobile app. **You use the admin web app**, which exists to keep the marketplace trustworthy: you vet tradies, verify payments, pay tradies out, resolve disputes and act on problem accounts.

> **Current setting: Direct payment with the free period on.** Homeowners pay tradies directly and no fee is charged. You do not verify job payments or pay tradies out for these jobs. See section 15.1. The Payments, Payouts and Refunds sections (10 to 12) apply only to jobs posted in Platform mode.

**Support hours:** 8am–6pm NZT. **Service targets:** verify a payment in under 30 minutes in business hours; resolve a dispute within 48 hours; review a tradie's documents within 24 hours.

### Staff vs Superadmin

|  | Staff | Superadmin |
| --- | --- | --- |
| Review applications, credentials, payments, payouts, refunds, disputes | Yes | Yes |
| Manage users and flags, manage services | Yes | Yes |
| View Quotes settings | Read-only | Can edit and save |
| Invite new staff | No | Yes |
| Open the Hangfire job dashboard (`/hangfire`) | No | Yes |

There is no separate "Admin" role. Staff and Superadmin accounts are never self-registered; they are created by invitation only.

## 2. Getting in

### Accepting your invitation (first time)

1. Open the invitation email from TradieHunter. The link expires after **24 hours**.
2. On the activation page (`/staff/activate`), enter your email, choose a password and confirm it.
3. Sign in on the normal login page.

If you try to sign in before accepting, you will see: *"This invite hasn't been accepted yet. Use the link in your invite email."* If the link has expired, ask a Superadmin to send a new invite.

### Signing in and out

- Go to the admin site. If you are signed out, any page redirects you to **Login**.
- Wrong credentials show a friendly error. Repeated failed attempts lock the account temporarily.
- A deactivated account shows *"Account is deactivated."*
- If you sign in with a non-staff account you land on a **403 Forbidden** page.
- **Log out** from the user menu in the top bar. Your session is held in a secure cookie; nothing is stored in the browser's local storage.

## 3. Finding your way around

The left sidebar (a slide-out drawer on phones) has these sections:

| Section | Use it to |
| --- | --- |
| Dashboard | See platform health and what needs attention |
| Users | Search users, see flags, warn, suspend, deactivate |
| Jobs | Look up any job and follow it through its steps |
| Applications | Review new tradies' documents (the main vetting tool) |
| Credentials | Work the queue of individual credential documents |
| Payments | Verify or reject homeowners' bank-transfer receipts |
| Payouts | Pay tradies weekly in batches |
| Refunds | Process refunds owed to homeowners |
| Disputes | Resolve disputes between homeowners and tradies |
| Audit Logs | See who did what, with old and new values |
| Services | Manage the service catalogue and its licence/insurance rules |
| Fee statements | Direct mode: verify tradies' fee receipts |
| Fee ledger | Direct mode: fees for each completed job, including waived ones |
| Settings | General, Quotes, Cancellation, Payments and Verification settings |

The **notification bell** in the top bar shows staff alerts (for example a payment waiting too long, a job nobody could take, or a payout held because bank details are unchecked). Every staff alert is also emailed to you.

## 4. Dashboard

The dashboard summarises the marketplace:

- **Total users**, **Active jobs**, **Pending verifications** (this equals the credential queue count), **Flagged disputes**
- Timing and conversion measures such as **Activation rate**, **Tradie response**, **Match → payment** and **Payment verification**. A dash (—) means the figure is not available; it is never a made-up zero.
- **Recent jobs**, **Unverified tradies** and **Flagged disputes** tables with quick links (Review, Verify).

If a panel fails to load you will see *"Failed to load dashboard stats"* with a **Retry** button.

## 5. Your daily routine

A good order for a working day:

1. **Payments** — clear the receipt queue first; these are the tightest SLA.
2. **Applications** — review tradies waiting longest.
3. **Disputes** and flagged users.
4. **Payouts** — on Mondays, after the weekly batch is created.
5. Check the **bell** for alerts, and **Refunds** if any are pending.

### Colour-coded waiting times

| Queue | Green | Amber | Red |
| --- | --- | --- | --- |
| Applications (age of oldest pending document) | under 24 h | 24 h or more | 48 h or more |
| Payments (time since receipt submitted) | under 15 min | over 15 min | over 30 min (automatic escalation alert) |

## 6. Applications — vetting tradies

> **Staff review is off at launch** (Settings → Verification). Tradies declare credentials and homeowners check them. **Applications** and **Credentials** are hidden from the menu unless they hold open items. The rest of this section applies when review is on.

**Applications** lists tradies who have documents waiting, **oldest first**, with an SLA colour. This is where tradies become "verified" and able to receive work.

### Reviewing an application

1. Open a tradie's application. You will see their documents, a **setup checklist** (work area, hours, trades and rates, credentials, payout), and an **eligibility** panel.
2. **Claim** the application so a colleague does not review it at the same time. Another staff member who opens it sees who holds the claim and cannot approve; they can **Take over**. A claim lapses automatically after **60 minutes**.
3. Open each document in the viewer and approve or reject it (rules below).

### Approving documents

| Document | What approving does | What you must enter |
| --- | --- | --- |
| **Identity** (photo ID, proof of address) | Marks the tradie **Verified** | Nothing extra |
| **Licence** | Lets the tradie take licence-gated services | **Board** (the box suggests EWRB, PGDB, LBP), **licence number**, optional class, and an **expiry date of today or later** |
| **Insurance** | Gives the tradie the **insured** badge | An **expiry date** |
| Certification / Other | Counts toward services that require it | You may link it to a specific service |

The **Approve** button stays disabled until every required licence field is filled. The board is stored in upper case.

> Only an **Identity** decision changes whether a tradie is verified. Rejecting a licence or insurance document does **not** unverify a tradie, so they keep working while you re-check. Rejecting the Identity document does unverify them, unless you have manually verified them.

### Rejecting documents

Choose a reason code so the tradie sees standard wording: `unreadable`, `name_mismatch`, `wrong_document`, `wrong_board`, `expired`, `incomplete`, or `other`. A code alone is fine; with `other` you **must** add a note. The tradie can upload a replacement, which goes back to the queue as pending.

### Verify manually

If you are confident about a tradie without the normal Identity document, use **Verify manually**. A written reason is required, the action is audited, and it survives later document decisions. Use **Remove verification** (reason required) to take the override away.

### Bank account check

If the tradie has entered payout details, compare the account name to their identity and tick **Account name matches**. Until this is ticked, their payouts are held. Editing their bank details later clears the tick.

### Licence and insurance expiry

The system reminds tradies 30 days and 7 days before a licence or insurance document expires. When one expires, the tradie is notified, services that need it are paused for them (the insured badge drops unless another current certificate remains), and staff are alerted. You do not need to take action for the pause to happen.

## 7. Credentials queue

**Credentials** lists individual documents waiting for review across all tradies. Approving needs the same details as above; rejecting always needs a reason. You can link a licence or certification to the service it covers. The page warns you when a credential cannot satisfy any service the tradie has priced, or when its licence board does not match.

## 8. Users and flags

**Users** lets you search and filter (including a **flagged** filter for accounts that have crossed a threshold). Opening a user shows:

- Account details: role, email, status, joined date, business name
- Performance: rating, jobs posted/completed, disputes
- Reviews, recent jobs and account flags
- For tradies: an **eligibility** card listing why the tradie can or cannot receive jobs, plus online status and last seen (never a made-up time)

### Actions on a user

| Action | Effect |
| --- | --- |
| **Send Warning** | Warns the user; recorded in the audit log |
| **Suspend Account** | Suspends the account; the user is told |
| **Resolve Flags** | Closes open flags after you have acted |
| **Deactivate** | Locks the account, signs the user out everywhere and removes them from matching. **A note is required.** The note is stored in the audit log and shown to staff but is **not** included in the email to the user |
| **Reactivate** | Restores the account; a note is required and the user is emailed |
| **Verify manually / Remove verification** | See section 6 |

### Account closure requests

For an email asking to close an account or delete personal information, reply **within 20 working days**.

1. Check the request came from the address on the account. If in doubt, confirm who is asking.
2. Check for open jobs, payments, fees owed, refunds, payouts and disputes, and say what must be settled first.
3. **Deactivate** the account with a note giving the request date. The user gets the "account suspended" email, so tell them to expect it.
4. Deactivating deletes nothing. Pass the deletion to the system owner, who does it by hand.
5. Keep financial records for at least 7 years, plus anything needed for claims and safety.
6. Reply saying what was closed, what was deleted, what is kept and why.

Staff also get a monthly list of inactive accounts. Nothing on it is changed automatically.

### Types of flag

Repeat canceller, repeat no-show, abuse (created by user reports), manual, low rating (average under 3.0 after at least 3 reviews) and overdue payment. Flags attach to a person, not a job. Low-rating flags never suspend automatically — you decide.

### Why isn't this tradie getting jobs?

On the user page, the eligibility card shows reason codes:

| Code | Meaning |
| --- | --- |
| `account_not_active` | Account is deactivated |
| `unavailable` | Tradie has paused availability |
| `offline` | App is closed / tradie not currently online |
| `no_rate_for_service` | Tradie has not priced that service |
| `not_licensed` | Licence missing, expired, wrong board, or not covering the service |
| `no_insurance` | Service requires insurance the tradie lacks |
| `blocked` | Homeowner has blocked this tradie |
| `out_of_area` | Job is outside their service radius |
| `no_location` | Tradie has no confirmed work address |

A tradie can be active for some services while others are hidden.

### Homeowner reports and warnings

A rejected homeowner check, missing insurance or a written concern creates a report. Staff are alerted, and the tradie's user page lists it under **Homeowner reports**.

- **No action** marks it reviewed.
- **Warn from report** emails the reason and, while staff review is off, creates a warning the tradie can dispute before its deadline (set in Settings → Verification).
- Under **Warnings**, read the dispute and attachments, then **Uphold** or **Withdraw** with a note the user can read. Withdrawing lowers the manual flag counter.

A warning is not required before suspending.

## 9. Jobs

**Jobs** lets you look up any job. The job page shows:

- A **progress stepper** for the current stage
- The **chat transcript** (left) and **timeline** (right), with job photos
- An **Offers** card: each offer shows the tradie, response, stage and match score. Expand **Why this tradie** for the ranking factors (distance, rating, hours fit, responsiveness, reliability, trust, load). Older jobs say *"No match details were saved."* This information is for staff only — homeowners and tradies never see it.

### How a job moves (what the statuses mean)

`Requested` → `Booked` (tradie accepts) → `InProgress` (check-in) → `AwaitingConfirmation` (check-out with final hours) → `AwaitingPayment` (homeowner approves the amount) → `PaymentReview` (receipt uploaded) → `Completed` (you verify the receipt). Any job can become `Cancelled`, `Expired` or `Disputed`. Older jobs created before the new flow follow the legacy order (pay before booking).

Every status change is recorded in the job history with who did it and why.

### Jobs nobody can take

If matching finds no eligible tradie, the job is **held open** (24 hours by default). The homeowner is told, and you get **one** alert email. If nobody becomes available in that time, the job is cancelled with reason `no_tradie_found`. Approving a missing licence or bringing a tradie online can clear the hold.

## 10. Payments — verifying receipts

> Platform mode only. In Direct mode the tradie confirms the homeowner's receipt.

Homeowners pay **after** approving the final amount, by bank transfer to the platform, then upload a receipt. Your job is to confirm the money actually arrived.

1. Open **Payments**. Each row shows the age of the submission (amber over 15 minutes, red over 30).
2. Open a payment. You see the **expected amount** beside the **receipt**, and the unique **reference code**. For new-flow jobs the amount is itemised (labour plus approved extras) with the completion date.
3. Compare the receipt against your bank statement: amount, reference, date.
4. **Verify** — the job becomes **Completed** and a payout is created for the tradie (status Pending).
5. **Reject** — a reason is required. The homeowner sees the reason, the job returns to *awaiting payment*, and they can upload again.

The system blocks the same receipt file being used twice (duplicate detection). **Overdue** (`/payments/overdue`) lists new-flow jobs past their payment date. When the payment window ends (24 hours after approval by default), the homeowner is notified and gets an overdue-payment flag, which stops them posting new jobs until the payment is verified. Staff are alerted about Platform jobs. The homeowner is warned 12 hours before the window ends, and reminded again 24 and 72 hours after the window ends if the job is still unpaid. The job itself stays payable.

## 11. Payouts — paying tradies

> Platform mode only. Direct jobs create no payout and no commission.

Each Monday (02:00 UTC) the system groups pending payouts into a **batch** (status Scheduled). Only tradies whose bank account name has been checked are included; others stay **Pending** and staff get an alert.

1. Open **Payouts** to see the queue; filter with **Show missing only** to find tradies with no bank details.
2. Open a **batch**. Bank numbers are masked except the last four digits.
3. Transfer the money to each tradie in your bank.
4. Click **Process**, enter the **transfer reference** (required) and confirm. The payout becomes Processed and the tradie is notified.

**Process** is disabled when bank details are missing. If a tradie is unchecked, follow the link to their application and complete the bank check.

### How the money is calculated

```
Final amount = final hours × hourly rate + approved extras
Commission = 12.5% of labour (default; set by configuration)
Tradie net = final amount − commission
```

Example: 3.5 h at $80.00 = $280.00 labour, plus $120.00 approved materials = $400.00 paid by the homeowner. Commission is 12.5% × $280.00 = $35.00, so the tradie nets $365.00. Commission is visible only on the tradie side.

## 12. Refunds

> Platform mode only. In Direct mode the platform never holds the homeowner's money.

The **Refund queue** shows amounts owed to homeowners — mainly after a dispute is resolved in the homeowner's favour once they have paid, and for older-flow jobs. Each row shows the suggested amount, any penalty, and the reason. You can edit the penalty and hours-worked amount. To process: transfer the money back, enter the **Transfer reference** (required), attach proof of the transfer if you have it (optional), and click **Process**. The homeowner is notified of the amount and reference. Under the new flow there are no refunds before completion, because nothing has been paid yet.

## 13. Disputes

Either party can open a dispute with a reason and evidence (photos, documents, text).

1. Open the dispute. You can see both parties, the **chat**, time logs (check-in/out) and all **evidence**.
2. Decide the outcome: **Full Refund**, **Partial Refund**, **No Refund** or **No Action**.
3. Add an **admin note**, confirm in the resolution dialog, and the job moves to Completed or Cancelled.

Both users are notified and the decision is audited. There is no automated resolution — each dispute is a human decision. Aim to resolve within 48 hours.

### Disputes about a direct payment

Receipt problems stay between the homeowner and the tradie unless one of them escalates. While a Direct job is waiting for payment, choose a payment decision instead of a refund:

| Decision | Result |
| --- | --- |
| **Payment received** | Pending receipts are confirmed and the job is Completed. Add a note if the receipts are short of the amount due |
| **Not paid** | Pending receipts are rejected and payment is due again. A note is required |
| **Close unpaid** | The job is cancelled with no fee |

## 14. Services

The **Services** page manages what homeowners can book. The catalogue has two levels: **category** (for example Plumber, Electrician) and **service** under it.

- Add, rename, reorder or deactivate categories and services. Built-in trades can be renamed or deactivated but not moved or deleted.
- Deactivating hides the service from new jobs; existing jobs are unaffected.
- You can only delete a category or service nothing refers to; otherwise the system tells you why.
- Click **Edit** on a service for its rules: **requires licence** (with the licence board, such as PGDB for plumbing and gas or EWRB for electrical) and **requires insurance**.

> Changing a service's requirements immediately changes which tradies can be matched, offered the service, or quote for it. Restore any requirement you change while testing. Every change is audited as `service.update`.

## 15. Settings

Settings has five tabs:

- **Payments** — payment mode, free period and fee settings (section 15.1). Staff and Superadmins can edit.
- **Verification** — whether staff review tradies' documents, and related time limits.
- **General** — currency code and symbol, timezone, phone format/country code, default match radius (km), and feature switches for Matching, Chat, Reviews and Scheduling. Click **Save changes**.
- **Quotes** — how long an open project stays on the board and how long a quote stays valid (1–720 hours; defaults 72). Staff see this read-only; a Superadmin can save. New values apply to new jobs only.
- **Cancellation** — the settings behind the cancellation fee homeowners pay for cancelling a booked or in-progress job.

The cancellation rules in force by default: free within 30 minutes of booking and when cancelling more than 24 hours before a scheduled start; free for reasons such as tradie unavailable, tradie no-show, emergency or system failure; otherwise 10% of the estimate (minimum $20, maximum $100) for a booked job. For a job in progress it is the elapsed time billed in quarter-hours (minimum one hour) **plus** the booked-job fee, capped at the estimate. The tradie receives 80% of the fee. These fees apply to Platform jobs only.

Staff and Superadmins can edit these fields, and changes apply to new bookings:

- Grace window (minutes) and Free before start (hours).
- Booked fee (%), Booked fee min ($) and Booked fee max ($).
- In-progress min billable hours, Hours rounding increment and In-progress cap (% of estimate).
- Tradie share (%) and Extra waived reason codes.

### 15.1 Direct payment and the free period

**To check or turn on:** Settings → **Payments** → set **Payment mode** to **Direct** → keep **Free period** on → **Save payment settings**. The change is audited.

**What it means**

- The homeowner pays the job price straight to the tradie's bank account. No TradieHunter fee is shown or charged.
- The homeowner uploads a receipt and the **tradie** confirms or rejects it. Part payments are allowed.
- A receipt the tradie ignores is confirmed automatically after 72 hours, up to NZ$500 per job. Above that it waits, and staff are alerted.
- There are no cancellation fees, commission or payouts.
- Completed jobs appear in the **Fee ledger** as waived, with no fee. No fee statements are issued.
- A tradie with no bank account name and number gets no direct-payment work (`no_payment_details`).

Changes apply only to jobs posted after saving. Menu items for the other mode are hidden unless they still hold open items.

**Ending the free period:** fill in **Fee account name**, **Fee account number** and, if wanted, the reference format, then switch **Free period** off. Jobs posted during the free period stay free.

**Once fees apply** (defaults): the homeowner pays 1% on top to the tradie, and the tradie owes that 1% plus their own 1%, both on labour only. Statements close on Monday and are due in 3 days. Open **Fee statements**, compare the receipt with your bank, then **Verify** with the amount actually received, or **Reject** with a reason. An overdue balance pauses the tradie's new work (`fees_overdue`) until it is paid.

## 16. Audit Logs

Every significant staff action is recorded with the actor, time, and **old and new values**, newest first. Examples: `user.verify_override`, `user.deactivate`, `bank.verify`, credential decisions, `service.update`, `settings.quotes.update`, `staff.invite`. Use it to answer "who changed this and when?"

## 17. Superadmin-only tasks

- **Invite staff:** from the staff/admin area, send an invite to a new colleague's email (24-hour link). Re-sending an invite is audited.
- **Hangfire dashboard** at `/hangfire`: monitor and manually trigger background jobs (offer timeouts, payout batch, licence-expiry reminders, review reveal, auto-approve). Always requires a signed-in Superadmin.
- **Save Quotes settings.**

## 18. Quick reference

### Why a tradie can't see or take a job

Account active · verified (approved Identity or manual override) · available and online · has priced the service · not blocked · inside their radius (max 50 km) · approved, unexpired licence from the right board when required · insurance when required.

### Privacy rules to respect

- Tradies see only the suburb until a job is **Booked**; exact address and phone appear after booking.
- Credentials, receipts and dispute evidence are private; documents open through short-lived secure links. Never forward them by email.
- Bank details are masked except the last four digits.
- Never paste passwords or tokens into support tickets.

### Timing at a glance

| Event | Timing |
| --- | --- |
| Staff invite link | 24 hours |
| Homeowner payment window | 24 hours after approval (default) |
| Payment due-soon warning | 12 hours before the window ends |
| Overdue payment reminders | 24 and 72 hours after the window ends |
| Application claim | lapses after 60 minutes |
| Homeowner approval auto-approves | 48 hours after check-out, only if inside tolerance and no pending extras |
| Price-adjustment request expires | 48 hours (reminder at 24) |
| Blind reviews revealed | when both submit, or 7 days after completion |
| Held-open job cancelled | 24 hours (default) |
| Large-job contract notice | quotes of NZD 30,000 or more |

## 19. Troubleshooting

- **I can't approve an application.** Someone else holds the claim. Use **Take over**, or wait 60 minutes.
- **Licence "Approve" is greyed out.** Fill in board, number and an expiry date of today or later.
- **A payout won't join the batch.** Check the tradie's bank account name (tick **Account name matches**) and that details exist.
- **A tradie says they get no jobs.** Open their user page and read the eligibility reason codes.
- **Receipt rejected as a duplicate.** The same file was used for another payment; ask the homeowner for the correct receipt.
- **A page says it failed to load.** Click **Retry**; if it persists, ask a Superadmin to check the system.

## 20. Notes on this manual

Status at 27 December 2026:

- **Legal (before launch):** a New Zealand lawyer has not yet reviewed the Terms and Privacy Policy. The company name and registration details, the "Need help?" wording and the security owner actions are also still to be confirmed.
- **Project jobs:** enabled. The system owner has decided a separate legal review is not required.
- **Data lifecycle:** old chat messages, job photos and push tokens can be purged automatically, but this is off until the system owner turns it on. Staff get a monthly list of inactive accounts to review. Account deletion is not built, so staff handle requests by hand (see [Account closure requests](#account-closure-requests)).
- **Parked for the Direct payment trial:** financial-services registration, a dispute-resolution scheme, AML/CFT assessment and trust-account separation. Revisit them before the free period ends or Platform mode is used.

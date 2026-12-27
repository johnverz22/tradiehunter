# 19 — Implementation tasks: launch readiness (open items)

> **Source:** docs and code review of `main` at `1b7fa4b` (2026-12-27). Read from the source; nothing was built or run.
> **Scope:** launch with `Payments.Mode = Direct` and `Fees.TrialActive` on (no fees charged). PRD §8 items not needed for that are parked at the end.
> **Convention:** `[ ]` todo, `[x]` done, `[~]` parked (say why).
> **Rules for every task:** time is UTC, every status change goes through `IJobStatusService`, mobile and web use design tokens only. Update SPECS / MILESTONES (skill `docs-sync`) when behaviour lands.

## Phase 0 — owner and legal (no code)
- [ ] O0.1 NZ lawyer review of Terms and Privacy Policy v1.0. The draft banners were removed in `1b7fa4b`; `landing/README.md` still asks for review before launch, and task 16 D0.2 is still `[~]`. Include the NZ$500 liability cap and the 24-month inactivity period.
- [ ] O0.2 Confirm the company name and registration (NZBN, registered office, postal address) and add them to both pages.
- [ ] O0.3 Legal read of the "Need help?" wording (MILESTONES open item 21d).
- [ ] O0.4 Security owner actions from task 17 (O0.1 to O0.3): rotate `JWT_SECRET` and any exposed OAuth secret, rotate or delete seeded accounts, revoke the pasted GitHub token.
- [ ] O0.5 Legal review before enabling Project jobs in production (large-job contract rules, PRD §8). This applies in Direct mode too; park it only if Project jobs stay disabled.

## Phase 1 — before turning on Direct mode
Done when: QA §7a is recorded as passed and SPECS §15 matches it.
- [ ] D1.1 Run `dotnet test`, apply all `P13…` migrations and run `flutter test`. SPECS §15 and MILESTONES 21e say parts were never run; if CI now covers them, update both notes.
  - 2026-12-27: at `95e426b`, `dotnet test` (771), `flutter analyze` and `flutter test` (779) pass. Open: apply the `P13` migrations on a real database.
  - 2026-12-27: CI Pipeline run 274 (`c256ebd`) passed: backend tests, Dart format, `flutter analyze` and `flutter test`. CI does not apply migrations to a database.
- [ ] D1.2 Run QA §7a. SPECS §15 says to keep `Payments.Mode = Platform` until it passes.
- [ ] D1.3 Re-run the Platform tour on a stack left on `Direct` (task 15 E2.3).
- [ ] D1.4 Live run with two simulators: Platform, Direct, Platform (task 15 E8.4).
- [x] D1.5 Fix or rule out: `ResolveDisputeAsync` marks a Platform dispute resolved before a status change the transition table refuses (MILESTONES 21f).
  - Ruled out by code review: the transition throws before `SaveChangesAsync`, so nothing is stored. Regression test added in `NotificationN2PathTests` (passes in CI at `c256ebd`).

## Phase 2 — payment reminders
- [ ] R2.1 Decide: build the 24 h and 72 h homeowner payment reminders, or drop them from the docs. Task 14 R3.9 says they are not built in either mode. The user manuals say they are sent.
  - Owner decision. Admin and homeowner manuals now describe what the code does (no reminders). Terms §6 still says reminders are sent: the one sent when the window ends is the only one.
- [ ] R2.2 Confirm the payment window. `WindowHours` is 2 in `appsettings.json`, so a homeowner can be flagged and blocked from posting soon after approving.

## Phase 3 — data lifecycle (P11)
Done when: the system does what the Privacy Policy says, or the policy says what is done by hand.
- [x] L3.1 Retention config and purge job for chat messages and job photos (about 2 years).
  - `DataRetentionJob`, config section `DataRetention`. Off by default (dry run); turn on per `docs/OPERATIONS.md`, otherwise nothing is deleted.
- [x] L3.2 Review or anonymise accounts inactive for about 24 months; keep financial records at least 7 years.
  - Built as review only: a monthly staff alert and audit entry. Nothing is anonymised. Financial records are not purged at all.
- [x] L3.3 Purge stale device push tokens and log every purge.
  - Tokens not refreshed for 270 days are purged; each real purge is logged and audited. Same switch as L3.1.
- [ ] L3.4 Account closure and deletion: write the staff procedure for email requests (reply within 20 working days), then decide whether to build an admin action.
  - Staff procedure written (`docs/OPERATIONS.md`, Account closure requests). Open: whether to build a delete/anonymise admin action.

## Phase 4 — legal pages in the app
- [x] A4.1 Bring `mobile/lib/ui/auth/terms_screen.dart` in line with web Terms v1.0, or open the web page. It is still marked DRAFT and has its own wording.
  - The app screen now opens the web Terms and Privacy pages. Analyze and tests pass in CI at `c256ebd`.
- [ ] A4.2 Check the live Privacy and Terms links. `appsettings.json` points to `tradiehunter.nz`, while deployment and support use `tradiehunter.com`, and `docker-compose.prod.yml` does not override it.
  - Default URLs now point to `https://tradiehunter.com/terms/` and `/privacy/`. Open: check they load on the deployed site and that no environment overrides them with `.nz`.

## Phase 5 — documentation
- [ ] M5.1 Merge the three user manuals into one `docs/user-manual/TradieHunter User Manual.md`, if still wanted.
- [x] M5.2 Admin manual: the licence button is **Approve**, not Confirm (review and troubleshooting sections).
- [x] M5.3 Admin manual: refund **Transfer reference** is required; proof is optional.
- [x] M5.4 Admin and homeowner manuals: an in-progress cancellation costs time worked **plus** the booking fee, capped at the estimate (Platform jobs).
- [x] M5.5 Admin manual: list the Cancellation settings fields, and note that Staff and Superadmins can edit them.
- [x] M5.6 Homeowner and admin manuals: correct the 24 h / 72 h reminder text to match R2.1 and R2.2.
  - Matches current code (2 h window, no 24 h / 72 h reminders). Revisit if R2.1 or R2.2 changes it.
- [x] M5.7 Replace the admin manual's "Notes on this manual" with the current status of Phases 0 and 3.

## Parked — PRD §8, not needed for the Direct payment trial
Revisit all of these **before ending the free period or switching to Platform mode**. Parking is a scope decision, not legal advice that they never apply.
- [~] K.1 FSPR registration. Parked: PRD §8 ties it to holding customer funds, and the trial holds none.
- [~] K.2 Approved dispute-resolution scheme. Parked: same reason.
- [~] K.3 AML/CFT assessment. Parked: same reason.
- [~] K.4 Trust-account separation. Parked: there are no customer funds to separate.
- [~] K.5 Per-country legal-entity review for white-label deployments. Parked: the trial is not a white-label deployment.

Still open from PRD §8: lawyer review of Terms and Privacy (O0.1), data retention (Phase 3) and the Project jobs legal review (O0.5).

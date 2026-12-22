"""Admin payouts and refunds — payout queue, held-from-batches note, bank check, processing, batches, refunds (plan 12 U6.4).

Actors: admin only (staff persona). The homeowner and tradie personas are used by API in the pre-roll and
post-asserts; no simulators run.

Pre-roll (real API routes only, no DB writes)
  - A Completed hourly job for the fabric tradie, built as `tradie_daily` does (v2 lifecycle, staff-verified
    receipt; tradie presence re-stamped right before the direct request). That leaves a `Pending` payout whose
    bank details are snapshotted at completion.
  - The tradie then changes their bank account number by `PUT /profile` (13b A7): the account check is cleared,
    so the payout row reads "Account name not checked: held from batches" (A11). The pre-roll asserts
    `bankAccountVerified == false` on the queue row before any scene runs.
  - Earnings (`/tradie/earnings`) are captured so the post-asserts can compare exact decimals.

Story (staff, web console)
  1. payout_queue: the payout row is found (paging forward like `processJobPayout`), amounts read `$x.xx`, the
     bank number is masked to its last four digits, and the held-from-batches note shows.
  2. application_link: the note links to the tradie's application; staff follow it.
  3. bank_check: on the application, staff confirm "Account name matches"; back on /payouts the note is gone.
  4. process_validation: "Mark as processed" stays disabled with an empty reference; then the payout is
     processed with a reference (shared `processJobPayout` scene).
  5. batches: /payouts/batches is visited; a batch is opened when one exists, otherwise the empty state is
     shown (batches come from the weekly Hangfire `PayoutBatchJob`, which no route triggers).
  6. refund_queue: /refunds shows the empty state on v2 stacks; if legacy rows exist, amounts are exact 2dp
     and "Process refund" stays disabled until a reference is entered.

The bank check is restored by the web scene in a `finally` (so a failed scene cannot leave the fabric tradie
held from batches), and again by the post-asserts, which also put the original account number back.

Post-asserts (API)
  - The payout left `/admin/payouts/pending`; processing it again is 404.
  - `/tradie/earnings`: `pendingNet` fell by exactly the payout net, and `processedNet` rose by exactly the net
    (same earnings week; across a week boundary it must at least cover the net). Decimal strings, 2dp.
  - Payout gross equals the job's `finalAmount`; commission is `round(labour x percent, 2)` (labour only, D5);
    net equals gross minus commission.
  - `payouts/{random}/process` is 404 with a reference and 400 with a blank one.
  - `refunds/{random}/process` (multipart) is 400 without a reference and 404 with one.
  - `payouts/batches/{random}` and `payouts/batches/{random}/complete` are 404.
  - The tradie's original account number is back and `bankAccountVerified` is true again.

Parked (T4.5), not worked around
  - Refund processing with proof: no v2 route creates a `Refund` row (legacy `FlowVersion < 2` only, and
    `ResolveDisputeAsync` rejects FullRefund/PartialRefund, R5). No rows are inserted by DB.
  - Batch completion with real members: batches come only from the Hangfire `PayoutBatchJob`.
"""
from __future__ import annotations

import time
import uuid
from decimal import ROUND_HALF_UP, Decimal

from e2e.flows import register
from e2e.flows.tradie_daily import _book_with_tradie, _complete_job
from e2e.lib.api import API, get, http, http_form, poll, post
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

RESTORE_NOTE = "e2e admin_payouts_refunds: restore the payout account check"
PAGE_SIZE = 100
MAX_PAGES = 20


def other_bank_number(current: str | None, stamp: int | None = None) -> str:
    """A valid NZ account number (XX-XXXX-XXXXXXX-XX) that differs from `current`."""
    stamp = int(time.time()) if stamp is None else stamp
    body = f"{stamp % 10_000_000:07d}"
    candidate = f"02-0500-{body}-00"
    if candidate == current:
        candidate = f"02-0500-{body}-01"
    return candidate


def money(value) -> Decimal | None:
    """A 2dp money string from /tradie/earnings ("12.50") -> Decimal; anything else -> None."""
    if not isinstance(value, str) or "." not in value or len(value.split(".")[1]) != 2:
        return None
    try:
        return Decimal(value)
    except ArithmeticError:
        return None


def expected_commission(labour: Decimal, percent: Decimal) -> Decimal:
    """Mirror of JobMoney.ComputeCommission (LabourOnly base, 2dp, midpoint away from zero)."""
    return (labour * percent / Decimal(100)).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)


def _find_payout(st: str, job_id: int) -> dict | None:
    """The pending-queue row for `job_id`, paging forward (the queue is oldest-first)."""
    for page in range(1, MAX_PAGES + 1):
        body = get(f"/admin/payouts/pending?page={page}&pageSize={PAGE_SIZE}", st) or {}
        items = body.get("items") or []
        for row in items:
            if int(row.get("jobId", -1)) == job_id:
                return row
        if page >= int(body.get("totalPages") or 1) or not items:
            return None
    return None


def _put_bank_number(tr: str, number: str) -> None:
    """Tradie edits their payout account. PUT /profile overwrites name and phone, so echo the current ones."""
    prof = get("/profile", tr) or {}
    body = {
        "firstName": prof.get("firstName"),
        "lastName": prof.get("lastName"),
        "phoneNumber": prof.get("phoneNumber"),
        "bankAccountNumber": number,
    }
    status, resp = http("PUT", f"{API}/profile", body, token=tr)
    need(status in (200, 204), f"PUT /profile with a new bank number should succeed, got {status}: {resp!r}")


def _restore_bank(tr: str, st: str, tradie_id: str, orig_number: str) -> None:
    """Put the original account number back (if changed), then restore the staff check. Raises on failure."""
    prof = get("/profile", tr) or {}
    if prof.get("bankAccountNumber") != orig_number:
        _put_bank_number(tr, orig_number)
    if (get("/profile", tr) or {}).get("bankAccountVerified") is not True:
        status, resp = http(
            "POST", f"{API}/admin/applications/{tradie_id}/bank-verification",
            {"verified": True, "note": RESTORE_NOTE}, token=st,
        )
        need(status == 204, f"could not restore the bank check for {tradie_id}: HTTP {status} {resp!r}")
    back = get("/profile", tr) or {}
    need(back.get("bankAccountNumber") == orig_number, "the tradie's original bank account number was not restored")
    need(back.get("bankAccountVerified") is True, f"bankAccountVerified was not restored: {back.get('bankAccountVerified')!r}")


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")

    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    orig_number = prof.get("bankAccountNumber")
    need(
        bool(orig_number),
        "manifest tradie has no bank account number: the held-from-batches note needs one (re-run the fabric)",
    )
    service_id = int(ctx.manifest.get("serviceId") or 1)

    job_id = _book_with_tradie(ho, tr, str(tradie_id), service_id, "payout")
    _complete_job(ho, tr, st, job_id)
    payout = poll(f"pending payout for job {job_id}", lambda: _find_payout(st, job_id), timeout=30)
    need(payout.get("status") == "Pending", f"payout for job {job_id} is {payout.get('status')!r}, expected Pending")
    need(payout.get("hasBankDetails") is True, f"payout for job {job_id} has no bank details: {payout!r}")

    job = get(f"/jobs/{job_id}", ho) or {}
    earnings = get("/tradie/earnings", tr) or {}
    for field in ("processedNet", "pendingNet"):
        need(money(earnings.get(field)) is not None, f"/tradie/earnings {field} is not a 2dp decimal string: {earnings!r}")

    # 13b A7: a changed number clears the staff check, so the payout is held from batches (A11).
    try:
        _put_bank_number(tr, other_bank_number(orig_number))
        held = poll(
            "queue row shows the account check cleared",
            lambda: (lambda r: r if r and r.get("bankAccountVerified") is False else None)(_find_payout(st, job_id)),
            timeout=15,
        )
        need((get("/profile", tr) or {}).get("bankAccountVerified") is False, "a changed bank number did not clear the check")
    except Exception:
        _restore_bank(tr, st, str(tradie_id), orig_number)  # pre-roll failures skip post-asserts: undo here
        raise

    batches = get("/admin/payouts/batches?page=1&pageSize=1", st) or {}
    first_batch = (batches.get("items") or [{}])[0].get("id") or ""
    refunds = get(f"/admin/refunds/pending?page=1&pageSize={PAGE_SIZE}", st) or {}

    return {
        "job_id": str(job_id),
        "job_ref": str(held.get("jobReferenceCode") or ""),
        "job_title": str(held.get("jobTitle") or ""),
        "tradie_id": str(tradie_id),
        "payout_id": str(held["id"]),
        "gross": str(held["grossAmount"]),
        "commission": str(held["commissionAmount"]),
        "commission_percent": str(held["commissionPercent"]),
        "net": str(held["netAmount"]),
        "last4": str(held.get("bankAccountLast4") or ""),
        "final_amount": str(job.get("finalAmount")),
        "labour_amount": str(job.get("labourAmount") if job.get("labourAmount") is not None else job.get("finalAmount")),
        "orig_bank_number": str(orig_number),
        "earn_period": str(earnings.get("periodStartUtc")),
        "earn_processed": str(earnings["processedNet"]),
        "earn_pending": str(earnings["pendingNet"]),
        "batch_id": str(first_batch),
        "refund_rows": str(int(refunds.get("totalCount") or len(refunds.get("items") or []))),
    }


def _assert_money(d: dict) -> None:
    gross, commission, net = Decimal(d["gross"]), Decimal(d["commission"]), Decimal(d["net"])
    need(d["final_amount"] not in ("", "None"), f"job has no finalAmount: {d['final_amount']!r}")
    need(gross == Decimal(d["final_amount"]), f"payout gross {gross} != job finalAmount {d['final_amount']}")
    want = expected_commission(Decimal(d["labour_amount"]), Decimal(d["commission_percent"]))
    need(commission == want, f"commission {commission} != {want} ({d['commission_percent']}% of labour {d['labour_amount']})")
    need(net == gross - commission, f"net {net} != gross {gross} - commission {commission}")


def _assert_earnings(tr: str, d: dict) -> None:
    net = Decimal(d["net"])
    after = get("/tradie/earnings", tr) or {}
    pending, processed = money(after.get("pendingNet")), money(after.get("processedNet"))
    need(pending is not None and processed is not None, f"/tradie/earnings is not 2dp decimal strings: {after!r}")
    need(
        Decimal(d["earn_pending"]) - pending == net,
        f"pendingNet fell from {d['earn_pending']} to {pending}, expected a drop of exactly {net}",
    )
    if str(after.get("periodStartUtc")) == d["earn_period"]:
        need(
            processed - Decimal(d["earn_processed"]) == net,
            f"processedNet rose from {d['earn_processed']} to {processed}, expected exactly +{net}",
        )
    else:  # the earnings week rolled over mid-run: the new week holds at least this payout
        need(processed >= net, f"processedNet {processed} does not cover the payout net {net} after the week rolled over")


def _assert_contracts(st: str, d: dict) -> None:
    rand = str(uuid.uuid4())
    checks = [
        ("payout process, unknown id", http("POST", f"{API}/admin/payouts/{rand}/process", {"transferReference": "E2E-404"}, token=st), 404),
        ("payout process, blank reference", http("POST", f"{API}/admin/payouts/{rand}/process", {"transferReference": "  "}, token=st), 400),
        ("payout process, already processed", http("POST", f"{API}/admin/payouts/{d['payout_id']}/process", {"transferReference": "E2E-AGAIN"}, token=st), 404),
        ("refund process, no reference", http_form("POST", f"{API}/admin/refunds/{rand}/process", {"FinalAmount": "0.00"}, token=st), 400),
        ("refund process, unknown id", http_form("POST", f"{API}/admin/refunds/{rand}/process", {"FinalAmount": "0.00", "TransferReference": "E2E-404"}, token=st), 404),
        ("batch detail, unknown id", http("GET", f"{API}/admin/payouts/batches/{rand}", token=st), 404),
        ("batch complete, unknown id", http("POST", f"{API}/admin/payouts/batches/{rand}/complete", token=st), 404),
    ]
    for what, (status, body), want in checks:
        need(status == want, f"{what}: expected HTTP {want}, got {status} {str(body)[:160]}")


def _assert_refund_rows(st: str) -> None:
    """Legacy refund rows (if any) carry exact 2dp amounts."""
    body = get(f"/admin/refunds/pending?page=1&pageSize={PAGE_SIZE}", st) or {}
    for row in body.get("items") or []:
        amount = dec(row.get("suggestedAmount"))
        need(amount is not None, f"refund {row.get('id')} suggestedAmount is not a number: {row.get('suggestedAmount')!r}")
        need(amount == amount.quantize(Decimal("0.01")), f"refund {row.get('id')} suggestedAmount {amount} is not exact 2dp")


def _post_asserts(ctx: FlowContext) -> None:
    tr = ctx.token("tradie")
    st = ctx.token("staff")
    d = ctx.data
    try:
        need(_find_payout(st, int(d["job_id"])) is None, f"payout for job {d['job_id']} is still in /admin/payouts/pending")
        _assert_earnings(tr, d)
        _assert_money(d)
        _assert_contracts(st, d)
        _assert_refund_rows(st)
        if d.get("refund_rows") in ("", "0"):
            ctx.show.add_note("admin", "refund queue empty: no v2 route creates a Refund row (R5), processing parked")
        if not d.get("batch_id"):
            ctx.show.add_note("admin", "no payout batches: they come only from the Hangfire PayoutBatchJob")
    finally:
        # The fabric tradie must not stay held from batches, whatever failed above.
        _restore_bank(tr, st, d["tradie_id"], d["orig_bank_number"])


FLOW = register(
    Flow(
        id="admin_payouts_refunds",
        title="Admin — payout queue, held-from-batches bank check, processing, batches, refunds",
        actors=("admin",),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "payout_queue",
            "application_link",
            "bank_check",
            "process_validation",
            "batches",
            "refund_queue",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job_id": "admin_payouts_refunds_completed"},
    )
)

"""Payment receipt reject and resubmit flow (plan 12 U4.6).

Actors: homeowner + admin.
Pre-roll brings a v2 hourly job to PaymentReview with a first uploaded receipt.
Admin rejects the receipt -> AwaitingPayment -> homeowner sees rejection and
resubmits -> admin verifies -> Completed.
"""
from __future__ import annotations

import time

from e2e.flows import register
from e2e.lib.api import get, poll, post, status_of, upload_receipt
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")
    post("/profile/availability", tr, {"available": True})
    tr_id = (get("/profile", tr) or {}).get("id")
    need(bool(tr_id), "manifest tradie profile has no id")

    job = post(
        "/jobs",
        ho,
        {
            "title": f"ReceiptReject — {int(time.time() * 1000)}",
            "description": "Receipt rejection and resubmission flow.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    job_id = int(job["id"])
    offer = post(f"/jobs/{job_id}/request", ho, {"tradieId": tr_id}) or {}
    post(f"/jobs/{job_id}/offers/{offer['id']}/respond", tr, {"response": "Accepted"})
    poll("job Booked", lambda: status_of(job_id, ho) == "Booked")

    post(f"/jobs/{job_id}/check-in", tr)
    poll("job InProgress", lambda: status_of(job_id, ho) == "InProgress")
    post(f"/jobs/{job_id}/check-out", tr, {"finalHours": 2})
    poll("job AwaitingConfirmation", lambda: status_of(job_id, ho) == "AwaitingConfirmation")
    post(f"/jobs/{job_id}/approve", ho)
    poll("job AwaitingPayment", lambda: status_of(job_id, ho) == "AwaitingPayment")

    pay = get(f"/jobs/{job_id}/payment", ho) or {}
    pay_id = pay.get("paymentId")
    need(pay_id is not None, f"missing paymentId: {pay!r}")

    upload_receipt(job_id, ho)
    poll("job PaymentReview", lambda: status_of(job_id, ho) == "PaymentReview")

    # Verify admin notification was created for the uploaded receipt.
    notifs = get("/admin/notifications?limit=20", st) or {}
    items = notifs.get("items") or []
    need(
        any(
            i.get("type") == "receipt_awaiting_verification"
            and i.get("entityType") == "payment"
            and str(i.get("entityId")) == str(pay_id)
            for i in items
        ),
        f"expected receipt_awaiting_verification notification for payment {pay_id}: {items[:5]!r}",
    )

    return {"job": str(job_id), "payment_id": str(pay_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    orig_pay_id = int(ctx.data["payment_id"])
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    need(status_of(job_id, ho) == "Completed", f"expected Completed, got {status_of(job_id, ho)!r}")
    pay = get(f"/jobs/{job_id}/payment", ho) or {}
    need(pay.get("paymentId") == orig_pay_id, f"payment row not reused: {pay.get('paymentId')} != {orig_pay_id}")
    need(pay.get("status") == "Verified", f"payment status {pay.get('status')!r} != 'Verified'")
    need(int(pay.get("reUploadCount") or 0) >= 1, f"reUploadCount not incremented: {pay!r}")

    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    seen = [h.get("toStatus") for h in sorted(admin_job.get("statusHistory") or [], key=lambda h: h.get("changedAtUtc") or "")]
    for expected in ("PaymentReview", "AwaitingPayment", "PaymentReview", "Completed"):
        need(expected in seen, f"statusHistory {seen!r} missing {expected!r}")


FLOW = register(
    Flow(
        id="payment_receipt_resubmit",
        native_gaps=(
            "Receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        title="Payment — receipt rejected, homeowner resubmits, admin verifies",
        actors=("homeowner", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("admin_reject_receipt", "homeowner_resubmit_receipt", "admin_verify_receipt"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "payment_receipt_resubmit"},
    )
)

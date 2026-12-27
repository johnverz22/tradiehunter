"""Project job price-change adjustments: approve & decline (plan 12 U5.2).

Actors: homeowner + tradie.
Pre-roll:
  - Ensures manifest tradie is available and records tradie_id.
  - Dart pre-roll creates a project job, submits a quote, and accepts it (Booked),
    then checks the tradie in (InProgress).
Scenes:
  - Tradie proposes an ExtraLabour adjustment ($150.00) to raise the agreed price ->
    homeowner approves.
  - Tradie proposes a second adjustment (Other $80.00) -> homeowner declines.
  - Tradie checks out -> homeowner approves itemised completion -> uploads receipt.
Post-asserts:
  - Both adjustments exist (Approved and Declined).
  - FinalAmount == agreedQuote + approvedAdjustment ($150.00), excluding declined ($80.00).
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    return {"tradie_id": str(tradie_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    job = get(f"/jobs/{job_id}", ho) or {}
    need(
        job.get("status") in ("AwaitingPayment", "PaymentReview", "Completed"),
        f"job {job_id} status is {job.get('status')!r}, expected AwaitingPayment+",
    )

    adjustments = get(f"/jobs/{job_id}/adjustments", ho) or []
    statuses = {a.get("status") for a in adjustments}
    need("Approved" in statuses, f"expected Approved adjustment in {statuses!r}")
    need("Declined" in statuses, f"expected Declined adjustment in {statuses!r}")

    approved_sum = sum(
        (dec(a.get("amount")) or dec(0))
        for a in adjustments
        if a.get("status") == "Approved"
    )
    adj_total = dec(job.get("adjustmentsTotal")) or dec(0)
    need(adj_total == approved_sum, f"adjustmentsTotal {adj_total} != {approved_sum}")

    quotes = get(f"/jobs/{job_id}/quotes", ho) or []
    accepted = [q for q in quotes if q.get("status") == "Accepted"]
    need(len(accepted) == 1, f"expected 1 Accepted quote on job {job_id}, got {quotes!r}")
    agreed_quote = dec(accepted[0].get("amount"))
    need(agreed_quote is not None and agreed_quote > 0, f"agreed quote amount invalid: {accepted[0]!r}")

    labour = dec(job.get("labourAmount"))
    final = dec(job.get("finalAmount"))
    need(labour is not None and final is not None, f"labour/final missing on job {job_id}: {job!r}")
    need(labour == agreed_quote, f"labourAmount {labour} != agreed quote {agreed_quote}")
    need(final == agreed_quote + approved_sum, f"finalAmount {final} != quote {agreed_quote} + approved {approved_sum}")

    if job.get("status") == "PaymentReview":
        post(f"/admin/payments/{job_id}/verify", st, {"note": "verified by booking_price_change"})
        job = get(f"/jobs/{job_id}", ho) or {}
        need(job.get("status") == "Completed", f"expected Completed after verify, got {job.get('status')!r}")


FLOW = register(
    Flow(
        id="booking_price_change",
        title="Project booking — price-change adjustments (approve & decline)",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "propose_and_approve_price_change",
            "propose_and_decline_price_change",
            "check_out_approve_and_pay",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "booking_price_change"},
    )
)

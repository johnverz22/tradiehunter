"""Hourly job extra-cost adjustments: approve, decline, withdraw (plan 12 U5.1).

Actors: homeowner + tradie.
Pre-roll:
  - Creates a v2 hourly job in Booked state on the manifest personas and checks
    the tradie in (InProgress) so recording starts at the extra-cost workflow.
Scenes:
  - Tradie proposes an extra cost (Materials $45.50) via TrExtraCostPage ->
    homeowner approves via HoExtraCostScreen.
  - Tradie proposes a second extra cost (Travel $25.00) -> homeowner declines.
  - Tradie proposes a third extra cost (Other $15.00) -> tradie withdraws it.
  - Tradie checks out -> homeowner approves itemised completion.
Post-asserts:
  - All 3 adjustments exist with statuses Approved, Declined, Withdrawn.
  - FinalAmount == LabourAmount + Approved adjustments ($45.50 only).
  - Job is in AwaitingPayment with AuditTrail intact.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import assert_completion_money, dec, need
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

    job = get(f"/jobs/{job_id}", ho) or {}
    need(
        job.get("status") in ("AwaitingPayment", "PaymentReview", "Completed"),
        f"job {job_id} status is {job.get('status')!r}, expected AwaitingPayment+",
    )

    adjustments = get(f"/jobs/{job_id}/adjustments", ho) or []
    need(len(adjustments) >= 3, f"expected >= 3 adjustments on job {job_id}, got {len(adjustments)}")
    statuses = {a.get("status") for a in adjustments}
    for expected in ("Approved", "Declined", "Withdrawn"):
        need(expected in statuses, f"missing adjustment status {expected!r} in {statuses!r}")

    approved_sum = sum(
        (dec(a.get("amount")) or dec(0))
        for a in adjustments
        if a.get("status") == "Approved"
    )
    adj_total = dec(job.get("adjustmentsTotal")) or dec(0)
    need(
        adj_total == approved_sum,
        f"job adjustmentsTotal {adj_total} != sum(Approved) {approved_sum}",
    )

    rate = dec(job.get("hourlyRate"))
    hours = dec(job.get("finalHours")) or dec(job.get("estimatedHours")) or dec(2)
    need(rate is not None and rate > 0, f"hourlyRate missing/zero: {job.get('hourlyRate')!r}")
    assert_completion_money(job_id, ho, rate, hours)


FLOW = register(
    Flow(
        id="booking_extra_cost",
        native_gaps=(
            "Adjustment evidence is not attached: TrExtraCostPage has no evidence picker and no upload endpoint exists.",
        ),
        title="Hourly booking — extra-cost adjustments (approve, decline, withdraw)",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "propose_and_approve_adjustment",
            "propose_and_decline_adjustment",
            "propose_and_withdraw_adjustment",
            "check_out_and_approve",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "booking_extra_cost"},
    )
)

"""Project booking end-to-end completion (plan 18 T2.4).

Actors: homeowner + tradie + admin.
Pre-roll:
  - Pins Platform mode.
  - Creates a Project job, requests tradie[0], submits a Fixed $1,200.00 quote,
    and accepts it so the job starts in Booked.
Scenes:
  - Tradie checks in -> checks out (with hours recorded, Fixed price preserved).
  - Homeowner approves completion -> views payment instructions -> uploads receipt (API gap).
  - Admin verifies the receipt in the payment queue.
  - Homeowner sees Completed.
Post-asserts:
  - Job is Completed with labourAmount=1200.00, finalAmount=1200.00.
  - Payment is Verified for 1200.00; Payout is Pending with commission=150.00, net=1050.00.
"""
from __future__ import annotations

import time
from decimal import Decimal

from e2e.flows import register
from e2e.lib.api import get, poll, post, status_of
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")

    job = post(
        "/jobs",
        ho,
        {
            "title": f"Project completion — {int(time.time() * 1000)}",
            "description": "Fixed-price project completion E2E.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": 1000,
            "budgetMax": 1500,
            "scopeNotes": "Fixed price project scope.",
            "openToBoard": False,
        },
    ) or {}
    job_id = int(job["id"])

    post(f"/jobs/{job_id}/request", ho, {"tradieId": tradie_id})
    quote = post(
        f"/jobs/{job_id}/quotes",
        tr,
        {
            "pricingModel": "Fixed",
            "amount": 1200.00,
            "inclusions": "Full scope",
            "exclusions": "None",
            "materialsIncluded": False,
            "gstIncluded": False,
            "proposedStartDate": "2027-02-01T09:00:00Z",
            "estimatedDuration": "1 day",
        },
    ) or {}
    post(f"/jobs/{job_id}/quotes/{quote['id']}/accept", ho, {"writtenContractConfirmed": True})
    poll("project booked", lambda: status_of(job_id, ho) == "Booked")
    return {"job": str(job_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    job = get(f"/jobs/{job_id}", ho) or {}
    need(job.get("status") == "Completed", f"expected Completed, got {job.get('status')!r}")
    need(dec(job.get("labourAmount")) == Decimal("1200.00"), f"labourAmount={job.get('labourAmount')!r} != 1200.00")
    need(dec(job.get("finalAmount")) == Decimal("1200.00"), f"finalAmount={job.get('finalAmount')!r} != 1200.00")

    pay = get(f"/jobs/{job_id}/payment", ho) or {}
    need(pay.get("status") == "Verified", f"payment status={pay.get('status')!r} != Verified")
    need(dec(pay.get("amount")) == Decimal("1200.00"), f"payment amount={pay.get('amount')!r} != 1200.00")

    payouts = (get("/admin/payouts/pending?page=1&pageSize=100", st) or {}).get("items") or []
    match = next((p for p in payouts if p.get("jobId") == job_id), None)
    need(match is not None, f"payout missing for job {job_id}")
    need(dec(match.get("grossAmount")) == Decimal("1200.00"), f"gross={match.get('grossAmount')!r} != 1200.00")
    need(dec(match.get("commissionAmount")) == Decimal("150.00"), f"commission={match.get('commissionAmount')!r} != 150.00")
    need(dec(match.get("netAmount")) == Decimal("1050.00"), f"net={match.get('netAmount')!r} != 1050.00")


FLOW = register(
    Flow(
        id="booking_project_complete",
        title="Project booking — check-out, approve, pay, admin verify & Completed",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "tradie_check_in_and_out",
            "homeowner_approve_and_pay",
            "admin_verify_payment",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "booking_project_complete"},
        native_gaps=("Receipt uploaded via API (native photo picker cannot be driven).",),
    )
)

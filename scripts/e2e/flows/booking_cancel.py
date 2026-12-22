"""Cancellation flow across states and both sides (plan 12 U4.5).

Actors: homeowner + tradie.
Pre-roll creates:
  1. job_tr_booked: Booked with tradie 1 (tradie cancels -> reverts to Requested).
  2. job_ho_booked: Booked with tradie 2 (homeowner dismisses cancel, then cancels -> Cancelled).
  3. job_in_progress: InProgress with tradie 1 (homeowner cancels -> Cancelled).
"""
from __future__ import annotations

import time

from e2e.flows import register
from e2e.lib.api import expect_http_error, get, poll, post, status_of
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _create_and_book(ho: str, tr: str, tr_id: str, prefix: str) -> int:
    job = post(
        "/jobs",
        ho,
        {
            "title": f"{prefix} — {int(time.time() * 1000)}",
            "description": "Cancellation flow test job.",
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
    poll(f"{prefix} Booked", lambda: status_of(job_id, ho) == "Booked")
    return job_id


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    ho = ctx.token("homeowner")
    tr1 = ctx.token("tradie", 0)
    tr2 = ctx.token("tradie", 1)
    post("/profile/availability", tr1, {"available": True})
    post("/profile/availability", tr2, {"available": True})

    id1 = (get("/profile", tr1) or {}).get("id")
    id2 = (get("/profile", tr2) or {}).get("id")
    need(bool(id1) and bool(id2) and id1 != id2, "need 2 distinct tradie ids")

    job_tr_booked = _create_and_book(ho, tr1, id1, "CancelTrBooked")
    job_ho_booked = _create_and_book(ho, tr2, id2, "CancelHoBooked")
    job_in_progress = _create_and_book(ho, tr1, id1, "CancelInProgress")
    post(f"/jobs/{job_in_progress}/check-in", tr1)
    poll("CancelInProgress InProgress", lambda: status_of(job_in_progress, ho) == "InProgress")

    return {
        "job": str(job_ho_booked),
        "job_tr_booked": str(job_tr_booked),
        "job_ho_booked": str(job_ho_booked),
        "job_in_progress": str(job_in_progress),
        "tradie2_id": str(id2),
    }


def _post_asserts(ctx: FlowContext) -> None:
    ho = ctx.token("homeowner")
    job_tr_booked = int(ctx.data["job_tr_booked"])
    job_ho_booked = int(ctx.data["job_ho_booked"])
    job_in_progress = int(ctx.data["job_in_progress"])
    tradie2_id = ctx.data["tradie2_id"]

    j_tr = get(f"/jobs/{job_tr_booked}", ho) or {}
    need(j_tr.get("status") == "Requested", f"expected Requested after tradie cancel, got {j_tr.get('status')!r}")
    need(j_tr.get("matchedTradieId") is None, f"matchedTradieId not cleared on tradie cancel: {j_tr.get('matchedTradieId')!r}")

    need(status_of(job_ho_booked, ho) == "Cancelled", f"job_ho_booked is {status_of(job_ho_booked, ho)!r}, expected Cancelled")
    need(status_of(job_in_progress, ho) == "Cancelled", f"job_in_progress is {status_of(job_in_progress, ho)!r}, expected Cancelled")

    expect_http_error(
        "cannot review Cancelled job",
        lambda: post(f"/jobs/{job_ho_booked}/reviews", ho, {"revieweeId": tradie2_id, "rating": 5, "comment": "nope"}),
    )


FLOW = register(
    Flow(
        id="booking_cancel",
        title="Cancellation — tradie Booked, homeowner Booked & InProgress",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=2, staff=1),
        scenes=("tradie_cancel_booked", "homeowner_dismiss_then_cancel_booked", "homeowner_cancel_inprogress"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job_ho_booked": "booking_cancel"},
    )
)

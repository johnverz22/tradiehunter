"""Hourly booking via direct tradie request (plan 12 U3.1).

Actors: homeowner + tradie (no admin UI; staff token used only in post_asserts).
Pre-roll creates a Requested hourly job and ensures the manifest tradie is available/online.
Homeowner opens the tradie's profile, sends a direct request, watches the countdown;
tradie receives the offer with live countdown and accepts; homeowner sees Booked.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import assert_booked, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")

    # Stamp availability + LastSeenAtUtc (13b U0.5 presence check).
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")

    service_id = int(ctx.manifest.get("serviceId") or 1)
    job = post(
        "/jobs",
        ho,
        {
            "title": "Leaking kitchen tap — direct request",
            "description": "Tap drips constantly and the washer looks worn out.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": service_id,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    job_id = job.get("id")
    need(job_id is not None, f"POST /jobs returned no id: {job!r}")
    return {"job": str(job_id), "tradie_id": str(tradie_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tradie_id = ctx.data["tradie_id"]
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    assert_booked(job_id, ho, tradie_id, flow=2)

    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    # Job creation stamps Status=Requested directly (JobService.CreateJobAsync)
    # without a history row, so history records only the accept transition
    # Requested -> Booked.
    transitions = [
        (h.get("fromStatus"), h.get("toStatus"))
        for h in admin_job.get("statusHistory") or []
    ]
    need(
        ("Requested", "Booked") in transitions,
        f"statusHistory {transitions!r} has no Requested -> Booked transition",
    )

    offers = admin_job.get("offers") or []
    accepted = [
        o for o in offers
        if o.get("tradieId") == tradie_id and o.get("response") == "Accepted"
    ]
    need(
        bool(accepted),
        f"expected an Accepted offer for tradie {tradie_id!r} in admin job {job_id}, got {offers!r}",
    )


FLOW = register(
    Flow(
        id="booking_hourly_direct",
        title="Hourly booking — direct tradie request",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("direct_request", "countdown", "accept_offer", "view_booked"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "booking_hourly_direct"},
    )
)

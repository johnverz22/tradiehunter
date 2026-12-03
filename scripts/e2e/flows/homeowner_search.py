"""Homeowner discovery: categories -> find tradie -> public profile -> direct request (plan 12 U5.3).

Actors: homeowner + tradie.
Pre-roll:
  - Ensures manifest tradie is available and records tradie_id.
Scenes:
  - Homeowner opens /categories, then /find-tradie, picks a service and searches
    an address (LINZ lookup; documented fallback to /tradie/:id if LINZ_API_KEY
    is unset), opens the tradie's public profile, and sends a direct request.
  - Tradie accepts the offer -> job becomes Booked.
Post-asserts:
  - Job is Booked with matchedTradieId == tradie_id and flowVersion == 2.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import assert_booked, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    return {"tradie_id": str(tradie_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tradie_id = ctx.data["tradie_id"]
    ho = ctx.token("homeowner")

    assert_booked(job_id, ho, tradie_id, flow=2)


FLOW = register(
    Flow(
        id="homeowner_search",
        uses_linz=True,
        title="Homeowner search — categories, find tradie, public profile & direct request",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "browse_categories_and_search",
            "open_tradie_profile_and_request",
            "tradie_accept_offer",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "homeowner_search"},
    )
)

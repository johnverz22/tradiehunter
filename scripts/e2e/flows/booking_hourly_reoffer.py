"""Hourly booking — tradie 1 declines, job stays Requested, re-offered to tradie 2 (plan 12 U4.2).

Actors: homeowner + tradie (tradie simulator signs in as tradie 1 to decline,
then signs in as tradie 2 to accept).
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import assert_booked, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr1 = ctx.token("tradie", 0)
    tr2 = ctx.token("tradie", 1)

    post("/profile/availability", tr1, {"available": True})
    post("/profile/availability", tr2, {"available": True})

    p1 = get("/profile", tr1) or {}
    p2 = get("/profile", tr2) or {}
    id1, id2 = p1.get("id"), p2.get("id")
    need(bool(id1) and bool(id2) and id1 != id2, f"need 2 distinct tradie ids: {id1!r}, {id2!r}")

    service_id = int(ctx.manifest.get("serviceId") or 1)
    job = post(
        "/jobs",
        ho,
        {
            "title": "Hourly re-offer — leaking tap",
            "description": "First tradie declines, second tradie accepts.",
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
    job_id = int(job_id)

    offer1 = post(f"/jobs/{job_id}/request", ho, {"tradieId": id1}) or {}
    offer1_id = offer1.get("id")
    need(offer1_id is not None, f"POST /jobs/{job_id}/request returned no offer id: {offer1!r}")

    tr2_persona = ctx.persona("tradie", 1)
    return {
        "job": str(job_id),
        "tradie1_id": str(id1),
        "tradie2_id": str(id2),
        "tradie2_email": tr2_persona["email"],
        "tradie2_password": tr2_persona["password"],
        "offer1_id": str(offer1_id),
    }


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tr1_id = ctx.data["tradie1_id"]
    tr2_id = ctx.data["tradie2_id"]
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    assert_booked(job_id, ho, tr2_id, flow=2)

    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    offers = admin_job.get("offers") or []
    declined = [o for o in offers if o.get("tradieId") == tr1_id and o.get("response") == "Declined"]
    accepted = [o for o in offers if o.get("tradieId") == tr2_id and o.get("response") == "Accepted"]
    need(bool(declined), f"expected Declined offer for tradie 1 ({tr1_id!r}): {offers!r}")
    need(bool(accepted), f"expected Accepted offer for tradie 2 ({tr2_id!r}): {offers!r}")


FLOW = register(
    Flow(
        id="booking_hourly_reoffer",
        title="Hourly booking — decline and re-offer to second tradie",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=2, staff=1),
        scenes=("tradie1_decline", "homeowner_reoffer", "tradie2_accept", "view_booked"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "booking_hourly_reoffer"},
    )
)

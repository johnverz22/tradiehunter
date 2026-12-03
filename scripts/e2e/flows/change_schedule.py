"""Change schedule: propose & confirm from chat sheet, view tradie schedule (plan 12 U5.4).

Actors: homeowner + tradie.
Pre-roll:
  - Ensures manifest tradie is available and records tradie_id.
  - Dart pre-roll creates a Booked v2 job via real API routes.
Scenes:
  - Homeowner opens /chat/:jobId, opens ThScheduleSheet, picks tomorrow + Afternoon,
    and taps "Propose Schedule".
  - Tradie opens /chat/:jobId, opens ThScheduleSheet, and taps "Confirm Schedule".
  - Tradie opens /tradie/schedule to view weekly availability & schedule.
Post-asserts:
  - GET /jobs/{id}/schedule has scheduleStatus == "Confirmed" and
    scheduledTimeSlot == "Afternoon".
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import need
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
    ho = ctx.token("homeowner")

    job = get(f"/jobs/{job_id}", ho) or {}
    need(job.get("status") == "Booked", f"job {job_id} status is {job.get('status')!r}, expected Booked")

    sched = get(f"/jobs/{job_id}/schedule", ho) or {}
    need(
        sched.get("scheduleStatus") == "Confirmed",
        f"scheduleStatus is {sched.get('scheduleStatus')!r}, expected 'Confirmed': {sched!r}",
    )
    need(
        sched.get("scheduledTimeSlot") == "Afternoon",
        f"scheduledTimeSlot is {sched.get('scheduledTimeSlot')!r}, expected 'Afternoon'",
    )
    need(bool(sched.get("scheduledStart")), f"scheduledStart missing: {sched!r}")


FLOW = register(
    Flow(
        id="change_schedule",
        title="Schedule — propose and confirm from chat, tradie schedule view",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "homeowner_propose_schedule",
            "tradie_confirm_schedule",
            "tradie_view_schedule",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "change_schedule"},
    )
)

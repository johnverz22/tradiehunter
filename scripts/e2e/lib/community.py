"""Shared setup for the P14 community-verification flows (tasks X8.2)."""
from __future__ import annotations

import json

from . import api
from .asserts import need
from .flow import FlowContext
from .settings import pin_platform, pin_staff_verification, restore_mode, restore_staff_verification

_KEY = "_saved_verification_settings"
ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def switch_staff_review_off(ctx: FlowContext) -> None:
    original = pin_staff_verification(False)
    need(original is not None, "could not switch staff verification off")
    ctx.data.setdefault(_KEY, json.dumps(original))


def restore(ctx: FlowContext) -> None:
    """Flow cleanup: payment mode and the staff-verification switch. Safe to run twice."""
    raw = ctx.data.pop(_KEY, None)
    if raw:
        restore_staff_verification(json.loads(raw))
    restore_mode(ctx)


def book_licensed_job(ctx: FlowContext, title: str) -> dict[str, str]:
    """Book the manifest tradie on a licensed v2 job while staff review is off."""
    pin_platform(ctx)
    switch_staff_review_off(ctx)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    api.post("/profile/availability", tr, {"available": True})
    tradie_id = (api.get("/profile", tr) or {}).get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")

    job = api.post("/jobs", ho, {
        "title": title,
        "description": "Pipe under the sink needs repair.",
        "urgency": "Medium",
        "latitude": -36.8485,
        "longitude": 174.7633,
        "address": ADDRESS,
        "serviceId": int(ctx.manifest.get("serviceId") or 1),
        "timingPreference": "Flexible",
        "estimatedHours": 2,
    }) or {}
    need(job.get("id") is not None, f"POST /jobs returned no id: {job!r}")
    job_id = int(job["id"])
    offer = api.post(f"/jobs/{job_id}/request", ho, {"tradieId": tradie_id}) or {}
    need(offer.get("id") is not None, f"request returned no offer id: {offer!r}")
    api.post(f"/jobs/{job_id}/offers/{offer['id']}/respond", tr, {"response": "Accepted"})
    api.poll("job Booked", lambda: api.status_of(job_id, ho) == "Booked")

    check = api.get(f"/jobs/{job_id}/credential-check", ho) or {}
    need(
        check.get("requiresLicence") is True and check.get("licence"),
        f"this flow needs a licensed service and a tradie licence on file, got {check!r}",
    )
    return {"job": str(job_id), "tradie_id": str(tradie_id)}

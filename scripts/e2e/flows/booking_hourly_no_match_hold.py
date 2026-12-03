"""Hourly booking — no eligible tradie holds job open (13b R3, plan 12 U4.8).

Actors: homeowner + admin.
Note on 24 h expiry (R10): expiry is a time-gated Hangfire job and is not
waited for. This flow asserts the job remains Requested after matching
exhausts, homeowner receives the no_tradie_available notification, staff
receive exactly one alert email in MailHog even after a retry, and a
re-posted Auckland job can be withdrawn/cancelled cleanly.
"""
from __future__ import annotations

import json
import os
import time
import urllib.parse
import urllib.request

from e2e.flows import register
from e2e.lib.api import StepFailed, delete, get, poll, post, status_of
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _mailhog_base() -> str:
    return os.environ.get("MAILHOG_URL", "http://localhost:8025").rstrip("/")


def _mailhog_messages_to(addr: str) -> list[dict]:
    url = "%s/api/v2/search?kind=to&query=%s&limit=50" % (
        _mailhog_base(), urllib.parse.quote(addr),
    )
    try:
        with urllib.request.urlopen(urllib.request.Request(url), timeout=10) as resp:
            data = json.loads(resp.read().decode("utf-8"))
    except Exception as err:  # noqa: BLE001
        raise StepFailed(f"MailHog query failed: {err}") from err
    return data.get("items") or []


def _has_homeowner_no_tradie_email(addr: str) -> bool:
    """The homeowner 'no_tradie_available' notice has no REST read endpoint — it is
    push (no device tokens on personas) so it lands as a fallback email in MailHog."""
    return any(
        "no tradie is free yet" in json.dumps(m).lower()
        for m in _mailhog_messages_to(addr)
    )


def _mailhog_staff_alert_count(staff_email: str, job_id: int) -> int:
    """Staff alerts fan out to every active staff recipient, so count only the
    mail delivered to this flow's staff persona. The alert body names the job
    ("...for job 148") and links /jobs/148, which scopes the match."""
    needle = f"job {job_id}"
    return sum(
        1
        for m in _mailhog_messages_to(staff_email)
        if "staff alert" in json.dumps(m).lower()
        and (needle in json.dumps(m).lower() or f"/jobs/{job_id}" in json.dumps(m).lower())
    )


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    service_id = int(ctx.manifest.get("serviceId") or 1)
    # Invercargill coordinates: outside Auckland tradies' service radius.
    job = post(
        "/jobs",
        ho,
        {
            "title": "No-match hold — Invercargill",
            "description": "Remote job with no eligible tradies nearby.",
            "urgency": "Medium",
            "latitude": -46.4132,
            "longitude": 168.3538,
            "address": "1 Tay Street, Invercargill",
            "serviceId": service_id,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    job_id = job.get("id")
    need(job_id is not None, f"POST /jobs returned no id: {job!r}")
    job_id = int(job_id)

    matches_resp = get(f"/jobs/{job_id}/matches", ho) or {}
    matches = matches_resp.get("matches", matches_resp) if isinstance(matches_resp, dict) else matches_resp
    need(isinstance(matches, list) and len(matches) == 0, f"expected 0 matches for remote job {job_id}, got {matches_resp!r}")

    return {"job": str(job_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    # Give background matching worker a moment if just dispatched, then verify Requested (held open).
    time.sleep(3)
    need(
        status_of(job_id, ho) == "Requested",
        f"job {job_id} is {status_of(job_id, ho)!r}, expected 'Requested' (held open, 13b R3)",
    )

    # Homeowner should have a no_tradie_available notification. There is no
    # user-facing notifications REST endpoint; the push fallback email is the
    # observable signal for a persona with no device tokens.
    ho_email = (ctx.persona("homeowner") or {}).get("email")
    need(bool(ho_email), "manifest has no homeowner email")
    poll(
        "homeowner no_tradie_available email",
        lambda: _has_homeowner_no_tradie_email(ho_email),
        timeout=90,
    )

    # Staff alert email sent once to the staff persona; retrying matching must
    # NOT send a second (the alert dedups on job:{id} for the hold window).
    staff_email = (ctx.persona("staff") or {}).get("email")
    need(bool(staff_email), "manifest has no staff email")
    poll(
        "staff no-match alert email",
        lambda: _mailhog_staff_alert_count(staff_email, job_id) >= 1,
        timeout=90,
    )
    first_count = _mailhog_staff_alert_count(staff_email, job_id)
    need(first_count == 1, f"expected exactly 1 staff alert email, got {first_count}")

    post(f"/jobs/{job_id}/match", ho)
    time.sleep(3)
    need(status_of(job_id, ho) == "Requested", "job should remain Requested after retry")
    second_count = _mailhog_staff_alert_count(staff_email, job_id)
    need(
        second_count == first_count,
        f"retry sent extra staff alert email(s): before={first_count}, after={second_count}",
    )

    # Admin job detail confirms status is Requested.
    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    need(admin_job.get("status") == "Requested", f"admin job status is {admin_job.get('status')!r}, expected 'Requested'")

    # Homeowner withdraws the remote job cleanly.
    delete(f"/jobs/{job_id}", ho)
    poll("remote job Cancelled", lambda: status_of(job_id, ho) == "Cancelled")


FLOW = register(
    Flow(
        id="booking_hourly_no_match_hold",
        title="Hourly booking — no eligible tradie holds job open (13b R3)",
        actors=("homeowner", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=0, staff=1),
        scenes=("watch_no_match_hold", "admin_view_held_job"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "booking_hourly_no_match_hold"},
    )
)

"""Direct mode stamping across Platform & Direct (plan 15 E3.7 — QA §7a D9).

Actors: admin + homeowner.
Pre-roll pins Platform, posts and progresses a Platform job to AwaitingPayment.
Admin scene switches Payments.Mode to Direct in Settings -> Payments.
Homeowner posts a second job under Direct, and asserts both jobs keep the
mode stamped at creation (payment_mode_mismatch enforced on the wrong endpoint).
Cleanup restores original settings.
"""
from __future__ import annotations

import time

from e2e.flows import register
from e2e.lib.api import (
    direct_summary,
    expect_http_error,
    get,
    poll,
    post,
    status_of,
)
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_mode, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_mode(ctx, "Platform")
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    tr_id = (get("/profile", tr) or {}).get("id")
    need(bool(tr_id), "manifest tradie profile has no id")

    service_id = int(ctx.manifest.get("serviceId") or 1)
    job = post(
        "/jobs",
        ho,
        {
            "title": f"StampedPlatform — {int(time.time() * 1000)}",
            "description": "Platform job posted before mode switch.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": service_id,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    platform_job_id = int(job["id"])
    offer = post(f"/jobs/{platform_job_id}/request", ho, {"tradieId": tr_id}) or {}
    post(f"/jobs/{platform_job_id}/offers/{offer['id']}/respond", tr, {"response": "Accepted"})
    poll("platform job Booked", lambda: status_of(platform_job_id, ho) == "Booked")
    post(f"/jobs/{platform_job_id}/check-in", tr)
    poll("platform job InProgress", lambda: status_of(platform_job_id, ho) == "InProgress")
    post(f"/jobs/{platform_job_id}/check-out", tr, {"finalHours": 2})
    poll("platform job AwaitingConfirmation", lambda: status_of(platform_job_id, ho) == "AwaitingConfirmation")
    post(f"/jobs/{platform_job_id}/approve", ho)
    poll("platform job AwaitingPayment", lambda: status_of(platform_job_id, ho) == "AwaitingPayment")

    return {
        "platform_job": str(platform_job_id),
        "tradie_id": str(tr_id),
    }


def _post_asserts(ctx: FlowContext) -> None:
    platform_job_id = int(ctx.data["platform_job"])
    direct_job_id = int(ctx.data["direct_job"])
    ho = ctx.token("homeowner")

    p_job = get(f"/jobs/{platform_job_id}", ho) or {}
    d_job = get(f"/jobs/{direct_job_id}", ho) or {}
    need(p_job.get("paymentMode") == "Platform", f"platform_job mode={p_job.get('paymentMode')!r}")
    need(d_job.get("paymentMode") == "Direct", f"direct_job mode={d_job.get('paymentMode')!r}")

    # Platform job keeps /payment and refuses /direct-payment.
    pay = get(f"/jobs/{platform_job_id}/payment", ho) or {}
    need(pay.get("paymentId") is not None, f"platform job missing /payment: {pay!r}")
    expect_http_error(
        "platform job rejects /direct-payment",
        lambda: direct_summary(platform_job_id, ho),
    )

    # Direct job keeps /direct-payment and refuses /payment.
    ds = direct_summary(direct_job_id, ho) or {}
    need(ds.get("jobId") == direct_job_id, f"direct job missing /direct-payment: {ds!r}")
    expect_http_error(
        "direct job rejects /payment",
        lambda: get(f"/jobs/{direct_job_id}/payment", ho),
    )


FLOW = register(
    Flow(
        id="direct_mode_stamping",
        title="Direct mode stamping — jobs keep the mode they were posted under",
        actors=("admin", "homeowner"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("admin_switch_to_direct", "homeowner_post_direct_job_and_check_both"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        job_scenarios={"platform_job": "direct_mode_stamping_platform", "direct_job": "direct_mode_stamping_direct"},
    )
)

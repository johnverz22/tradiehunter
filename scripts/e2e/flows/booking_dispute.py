"""Dispute flow — open, evidence, admin resolve, completion, and blind reviews (plan 12 U3.2).

Actors: homeowner + tradie + admin.
Pre-roll:
  1. Ensures the manifest tradie is available/online.
  2. Creates an hourly v2 job and uploads a photo attachment (native photo picker gap).
  3. Books via direct request + tradie accept.
  4. Asserts negative review before Completed is rejected.
  5. Sends two-way chat messages ("Hi tradie" / "On my way") for admin dispute context.
  6. Checks the tradie in so the job is InProgress.
Scenes:
  - Homeowner opens dispute (verifying empty-details validation is blocked), submits.
  - Admin opens /disputes, navigates to the dispute detail, verifies context/evidence,
    resolves with No Action through the confirmation modal.
  - Tradie checks out -> homeowner approves & uploads receipt -> admin verifies payment ->
    job Completed -> homeowner leaves review (asserted hidden while single) ->
    tradie rates homeowner -> both reviews revealed.
"""
from __future__ import annotations

import json
import os
import urllib.parse
import urllib.request

from e2e.flows import register
from e2e.lib.api import StepFailed, expect_http_error, get, poll, post, status_of, upload_photo
from e2e.lib.asserts import assert_audit_trail, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _mailhog_base() -> str:
    return os.environ.get("MAILHOG_URL", "http://localhost:8025").rstrip("/")


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")

    # Stamp availability + LastSeenAtUtc (13b U0.5 presence check).
    post("/profile/availability", tr, {"available": True})
    ho_prof = get("/profile", ho) or {}
    tr_prof = get("/profile", tr) or {}
    ho_id = ho_prof.get("id")
    tr_id = tr_prof.get("id")
    need(bool(ho_id), "manifest homeowner profile has no id")
    need(bool(tr_id), "manifest tradie profile has no id")

    service_id = int(ctx.manifest.get("serviceId") or 1)
    job = post(
        "/jobs",
        ho,
        {
            "title": "Dispute & review — leaking pipe",
            "description": "Pipe under the sink needs repair and clean-up.",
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

    # Photo attachment (native photo picker cannot be driven by integration_test).
    photos = upload_photo(job_id, ho)
    need(isinstance(photos, list) and len(photos) == 1, f"expected 1 uploaded photo, got {photos!r}")

    # Book via direct request + tradie accept.
    offer = post(f"/jobs/{job_id}/request", ho, {"tradieId": tr_id}) or {}
    offer_id = offer.get("id")
    need(offer_id is not None, f"POST /jobs/{job_id}/request returned no offer id: {offer!r}")
    post(f"/jobs/{job_id}/offers/{offer_id}/respond", tr, {"response": "Accepted"})
    poll("job Booked", lambda: status_of(job_id, ho) == "Booked")

    # Negative review check before Completed.
    expect_http_error(
        "review while Booked",
        lambda: post(
            f"/jobs/{job_id}/reviews",
            ho,
            {"revieweeId": tr_id, "rating": 5, "comment": "too early"},
        ),
    )

    # Two-way chat so admin dispute detail has a transcript.
    post(f"/jobs/{job_id}/messages", ho, {"content": "Hi tradie"})
    post(f"/jobs/{job_id}/messages", tr, {"content": "On my way"})

    # Check in so job is InProgress when the homeowner opens the dispute.
    post(f"/jobs/{job_id}/check-in", tr)
    poll("job InProgress", lambda: status_of(job_id, ho) == "InProgress")

    return {"job": str(job_id), "tradie_id": str(tr_id), "homeowner_id": str(ho_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    st = ctx.token("staff")
    ho_email = ctx.persona("homeowner")["email"]

    # Dispute was opened and resolved by admin. AdminDisputeDetailDto exposes
    # flagReason/disputeStatus (no isFlagged field).
    dispute = get(f"/admin/disputes/{job_id}", st) or {}
    need(
        bool(dispute.get("flagReason")),
        f"job {job_id} has no flagReason after dispute: {dispute!r}",
    )
    need(
        dispute.get("disputeStatus") == "Resolved",
        f"disputeStatus is {dispute.get('disputeStatus')!r}, expected 'Resolved'",
    )

    # Full v2 lifecycle audit trail + chat transcript preserved on admin job.
    assert_audit_trail(job_id, st, flow=2, markers=("Hi tradie", "On my way"))

    # Both blind reviews revealed after both parties submitted.
    rev_resp = get(f"/jobs/{job_id}/reviews", ho) or {}
    items = rev_resp.get("items", rev_resp) if isinstance(rev_resp, dict) else rev_resp
    need(
        isinstance(items, list) and len(items) == 2,
        f"expected 2 revealed reviews for job {job_id}, got {rev_resp!r}",
    )
    need(
        all((r.get("rating") or 0) > 0 for r in items),
        f"reviews still hidden after both submitted: {items!r}",
    )

    # Homeowner received notification emails in MailHog.
    url = f"{_mailhog_base()}/api/v2/search?kind=to&query={urllib.parse.quote(ho_email)}"
    try:
        with urllib.request.urlopen(urllib.request.Request(url), timeout=10) as resp:
            mh = json.loads(resp.read().decode("utf-8"))
    except Exception as err:  # noqa: BLE001
        raise StepFailed(f"MailHog query failed: {err}") from err
    mh_items = mh.get("items") or []
    need(len(mh_items) > 0, f"expected MailHog messages for {ho_email}, got 0")


FLOW = register(
    Flow(
        id="booking_dispute",
        native_gaps=(
            "Dispute photo attachment is uploaded through the API (Native photo picker cannot be driven by integration_test).",
        ),
        title="Dispute — open, evidence, admin resolve, and blind reviews",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("open_dispute", "admin_resolve_dispute", "complete_and_review"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "booking_dispute"},
    )
)

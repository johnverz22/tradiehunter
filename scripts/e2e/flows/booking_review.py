"""Blind two-way reviews and public profile reveal (plan 12 U5.2).

Actors: homeowner + tradie.
Pre-roll:
  - Ensures manifest tradie is available and records tradie_id.
  - Dart pre-roll completes a v2 hourly job through real API routes (up to Completed)
    so recording starts at the review stage.
Scenes:
  - Homeowner submits a 5-star review; mid-flow API check verifies blind-review
    hiding (tradie's public reviews do not expose the homeowner review yet).
  - Tradie rates the homeowner 5 stars.
  - Homeowner opens the tradie's public profile (/tradie/:id) and sees the review.
Post-asserts:
  - Both reviews exist on GET /jobs/{id}/reviews with ratings in [1..5].
  - Tradie's public GET /users/{tradie_id}/reviews contains the homeowner review.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    # The Dart pre-roll completes a v2 job through Platform payment routes
    # (receipt + staff verify), so pin Platform even on a Direct-left stack.
    pin_platform(ctx)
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

    job = get(f"/jobs/{job_id}", ho) or {}
    need(job.get("status") == "Completed", f"job {job_id} status is {job.get('status')!r}, expected Completed")

    job_reviews = get(f"/jobs/{job_id}/reviews", ho)
    items = job_reviews if isinstance(job_reviews, list) else (job_reviews or {}).get("items") or []
    need(len(items) >= 2, f"expected 2 reviews on job {job_id}, got {len(items)}: {items!r}")
    for r in items:
        rating = int(r.get("rating") or 0)
        need(1 <= rating <= 5, f"invalid review rating: {r!r}")

    pub_reviews = get(f"/users/{tradie_id}/reviews", ho) or {}
    pub_items = pub_reviews if isinstance(pub_reviews, list) else pub_reviews.get("items") or []
    need(
        any(int(r.get("jobId") or 0) == job_id for r in pub_items),
        f"job {job_id} review not visible on /users/{tradie_id}/reviews after both submitted: {pub_items!r}",
    )


FLOW = register(
    Flow(
        id="booking_review",
        title="Blind two-way reviews and public profile reveal",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "homeowner_review_blind",
            "tradie_review_reveal",
            "homeowner_view_public_profile",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "booking_review"},
    )
)

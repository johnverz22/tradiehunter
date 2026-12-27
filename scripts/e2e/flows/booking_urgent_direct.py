"""Urgent hourly & project form posting + ~20m offer window (plan 18 T3.1, T3.2).

Actors: homeowner + tradie.
Scenes:
  - Homeowner submits the real post-job form for an immediate (Hourly) job
    with High urgency and sends a direct request to the manifest tradie.
  - Tradie receives the urgent offer and accepts it in the UI -> Booked.
  - Homeowner also submits the real post-job form for a Project job
    (job_type_project, budget_min_field, budget_max_field).
Post-asserts:
  - Urgent job is Booked with urgency == "High".
  - Offer window (expiresAtUtc - offeredAtUtc) is ~20 minutes (15..25 min).
  - Project job exists with jobType == "Project", budgetMin == 1000, budgetMax == 1500.
"""
from __future__ import annotations

from decimal import Decimal

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import dec, need, parse_utc
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    return {"tradie_id": str(tradie_id)}


def _post_asserts(ctx: FlowContext) -> None:
    if ctx.data.get("skipped_linz") == "true":
        return
    ho = ctx.token("homeowner")
    st = ctx.token("staff")
    job_id = int(ctx.data["job"])
    project_id = int(ctx.data["project_job"])

    job = get(f"/jobs/{job_id}", ho) or {}
    need(job.get("status") == "Booked", f"expected Booked, got {job.get('status')!r}")
    need(job.get("urgency") == "High", f"expected urgency High, got {job.get('urgency')!r}")

    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    offers = admin_job.get("offers") or []
    need(len(offers) >= 1, f"expected at least 1 offer on job {job_id}")
    offered = parse_utc(offers[0].get("offeredAtUtc"))
    expires = parse_utc(offers[0].get("expiresAtUtc"))
    need(offered is not None and expires is not None, f"missing offer timestamps: {offers[0]!r}")
    window_min = (expires - offered).total_seconds() / 60.0
    need(15.0 <= window_min <= 25.0, f"expected ~20m offer window for High urgency, got {window_min:.1f}m")

    proj = get(f"/jobs/{project_id}", ho) or {}
    need(proj.get("jobType") == "Project", f"expected Project jobType, got {proj.get('jobType')!r}")
    need(dec(proj.get("budgetMin")) == Decimal("1000"), f"budgetMin={proj.get('budgetMin')!r}")
    need(dec(proj.get("budgetMax")) == Decimal("1500"), f"budgetMax={proj.get('budgetMax')!r}")


FLOW = register(
    Flow(
        id="booking_urgent_direct",
        title="Post job form — High urgency (~20m window) & Project form",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "homeowner_post_urgent_hourly",
            "tradie_accept_urgent_offer",
            "homeowner_post_project_form",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        uses_linz=True,
        native_gaps=("Skips native form if LINZ_API_KEY is missing.",),
        job_scenarios={"job": "booking_urgent_direct"},
    )
)

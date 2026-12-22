"""Hourly booking via quick match / radar, full lifecycle to payout & review (plan 12 U4.1).

Actors: homeowner + tradie + admin.
Pre-roll:
  - Parks any seeded demo tradie so only the manifest tradie matches quick match.
  - Stamps availability + LastSeenAtUtc on the manifest tradie.
Scenes:
  - Homeowner posts an hourly job natively (with LINZ address lookup; documented
    API fallback only if LINZ_API_KEY is missing), starts quick match / radar.
  - Tradie receives the quick-match offer and accepts -> checks in -> checks out.
  - Homeowner approves itemised amount, uploads receipt (native photo picker gap),
    admin verifies receipt, homeowner leaves review, admin opens the Offers card
    ("Why this tradie (rule v1)") and processes the tradie payout.
"""
from __future__ import annotations

import os
from decimal import Decimal, InvalidOperation

from e2e.flows import register
from e2e.lib.api import StepFailed, get, post
from e2e.lib.asserts import (
    assert_audit_trail,
    assert_completion_money,
    dec,
    need,
)
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_TRADIE = (
    os.environ.get("E2E_DEMO_TRADIE_EMAIL", "demo.tradie@fixo.nz"),
    os.environ.get("E2E_DEMO_TRADIE_PASSWORD", "Demo1!TH"),
)


def _set_demo_tradie(available: bool) -> bool:
    """Park/unpark the seeded demo tradie so quick match offers to the manifest tradie."""
    try:
        resp = post("/auth/login", body={"email": DEMO_TRADIE[0], "password": DEMO_TRADIE[1]})
        token = (resp or {}).get("token")
        if not token:
            return False
        post("/profile/availability", token, {"available": available})
        return True
    except Exception:  # noqa: BLE001 — seeded demo account may not exist on all stacks
        return False


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    tr = ctx.token("tradie")
    parked = _set_demo_tradie(False)
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    return {
        "tradie_id": str(tradie_id),
        "demo_tradie_parked": "1" if parked else "0",
    }


def _post_asserts(ctx: FlowContext) -> None:
    try:
        job_id = int(ctx.data["job"])
        tradie_id = ctx.data["tradie_id"]
        ho = ctx.token("homeowner")
        tr = ctx.token("tradie")
        st = ctx.token("staff")

        job = get(f"/jobs/{job_id}", ho) or {}
        need(job.get("status") == "Completed", f"job {job_id} status is {job.get('status')!r}, expected 'Completed'")
        need(int(job.get("flowVersion") or 1) == 2, f"flowVersion is {job.get('flowVersion')!r}, expected 2")
        need(job.get("matchedTradieId") == tradie_id, f"matchedTradieId {job.get('matchedTradieId')!r} != {tradie_id!r}")

        rate = dec(job.get("hourlyRate"))
        hours = dec(job.get("finalHours")) or dec(job.get("estimatedHours")) or dec(2)
        need(rate is not None and rate > 0, f"hourlyRate missing/zero: {job.get('hourlyRate')!r}")
        assert_completion_money(job_id, ho, rate, hours)
        assert_audit_trail(job_id, st, flow=2, markers=())

        # 13b R1/R2: offer snapshot saved on admin job; reasons capped at 3 lines.
        admin_job = get(f"/admin/jobs/{job_id}", st) or {}
        offers = admin_job.get("offers") or []
        accepted = [o for o in offers if o.get("tradieId") == tradie_id and o.get("response") == "Accepted"]
        need(bool(accepted), f"expected Accepted offer for {tradie_id!r} in admin job {job_id}: {offers!r}")
        match_snap = accepted[0].get("match")
        if match_snap is not None:
            need(int(match_snap.get("version") or 0) >= 1, f"unexpected match snapshot version: {match_snap!r}")

        # The payout leaves the pending queue once the admin scene processes it and
        # there is no all-payouts read endpoint, so assert via the tradie's weekly
        # earnings instead: a fresh persona has exactly this job's payout, and the
        # admin scene already proved Processed by completing the modal.
        earnings = get("/tradie/earnings", tr) or {}

        def money(v):
            try:
                return Decimal(str(v))
            except (InvalidOperation, ValueError):
                return None

        earned = money(earnings.get("earnedNet"))
        processed = money(earnings.get("processedNet"))
        need(earned is not None and earned > 0, f"earnedNet missing/zero in /tradie/earnings: {earnings!r}")
        need(processed is not None and processed > 0, f"processedNet missing/zero in /tradie/earnings: {earnings!r}")
    finally:
        if ctx.data.get("demo_tradie_parked") == "1":
            _set_demo_tradie(True)


FLOW = register(
    Flow(
        id="booking_hourly",
        native_gaps=(
            "Receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        uses_linz=True,
        title="Hourly booking — quick match, radar, completion, payout & review",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "post_job_native",
            "matching_radar",
            "accept_offer",
            "check_in_out",
            "approve_and_pay",
            "admin_verify_and_payout",
            "review",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={"job": "booking_hourly"},
    )
)

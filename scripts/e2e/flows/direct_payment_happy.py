"""Direct payment happy path (plan 15 E3.1 — QA §7a D1, D2).

Actors: homeowner + tradie.
Pre-roll pins Payments.Mode=Direct, creates an hourly job, books the manifest
tradie, checks in and checks out -> AwaitingConfirmation.
Scenes:
  - Homeowner approves (sees TradieHunter fee line), views Pay-To card,
    receipt is uploaded via API (native photo picker gap).
  - Tradie sees "Receipt to check" and confirms through the dialog -> Completed.
"""
from __future__ import annotations

import time
from decimal import Decimal

from e2e.flows import register
from e2e.lib.api import (
    admin_fee_ledger,
    direct_summary,
    get,
    poll,
    post,
    status_of,
)
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_mode, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def create_direct_job_to_awaiting_confirmation(
    ctx: FlowContext,
    *,
    title_prefix: str = "DirectPay",
    trial_active: bool = False,
    **setting_overrides,
) -> dict[str, str]:
    """Pin Direct mode and bring a fresh hourly job to AwaitingConfirmation."""
    pin_mode(ctx, "Direct", trialActive=trial_active, **setting_overrides)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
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
            "title": f"{title_prefix} — {int(time.time() * 1000)}",
            "description": "Direct payment E2E job.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": service_id,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    job_id = int(job["id"])
    offer = post(f"/jobs/{job_id}/request", ho, {"tradieId": tr_id}) or {}
    post(f"/jobs/{job_id}/offers/{offer['id']}/respond", tr, {"response": "Accepted"})
    poll("job Booked", lambda: status_of(job_id, ho) == "Booked")

    post(f"/jobs/{job_id}/check-in", tr)
    poll("job InProgress", lambda: status_of(job_id, ho) == "InProgress")
    post(f"/jobs/{job_id}/check-out", tr, {"finalHours": 2})
    poll("job AwaitingConfirmation", lambda: status_of(job_id, ho) == "AwaitingConfirmation")

    return {
        "job": str(job_id),
        "tradie_id": str(tr_id),
        "homeowner_id": str(ho_id),
    }


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    return create_direct_job_to_awaiting_confirmation(ctx, title_prefix="DirectHappy")


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tradie_id = ctx.data["tradie_id"]
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    need(status_of(job_id, ho) == "Completed", f"expected Completed, got {status_of(job_id, ho)!r}")

    summary = direct_summary(job_id, ho) or {}
    amount_due = dec(summary.get("amountDue")) or Decimal(0)
    confirmed = dec(summary.get("confirmedTotal")) or Decimal(0)
    remaining = dec(summary.get("remainingToSubmit")) or Decimal(0)
    need(amount_due > 0, f"expected amountDue > 0 on Direct job {job_id}: {summary!r}")
    need(confirmed == amount_due, f"confirmedTotal {confirmed} != amountDue {amount_due}")
    need(remaining == Decimal(0), f"expected remainingToSubmit == 0, got {remaining}")
    receipts = summary.get("receipts") or []
    need(any(r.get("status") == "Confirmed" for r in receipts), f"no Confirmed receipt: {receipts!r}")

    # Ledger entry written once for this job, not waived.
    ledger = admin_fee_ledger(st, tradieId=tradie_id, pageSize=50) or {}
    rows = [r for r in (ledger.get("items") or []) if int(r.get("jobId") or 0) == job_id]
    need(len(rows) == 1, f"expected exactly 1 fee ledger row for job {job_id}, got {len(rows)}: {rows!r}")
    need(rows[0].get("waived") is False, f"expected waived=False on DirectHappy ledger row: {rows[0]!r}")
    need((dec(rows[0].get("platformOwed")) or Decimal(0)) > 0, f"expected platformOwed > 0: {rows[0]!r}")

    # No Platform payout row queued for a Direct job.
    payouts = get("/admin/payouts/pending?page=1&pageSize=100", st) or {}
    p_items = payouts.get("items", payouts) if isinstance(payouts, dict) else payouts
    need(
        not any(int(p.get("jobId") or 0) == job_id for p in (p_items or []) if isinstance(p, dict)),
        f"Direct job {job_id} unexpectedly queued a Platform payout",
    )

    # No cancellation fee for a completed Direct job.
    cfees = get("/admin/cancellation-fees?page=1&pageSize=100", st) or {}
    c_items = cfees.get("items", cfees) if isinstance(cfees, dict) else cfees
    need(
        not any(int(c.get("jobId") or 0) == job_id for c in (c_items or []) if isinstance(c, dict)),
        f"Direct job {job_id} unexpectedly has a cancellation fee",
    )

    # Status history rows present.
    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    seen = [h.get("toStatus") for h in (admin_job.get("statusHistory") or [])]
    for expected in ("AwaitingConfirmation", "AwaitingPayment", "Completed"):
        need(expected in seen, f"statusHistory {seen!r} missing {expected!r}")


FLOW = register(
    Flow(
        id="direct_payment_happy",
        title="Direct payment — approve, pay-to card, receipt upload & tradie confirm",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("approve_direct_and_pay", "tradie_confirm_direct_receipt"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        native_gaps=(
            "Receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        job_scenarios={"job": "direct_payment_happy"},
    )
)

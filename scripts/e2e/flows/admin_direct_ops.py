"""Admin Direct ops — mode-aware menu, fee ledger, fee statements queue, and job card (plan 15 E3.8).

Actors: admin (web scenes only; mirrors admin_payouts_refunds).
"""
from __future__ import annotations

from decimal import Decimal

from e2e.flows import register
from e2e.flows.direct_payment_happy import create_direct_job_to_awaiting_confirmation
from e2e.lib.api import (
    admin_fee_ledger,
    admin_fee_statements,
    confirm_direct_receipt,
    direct_summary,
    poll,
    post,
    status_of,
    submit_direct_receipt,
)
from e2e.lib.asserts import dec, need
from e2e.lib.fabric import ensure_fee_account
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import get_payment_settings, restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    data = create_direct_job_to_awaiting_confirmation(ctx, title_prefix="AdminDirectOps")
    ensure_fee_account()
    job_id = int(data["job"])
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")

    post(f"/jobs/{job_id}/approve", ho)
    poll("job AwaitingPayment", lambda: status_of(job_id, ho) == "AwaitingPayment")
    summary = direct_summary(job_id, ho) or {}
    amount_due = dec(summary.get("amountDue")) or Decimal(0)
    after = submit_direct_receipt(job_id, amount_due, ho) or {}
    rid = int((after.get("receipts") or [])[-1]["id"])
    confirm_direct_receipt(job_id, rid, tr)
    poll("job Completed", lambda: status_of(job_id, ho) == "Completed")

    stmts = admin_fee_statements(st) or []
    stmt_id = str(stmts[0]["id"]) if stmts else ""
    return {
        "job_id": str(job_id),
        "tradie_id": data["tradie_id"],
        "statement_id": stmt_id,
    }


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job_id"])
    tradie_id = ctx.data["tradie_id"]
    st = ctx.token("staff")

    settings = get_payment_settings(st)
    need(settings.get("mode") == "Direct", f"expected Payments.Mode=Direct, got {settings!r}")

    ledger = admin_fee_ledger(st, tradieId=tradie_id, pageSize=50) or {}
    rows = [r for r in (ledger.get("items") or []) if int(r.get("jobId") or 0) == job_id]
    need(len(rows) == 1, f"expected 1 fee ledger row for job {job_id}, got {rows!r}")


FLOW = register(
    Flow(
        id="admin_direct_ops",
        title="Admin Direct ops — mode-aware menu, fee ledger, fee statements & job card",
        actors=("admin",),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "admin_direct_nav",
            "admin_fee_ledger",
            "admin_fee_statements_queue",
            "admin_direct_job_card",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        job_scenarios={"job_id": "admin_direct_ops"},
    )
)

"""Direct fee statement flow (plan 15 E3.5 — QA §7a D7).

Opt-in: FeeStatementJob closes periods weekly on Fees.PeriodDay at 02:00 UTC
and has no dev-only trigger endpoint (E1.4).
Actors: tradie + admin.
"""
from __future__ import annotations

from decimal import Decimal

from e2e.flows import register
from e2e.flows.direct_payment_happy import create_direct_job_to_awaiting_confirmation
from e2e.lib.api import (
    admin_fee_statements,
    confirm_direct_receipt,
    direct_summary,
    poll,
    post,
    status_of,
    submit_direct_receipt,
    tradie_fees,
)
from e2e.lib.asserts import dec, need
from e2e.lib.fabric import ensure_fee_account
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    data = create_direct_job_to_awaiting_confirmation(ctx, title_prefix="DirectFeeStmt")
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

    fees = tradie_fees(tr) or {}
    need(fees.get("contactSupport") is False, f"fee account not configured: {fees!r}")
    accrued = dec(fees.get("accruedAmount")) or Decimal(0)
    need(accrued > 0, f"expected accruedAmount > 0 after completed Direct job: {fees!r}")

    statements = fees.get("statements") or []
    stmt_id = str(statements[0]["id"]) if statements else ""
    admin_stmts = admin_fee_statements(st) or []
    need(isinstance(admin_stmts, list), f"unexpected /admin/fee-statements shape: {admin_stmts!r}")

    return {
        **data,
        "accrued_amount": str(accrued),
        "statement_id": stmt_id,
    }


def _post_asserts(ctx: FlowContext) -> None:
    tr = ctx.token("tradie")
    st = ctx.token("staff")
    fees = tradie_fees(tr) or {}
    need(dec(fees.get("accruedAmount")) is not None, f"missing accruedAmount: {fees!r}")
    stmt_id = ctx.data.get("statement_id")
    if stmt_id:
        admin_list = admin_fee_statements(st) or []
        match = [s for s in admin_list if str(s.get("id")) == str(stmt_id)]
        need(bool(match), f"statement {stmt_id} missing on /admin/fee-statements")


FLOW = register(
    Flow(
        id="direct_fee_statement",
        title="Direct fees — accrued balance, statement, pay-to card & admin verify",
        actors=("tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("tradie_fees_and_statement", "admin_verify_fee_statement"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        opt_in="Time-gated: FeeStatementJob closes periods weekly on Fees.PeriodDay at 02:00 UTC (no dev trigger).",
        native_gaps=(
            "Fee receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        job_scenarios={"job": "direct_fee_statement"},
    )
)

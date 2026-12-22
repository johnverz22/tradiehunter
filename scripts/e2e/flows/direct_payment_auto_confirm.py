"""Direct payment auto-confirm contract flow (plan 15 E3.4 — QA §7a D5).

Opt-in: Fees.AutoConfirmHours minimum is 1 hour and DirectReceiptAutoConfirmJob
runs on a 15-minute Hangfire schedule with no dev-only trigger endpoint.
"""
from __future__ import annotations

from decimal import Decimal

from e2e.flows import register
from e2e.flows.direct_payment_happy import create_direct_job_to_awaiting_confirmation
from e2e.lib.api import direct_summary, poll, post, status_of, submit_direct_receipt
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    data = create_direct_job_to_awaiting_confirmation(
        ctx,
        title_prefix="DirectAutoConfirm",
        autoConfirmHours=1,
    )
    job_id = int(data["job"])
    ho = ctx.token("homeowner")
    post(f"/jobs/{job_id}/approve", ho)
    poll("job AwaitingPayment", lambda: status_of(job_id, ho) == "AwaitingPayment")

    summary = direct_summary(job_id, ho) or {}
    amount_due = dec(summary.get("amountDue")) or Decimal(0)
    need(amount_due > 0, f"expected amountDue > 0: {summary!r}")

    after = submit_direct_receipt(job_id, amount_due, ho) or {}
    receipts = after.get("receipts") or []
    need(bool(receipts), f"expected submitted receipt: {after!r}")
    need(
        bool(receipts[-1].get("autoConfirmAtUtc")),
        f"expected autoConfirmAtUtc on Submitted receipt: {receipts[-1]!r}",
    )
    return data


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    summary = direct_summary(job_id, ho) or {}
    receipts = summary.get("receipts") or []
    need(bool(receipts), f"expected receipt on job {job_id}: {summary!r}")
    last = receipts[-1]
    need(
        last.get("status") in ("Submitted", "Confirmed"),
        f"unexpected receipt status: {last!r}",
    )


FLOW = register(
    Flow(
        id="direct_payment_auto_confirm",
        title="Direct payment — auto-confirm deadline & silent-tradie contract",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("direct_auto_confirm_waiting",),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        opt_in="Time-gated: Fees.AutoConfirmHours minimum is 1h and DirectReceiptAutoConfirmJob has no dev trigger.",
        native_gaps=(
            "Receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        job_scenarios={"job": "direct_payment_auto_confirm"},
    )
)

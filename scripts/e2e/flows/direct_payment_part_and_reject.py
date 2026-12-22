"""Direct payment part-payment, rejection x2, and escalation (plan 15 E3.2 — QA §7a D3, D4, D6).

Actors: homeowner + tradie + admin.
"""
from __future__ import annotations

from decimal import Decimal, ROUND_HALF_UP

from e2e.flows import register
from e2e.flows.direct_payment_happy import create_direct_job_to_awaiting_confirmation
from e2e.lib.api import (
    direct_summary,
    expect_http_error,
    get,
    poll,
    post,
    status_of,
    submit_direct_receipt,
)
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    data = create_direct_job_to_awaiting_confirmation(ctx, title_prefix="DirectPartReject")
    job_id = int(data["job"])
    ho = ctx.token("homeowner")

    post(f"/jobs/{job_id}/approve", ho)
    poll("job AwaitingPayment", lambda: status_of(job_id, ho) == "AwaitingPayment")

    summary = direct_summary(job_id, ho) or {}
    amount_due = dec(summary.get("amountDue")) or Decimal(0)
    need(amount_due > 0, f"expected amountDue > 0, got {summary!r}")

    # D3: over-balance receipt must be refused.
    over = (amount_due + Decimal("10.00")).quantize(Decimal("0.01"))
    expect_http_error(
        "over-balance direct receipt",
        lambda: submit_direct_receipt(job_id, over, ho),
    )

    # Submit a part payment (half of amountDue) so "Still to pay" remains > 0.
    part = (amount_due / Decimal(2)).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)
    after_part = submit_direct_receipt(job_id, part, ho) or {}
    rem = dec(after_part.get("remainingToSubmit"))
    expected_rem = (amount_due - part).quantize(Decimal("0.01"))
    need(rem == expected_rem, f"remainingToSubmit {rem} != expected {expected_rem}")

    receipts = after_part.get("receipts") or []
    need(bool(receipts), f"expected submitted receipt in {after_part!r}")
    receipt_id = int(receipts[-1]["id"])

    return {
        **data,
        "amount_due": str(amount_due),
        "part_amount": str(part),
        "remaining_amount": str(expected_rem),
        "receipt_id": str(receipt_id),
    }


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    summary = direct_summary(job_id, ho) or {}
    need(
        int(summary.get("rejectionCount") or 0) >= 2,
        f"expected rejectionCount >= 2 after 2 rejections, got {summary!r}",
    )

    dispute = get(f"/admin/disputes/{job_id}", st) or {}
    need(
        dispute.get("disputeStatus") == "Resolved",
        f"expected disputeStatus == 'Resolved', got {dispute!r}",
    )
    need(
        status_of(job_id, ho) == "Completed",
        f"expected Completed after admin resolves Direct dispute, got {status_of(job_id, ho)!r}",
    )


FLOW = register(
    Flow(
        id="direct_payment_part_and_reject",
        title="Direct payment — over-balance refused, part payment, reject x2 & escalate",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("tradie_reject_twice", "homeowner_escalate_direct", "admin_resolve_direct_dispute"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        native_gaps=(
            "Receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        job_scenarios={"job": "direct_payment_part_and_reject"},
    )
)

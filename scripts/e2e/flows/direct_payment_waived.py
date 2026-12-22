"""Direct payment with free period (Fees.TrialActive=true) (plan 15 E3.3).

Actors: homeowner + tradie.
Sets Fees.TrialActive=true, verifies no fee line on approval, and asserts
the fee ledger entry has waived=true and platformOwed=0.
"""
from __future__ import annotations

from decimal import Decimal

from e2e.flows import register
from e2e.flows.direct_payment_happy import create_direct_job_to_awaiting_confirmation
from e2e.lib.api import admin_fee_ledger, direct_summary, status_of
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    return create_direct_job_to_awaiting_confirmation(
        ctx,
        title_prefix="DirectWaived",
        trial_active=True,
    )


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tradie_id = ctx.data["tradie_id"]
    ho = ctx.token("homeowner")
    st = ctx.token("staff")

    need(status_of(job_id, ho) == "Completed", f"expected Completed, got {status_of(job_id, ho)!r}")

    summary = direct_summary(job_id, ho) or {}
    need(summary.get("feeWaived") is True, f"expected feeWaived=True: {summary!r}")
    need((dec(summary.get("homeownerFee")) or Decimal(0)) == Decimal(0), f"expected homeownerFee == 0: {summary!r}")

    ledger = admin_fee_ledger(st, tradieId=tradie_id, pageSize=50) or {}
    rows = [r for r in (ledger.get("items") or []) if int(r.get("jobId") or 0) == job_id]
    need(len(rows) == 1, f"expected 1 ledger row for waived job {job_id}, got {rows!r}")
    need(rows[0].get("waived") is True, f"expected waived=True in ledger: {rows[0]!r}")
    need((dec(rows[0].get("platformOwed")) or Decimal(0)) == Decimal(0), f"expected platformOwed == 0: {rows[0]!r}")


FLOW = register(
    Flow(
        id="direct_payment_waived",
        title="Direct payment — free period active, no fee line & waived ledger",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("approve_direct_waived", "tradie_confirm_direct_receipt"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        native_gaps=(
            "Receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        job_scenarios={"job": "direct_payment_waived"},
    )
)

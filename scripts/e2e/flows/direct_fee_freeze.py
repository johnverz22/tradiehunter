"""Direct fee freeze flow (plan 15 E3.6 — QA §7a D8).

Opt-in: requires an Overdue fee statement (Fees.DueDays >= 1 day and
FeeStatementJob has no dev-only trigger endpoint, E1.4).
Actors: tradie + admin.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, tradie_fees
from e2e.lib.asserts import need
from e2e.lib.fabric import ensure_fee_account
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_mode, restore_mode


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_mode(ctx, "Direct", dueDays=1)
    ensure_fee_account()
    tr = ctx.token("tradie")
    fees = tradie_fees(tr) or {}
    overdue = [s for s in (fees.get("statements") or []) if s.get("status") == "Overdue"]
    return {
        "frozen": "1" if fees.get("frozen") else "0",
        "statement_id": str(overdue[0]["id"]) if overdue else "",
    }


def _post_asserts(ctx: FlowContext) -> None:
    tr = ctx.token("tradie")
    fees = tradie_fees(tr) or {}
    readiness = get("/tradie/readiness", tr) or {}
    if fees.get("frozen"):
        gates = readiness.get("missing") or []
        need(
            "fees_overdue" in gates or readiness.get("state") != "live",
            f"tradie frozen on /tradie/fees but readiness does not reflect freeze: {readiness!r}",
        )


FLOW = register(
    Flow(
        id="direct_fee_freeze",
        title="Direct fees — overdue statement freeze banner & lift on verify",
        actors=("tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("tradie_freeze_banner", "admin_lift_fee_freeze"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Direct",
        opt_in="Time-gated: requires an Overdue statement (Fees.DueDays >= 1 day, no dev trigger).",
        native_gaps=(
            "Fee receipt upload goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
    )
)

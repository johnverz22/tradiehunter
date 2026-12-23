"""Warning, dispute and staff decision (P14, X8.2).

Actors: tradie + admin.
Pre-roll: switches staff review off and warns the manifest tradie.
Scenes: tradie disputes in the app -> admin withdraws -> tradie sees the decision.
"""
from __future__ import annotations

import time

from e2e.flows import register
from e2e.lib.api import API, get, http, post
from e2e.lib.asserts import need
from e2e.lib.community import restore, switch_staff_review_off
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _warnings(ctx: FlowContext) -> list[dict]:
    return get("/tradie/warnings", ctx.token("tradie")) or []


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    switch_staff_review_off(ctx)
    tradie_id = (get("/profile", ctx.token("tradie")) or {}).get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    reason = f"Arrived without a licence card ({int(time.time())})"
    post(f"/admin/users/{tradie_id}/warn", ctx.token("staff"), {"reason": reason})
    mine = [w for w in _warnings(ctx) if w.get("reason") == reason]
    need(len(mine) == 1 and mine[0].get("canDispute") is True, f"warning not disputable: {mine!r}")
    return {"tradie_id": str(tradie_id), "warning_id": str(mine[0]["id"]), "reason": reason}


def _post_asserts(ctx: FlowContext) -> None:
    warning_id = int(ctx.data["warning_id"])
    row = next((w for w in _warnings(ctx) if w.get("id") == warning_id), None)
    need(row is not None, f"warning {warning_id} is gone")
    need(bool(row.get("disputeText")), f"no dispute text: {row!r}")
    need(row.get("outcome") == "Withdrawn", f"expected Withdrawn, got {row!r}")


def _cleanup(ctx: FlowContext) -> None:
    # A failed run must not leave a counting warning on the persona. 409 means it is already decided.
    if ctx.data.get("warning_id"):
        http(
            "POST",
            f"{API}/admin/warnings/{ctx.data['warning_id']}/decide",
            {"outcome": "Withdrawn", "note": "e2e cleanup"},
            token=ctx.token("staff"),
        )
    restore(ctx)


FLOW = register(
    Flow(
        id="warning_dispute",
        title="Warning: tradie disputes and staff decide",
        actors=("tradie", "admin"),
        personas=PersonaNeeds(homeowners=0, tradies=1, staff=1),
        scenes=("tradie_disputes", "admin_withdraws", "tradie_sees_decision"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=_cleanup,
        native_gaps=("Dispute attachments are not covered (native file picker); unit tests cover them.",),
    )
)

"""Homeowner licence check, confirm path (P14, X8.2).

Actors: homeowner + tradie.
Pre-roll: switches staff review off, books a licensed job and asserts check-in is blocked.
Scenes: tradie sees the waiting state -> homeowner confirms -> tradie checks in.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import API, get, http, status_of
from e2e.lib.asserts import need
from e2e.lib.community import book_licensed_job, restore
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    data = book_licensed_job(ctx, "Licence check: confirm")
    status, body = http("POST", f"{API}/jobs/{data['job']}/check-in", {}, token=ctx.token("tradie"))
    need(
        status == 409 and (body or {}).get("code") == "credential_check_required",
        f"check-in before the homeowner check: expected 409 credential_check_required, got {status} {body!r}",
    )
    return data


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    check = get(f"/jobs/{job_id}/credential-check", ho) or {}
    need(check.get("state") == "Confirmed", f"expected a Confirmed check, got {check!r}")
    status = status_of(job_id, ho)
    need(status == "InProgress", f"expected job InProgress after check-in, got {status!r}")


FLOW = register(
    Flow(
        id="credential_confirm",
        title="Licence check: work waits until the homeowner confirms",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("tradie_waiting", "homeowner_confirms", "tradie_checks_in"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore,
        payment_mode="Platform",
    )
)

"""Homeowner licence check, reject path (P14, X8.2).

Actors: homeowner + admin.
Pre-roll: switches staff review off and books a licensed job.
Scenes: homeowner rejects with a reason -> admin finds the report and closes it with no action.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, status_of
from e2e.lib.asserts import need
from e2e.lib.community import book_licensed_job, restore
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    data = book_licensed_job(ctx, "Licence check: reject")
    data["reason"] = f"Licence card did not match, job {data['job']}"
    return data


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    status = status_of(job_id, ctx.token("homeowner"))
    need(status == "Cancelled", f"expected job Cancelled, got {status!r}")
    reports = get(f"/admin/users/{ctx.data['tradie_id']}/reports", ctx.token("staff")) or []
    mine = [r for r in reports if r.get("jobId") == job_id]
    need(len(mine) == 1, f"expected one report for job {job_id}, got {mine!r}")
    need(mine[0].get("type") == "CredentialRejected", f"wrong report type: {mine[0]!r}")
    need(bool(mine[0].get("reviewedAtUtc")), f"report not marked reviewed: {mine[0]!r}")


FLOW = register(
    Flow(
        id="credential_reject",
        title="Licence check: reject cancels the job and reports to staff",
        actors=("homeowner", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("homeowner_rejects", "admin_reviews_report"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore,
        payment_mode="Platform",
    )
)

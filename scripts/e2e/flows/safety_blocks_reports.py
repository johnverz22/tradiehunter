"""Safety — report and block a user, and what that does to lists and matching (plan 12 U6.3).

Actors: homeowner + tradie + admin.

Story
  1. Homeowner opens the tradie list for a job, opens the tradie's public
     profile and reports them (reason typed in the dialog).
  2. Homeowner blocks the same tradie (confirm dialog).
  3. The tradie vanishes from the homeowner's tradie list, and the homeowner's
     open-board project disappears from the tradie's available-jobs board
     (blocks apply in both directions, SPECS section 8).
  4. Staff open Users -> "Flagged accounts only", see the reported tradie,
     read the Abuse flag (counter 3, threshold hit) and resolve it.

Pre-roll (real API routes, before recording)
  - Clears any block or open flag left by an earlier failed run on the shared
    fabric (post-asserts do not run when a scene fails).
  - Hourly job for the tradie list scene and an open-board project job for the
    tradie board scene, both asserted visible BEFORE the block.
  - Two earlier Abuse reports through POST /profile/report, so the report made
    on screen is the third and hits the threshold (3 reports, SPECS section 8).
    The backend counts reports per reported user, not per reporter.

Post-asserts
  - GET /profile/blocks lists the tradie.
  - The tradie is gone from GET /jobs/{id}/tradies and the board job from the
    tradie's GET /tradie/available-jobs.
  - A direct request to the blocked tradie is refused with a message that does
    not disclose the block (`tradie_unreachable`, "Blocks are never disclosed").
  - Admin sees one Abuse flag, counter >= 3, threshold hit, and the staff UI
    resolved it.
  - Cleanup: unblock, then the tradie is back in the list and the board job is
    visible again, so later flows on the same fabric are unaffected; the jobs
    are cancelled.

Native gaps: none new. Report/block dialogs are driven on screen; the safety
menu inside chat shares the same repository calls and is covered by `chat`.
"""
from __future__ import annotations

import time

from e2e.flows import register
from e2e.lib.api import StepFailed, delete, get, poll, post, status_of
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"
EARLIER_REPORTS = 2


def _items(body) -> list[dict]:
    if isinstance(body, dict):
        body = body.get("items", body.get("data", []))
    return [i for i in (body or []) if isinstance(i, dict)]


def _tradie_list_ids(job_id: int, ho: str) -> set[str]:
    return {str(t.get("tradieId")) for t in _items(get(f"/jobs/{job_id}/tradies", ho))}


def _board_ids(tr: str) -> set[int]:
    board = get("/tradie/available-jobs?pageSize=50", tr)
    return {int(i["id"]) for i in _items(board) if "id" in i}


def _abuse_flags(user_id: str, st: str, known: set[int] = frozenset()) -> list[dict]:
    """Abuse flag rows for the user, ignoring rows from earlier runs (`known` ids).

    Resolving a flag keeps its row, so a re-run on the same fabric would
    otherwise see the previous run's resolved flag as well.
    """
    detail = get(f"/admin/users/{user_id}", st) or {}
    return [f for f in detail.get("flags", []) if f.get("type") == "Abuse" and int(f["id"]) not in known]


def _unblock(ho: str, tradie_id: str) -> None:
    try:
        delete(f"/profile/block/{tradie_id}", ho)
    except StepFailed:
        pass  # nothing to remove (404)


def _resolve_flags(st: str, user_id: str) -> None:
    try:
        post(f"/admin/users/{user_id}/flags/resolve", st)
    except StepFailed:
        pass


def _create_job(ho: str, title: str, **extra) -> int:
    body = post(
        "/jobs",
        ho,
        {
            "title": f"{title} — {int(time.time() * 1000)}",
            "description": "Safety flow fixture job.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            **extra,
        },
    ) or {}
    need(body.get("id") is not None, f"POST /jobs returned no id: {body!r}")
    return int(body["id"])


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")

    post("/profile/availability", tr, {"available": True})
    tradie_id = str((get("/profile", tr) or {}).get("id") or "")
    need(bool(tradie_id), "manifest tradie profile has no id")

    # Leftovers from a failed earlier run would hide the tradie or skew the counter.
    _unblock(ho, tradie_id)
    _resolve_flags(st, tradie_id)
    known_flags = {int(f["id"]) for f in _abuse_flags(tradie_id, st)}

    service_id = int(ctx.manifest.get("serviceId") or 1)
    list_job = _create_job(ho, "E2E safety list", serviceId=service_id, estimatedHours=2)
    board_job = _create_job(
        ho,
        "E2E safety board project",
        jobType="Project",
        budgetMin=800,
        budgetMax=1600,
        scopeNotes="Fixture project for the block-hides-the-board check.",
        openToBoard=True,
    )

    need(tradie_id in _tradie_list_ids(list_job, ho), "tradie missing from the job's tradie list BEFORE the block")
    need(board_job in _board_ids(tr), "board job missing from the tradie's board BEFORE the block")

    for n in range(1, EARLIER_REPORTS + 1):
        post("/profile/report", ho, {"reportedUserId": tradie_id, "reason": f"E2E earlier report {n}"})
    flags = _abuse_flags(tradie_id, st, known_flags)
    need(
        len(flags) == 1 and flags[0].get("counter") == EARLIER_REPORTS and not flags[0].get("thresholdHit"),
        f"expected one open Abuse flag at counter {EARLIER_REPORTS} before recording: {flags!r}",
    )

    return {
        "tradie_id": tradie_id,
        "homeowner_id": str((get("/profile", ho) or {}).get("id") or ""),
        "list_job": str(list_job),
        "board_job": str(board_job),
        "known_flag_ids": ",".join(str(i) for i in sorted(known_flags)),
    }


def _post_asserts(ctx: FlowContext) -> None:
    tradie_id = ctx.data["tradie_id"]
    list_job = int(ctx.data["list_job"])
    board_job = int(ctx.data["board_job"])
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")
    known_flags = {int(i) for i in ctx.data.get("known_flag_ids", "").split(",") if i}

    try:
        blocks = get("/profile/blocks", ho) or []
        need(
            any(b.get("blockedUserId") == tradie_id for b in blocks),
            f"GET /profile/blocks does not list the tradie: {blocks!r}",
        )

        need(tradie_id not in _tradie_list_ids(list_job, ho), "blocked tradie is still in the homeowner's tradie list")
        need(board_job not in _board_ids(tr), "homeowner's board job is still visible to the blocked tradie")

        # A block is never disclosed: the refusal reads like plain unavailability.
        refused = None
        try:
            post(f"/jobs/{list_job}/request", ho, {"tradieId": tradie_id})
        except StepFailed as err:
            refused = str(err)
        need(refused is not None, "direct request to a blocked tradie was accepted")
        need("tradie_unreachable" in refused, f"expected tradie_unreachable, got: {refused}")
        need("block" not in refused.lower(), f"refusal discloses the block: {refused}")

        flags = _abuse_flags(tradie_id, st, known_flags)
        need(len(flags) == 1, f"expected exactly one new Abuse flag row for the tradie: {flags!r}")
        flag = flags[0]
        need(flag.get("counter") == EARLIER_REPORTS + 1, f"Abuse counter should be {EARLIER_REPORTS + 1}: {flag!r}")
        need(flag.get("thresholdHit") is True, f"3 reports should hit the threshold: {flag!r}")
        need(
            "E2E report from the safety flow" in (flag.get("note") or ""),
            f"flag note is missing the on-screen report reason: {flag.get('note')!r}",
        )
        need(flag.get("resolved") is True, f"staff UI should have resolved the flag: {flag!r}")
    finally:
        _unblock(ho, tradie_id)
        _resolve_flags(st, tradie_id)

    # Reversible: with the block gone the fabric is back to normal for later flows.
    poll(
        "tradie back in the tradie list after unblock",
        lambda: tradie_id in _tradie_list_ids(list_job, ho),
        timeout=30,
    )
    poll("board job visible again after unblock", lambda: board_job in _board_ids(tr), timeout=30)

    for job_id in (list_job, board_job):
        try:
            delete(f"/jobs/{job_id}", ho)
        except StepFailed:
            continue
        poll(f"job {job_id} Cancelled", lambda j=job_id: status_of(j, ho) == "Cancelled", timeout=30)


FLOW = register(
    Flow(
        id="safety_blocks_reports",
        title="Safety — report and block a user, effect on lists and the board, staff flag review",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "homeowner_reports_tradie",
            "homeowner_blocks_tradie",
            "tradie_list_hides_blocked",
            "tradie_board_hides_homeowner",
            "admin_flagged_accounts",
            "admin_resolves_flag",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"list_job": "safety_list", "board_job": "safety_board"},
    )
)

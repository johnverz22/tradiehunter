"""Project booking — open project board, suburb masking, one quote per tradie (plan 12 U4.4).

Actors: homeowner + tradie.
Pre-roll verifies suburb masking, invite-only / remote / blocked exclusions,
and stamps the open board window. Tradie quotes from the open board UI without
an invite; homeowner accepts from the quotes screen.
"""
from __future__ import annotations

from decimal import Decimal
import time

from e2e.flows import register
from e2e.lib.api import delete, expect_http_error, get, poll, post, status_of
from e2e.lib.asserts import dec, need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _create_project_job(
    ho: str,
    prefix: str,
    *,
    lat: float = -36.8485,
    lng: float = 174.7633,
    address: str = DEMO_ADDRESS,
    open_to_board: bool = False,
) -> int:
    body = post(
        "/jobs",
        ho,
        {
            "title": f"{prefix} — {int(time.time() * 1000)}",
            "description": "Open board project job.",
            "urgency": "Medium",
            "latitude": lat,
            "longitude": lng,
            "address": address,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": 1200,
            "budgetMax": 2400,
            "scopeNotes": "Open board scope notes.",
            "openToBoard": open_to_board,
        },
    ) or {}
    need("id" in body, f"POST /jobs returned no id: {body!r}")
    return int(body["id"])


def _available_job_ids(token: str) -> dict[int, dict]:
    resp = get("/tradie/available-jobs?pageSize=50", token) or {}
    items = resp.get("items", resp.get("data", resp)) if isinstance(resp, dict) else resp
    if not isinstance(items, list):
        return {}
    return {int(item["id"]): item for item in items if "id" in item}


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr1 = ctx.token("tradie", 0)
    tr2 = ctx.token("tradie", 1)
    tr3 = ctx.token("tradie", 2)

    for tok in (tr1, tr2, tr3):
        post("/profile/availability", tok, {"available": True})

    id3 = (get("/profile", tr3) or {}).get("id")
    need(bool(id3), "tradie 3 has no id")

    job_id = _create_project_job(ho, "OpenBoard", open_to_board=True)
    j = get(f"/jobs/{job_id}", ho) or {}
    need(j.get("openToBoard") is True, f"openToBoard {j.get('openToBoard')!r}, expected True")
    need(bool(j.get("quotesCloseAtUtc")), "quotesCloseAtUtc missing on open board job")

    # Board item is suburb-masked (AvailableJobDto exposes Suburb, never a street address).
    board_item = _available_job_ids(tr1).get(job_id)
    need(board_item is not None, f"open job {job_id} missing from tradie 1 available board")
    need(bool(board_item.get("suburb")), f"board item missing suburb: {board_item!r}")
    need(
        "address" not in board_item and "addressLine1" not in board_item,
        f"board item leaks full address: {board_item!r}",
    )

    # Invite-only & out-of-range jobs must NOT appear on the board.
    invite_only = _create_project_job(ho, "InviteOnly", open_to_board=False)
    need(invite_only not in _available_job_ids(tr2), "invite-only job appeared on board")

    remote = _create_project_job(
        ho,
        "RemoteBoard",
        lat=-46.4132,
        lng=168.3538,
        address="1 Tay Street, Invercargill",
        open_to_board=True,
    )
    need(remote not in _available_job_ids(tr2), "out-of-range open job appeared on board")

    # Blocked tradie cannot see or quote the open board job.
    post("/profile/block", ho, {"blockedUserId": id3})
    try:
        need(job_id not in _available_job_ids(tr3), "blocked tradie sees open board job")
        expect_http_error(
            "blocked tradie cannot quote open board job",
            lambda: post(f"/jobs/{job_id}/quotes", tr3, {"pricingModel": "Fixed", "amount": Decimal("1400"), "scopeSummary": "blocked"}),
        )
    finally:
        try:
            delete(f"/profile/block/{id3}", ho)
        except Exception:  # noqa: BLE001
            pass

    return {"job": str(job_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")
    tr1 = ctx.token("tradie", 0)
    tr2 = ctx.token("tradie", 1)

    # Duplicate quote from tradie 1 rejected; tradie 2 cannot quote once Booked.
    need(status_of(job_id, ho) == "Booked", f"expected Booked, got {status_of(job_id, ho)!r}")
    expect_http_error(
        "duplicate quote from tradie 1 rejected",
        lambda: post(f"/jobs/{job_id}/quotes", tr1, {"pricingModel": "Fixed", "amount": Decimal("1600"), "scopeSummary": "dup"}),
    )
    expect_http_error(
        "quote after Booked rejected",
        lambda: post(f"/jobs/{job_id}/quotes", tr2, {"pricingModel": "Fixed", "amount": Decimal("1700"), "scopeSummary": "late"}),
    )
    need(job_id not in _available_job_ids(tr1), "booked job still listed on tradie 1 available board")


FLOW = register(
    Flow(
        id="booking_project_board",
        title="Project booking — open board, suburb masking, one quote per tradie",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=3, staff=1),
        scenes=("tradie_board_quote", "homeowner_accept_board_quote"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "booking_project_board"},
    )
)

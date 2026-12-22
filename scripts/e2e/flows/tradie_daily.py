"""Tradie daily — availability toggle, earnings, job lists & open-projects board (plan 12 U6.1).

Actor: tradie (single simulator; homeowner + staff tokens used only in pre_roll/post_asserts).
Pre-roll builds the state the flow does not show, through real API routes:
  - A Booked hourly job (direct request accepted) so the dashboard "Today" group,
    the Jobs tab and the booked-job detail have content.
  - A Completed hourly job (full v2 lifecycle + staff-verified receipt) so the
    earnings hero/screen show real server-computed money.
  - An open-board project job near the manifest tradie so
    /tradie/available-jobs lists a card to open.
Scenes (all on the tradie simulator):
  - Sign in -> /tradie dashboard: online switch, weekly net, job groups.
  - Toggle availability off (confirm "Go offline?" sheet) -> paused banner ->
    back on.
  - Earnings screen via the hero "Net this week" amount.
  - Jobs tab: Today/Done/All filters, "Browse" -> available-jobs board ->
    open the board job detail -> open the booked job detail.
  - A new direct request raises the full-screen incoming alert (plan 12 U6.6).
Post-asserts:
  - Booked job still Booked with matchedTradieId == manifest tradie; completed
    job Completed.
  - GET /tradie/earnings returns decimal earnedNet/pendingNet reflecting the
    completed job (pendingNet > 0 all-time, robust to the Monday week boundary).
  - Board job still Requested and listed on GET /tradie/available-jobs.
  - Profile isAvailable is True again (scene toggled back on).
"""
from __future__ import annotations

import time
from decimal import Decimal

from e2e.flows import register
from e2e.lib.api import get, poll, post, status_of, upload_receipt, wait_status
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _create_hourly_job(ho: str, service_id: int, label: str) -> int:
    body = post(
        "/jobs",
        ho,
        {
            "title": f"E2E daily {label} — {int(time.time() * 1000)}",
            "description": "Tradie daily fixture job.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": service_id,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    job_id = body.get("id")
    need(job_id is not None, f"POST /jobs returned no id: {body!r}")
    return int(job_id)


def _book_with_tradie(ho: str, tr: str, tradie_id: str, service_id: int, label: str) -> int:
    """Hourly job -> direct request -> accept -> Booked (v2)."""
    job_id = _create_hourly_job(ho, service_id, label)
    # Presence has a 3-minute grace and the pre-roll is long: stamp it again
    # right before each direct request or OfferService answers tradie_unreachable.
    post("/profile/availability", tr, {"available": True})
    offer = post(f"/jobs/{job_id}/request", ho, {"tradieId": tradie_id}) or {}
    need(offer.get("id") is not None, f"direct request returned no offer: {offer!r}")

    def pending():
        body = get(f"/jobs/{job_id}/offers/pending", tr)
        return body if isinstance(body, dict) and body.get("id") else None

    poll(f"pending offer on job {job_id}", pending, timeout=30)
    post(f"/jobs/{job_id}/offers/{offer['id']}/respond", tr, {"response": "Accepted"})
    wait_status(job_id, ho, "Booked")
    return job_id


def _complete_job(ho: str, tr: str, st: str, job_id: int) -> None:
    """Booked -> InProgress -> AwaitingConfirmation -> AwaitingPayment ->
    PaymentReview -> Completed via real routes (receipt upload is an API step;
    the native photo picker cannot be driven)."""
    post(f"/jobs/{job_id}/check-in", tr)
    wait_status(job_id, ho, "InProgress")
    post(f"/jobs/{job_id}/check-out", tr, {"finalHours": 2})
    wait_status(job_id, ho, "AwaitingConfirmation")
    post(f"/jobs/{job_id}/approve", ho)
    wait_status(job_id, ho, "AwaitingPayment")

    pay = get(f"/jobs/{job_id}/payment", ho) or {}
    pay_id = pay.get("paymentId") or pay.get("id")
    need(pay_id is not None, f"payment for job {job_id} has no id: {pay!r}")
    upload_receipt(job_id, ho)
    wait_status(job_id, ho, "PaymentReview")
    post(f"/admin/payments/{pay_id}/verify", st)
    wait_status(job_id, ho, "Completed")


def _create_board_job(ho: str) -> int:
    body = post(
        "/jobs",
        ho,
        {
            "title": f"E2E daily open project — {int(time.time() * 1000)}",
            "description": "Open board project for the tradie daily flow.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": 800,
            "budgetMax": 1600,
            "scopeNotes": "Bathroom reno — tiles and fixtures.",
            "openToBoard": True,
        },
    ) or {}
    job_id = body.get("id")
    need(job_id is not None, f"POST /jobs (project) returned no id: {body!r}")
    return int(job_id)


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")

    # Stamps availability + LastSeenAtUtc: presence grace for direct requests.
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    service_id = int(ctx.manifest.get("serviceId") or 1)

    booked_job = _book_with_tradie(ho, tr, str(tradie_id), service_id, "booked")
    done_job = _book_with_tradie(ho, tr, str(tradie_id), service_id, "completed")
    _complete_job(ho, tr, st, done_job)
    board_job = _create_board_job(ho)

    # The board job must actually list for this tradie before recording starts.
    board = get("/tradie/available-jobs?pageSize=50", tr) or {}
    items = board.get("items", board.get("data", board)) if isinstance(board, dict) else board
    ids = {int(i["id"]) for i in items if isinstance(i, dict) and "id" in i} if isinstance(items, list) else set()
    need(board_job in ids, f"board job {board_job} missing from /tradie/available-jobs: {items!r}")

    return {
        "booked_job": str(booked_job),
        "done_job": str(done_job),
        "board_job": str(board_job),
        "tradie_id": str(tradie_id),
        "service_id": str(service_id),
    }


def _post_asserts(ctx: FlowContext) -> None:
    booked_job = int(ctx.data["booked_job"])
    done_job = int(ctx.data["done_job"])
    board_job = int(ctx.data["board_job"])
    tradie_id = ctx.data["tradie_id"]
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")

    booked = get(f"/jobs/{booked_job}", ho) or {}
    need(booked.get("status") == "Booked", f"booked job {booked_job} is {booked.get('status')!r}")
    need(booked.get("matchedTradieId") == tradie_id, f"matchedTradieId {booked.get('matchedTradieId')!r} != {tradie_id!r}")

    done = get(f"/jobs/{done_job}", ho) or {}
    need(done.get("status") == "Completed", f"done job {done_job} is {done.get('status')!r}, expected Completed")

    # Earnings are server-computed decimals (Pacific/Auckland Monday-start week).
    # earnedNet covers this week only, so also accept the all-time outstanding
    # balance: the completed job's payout is still pending either way.
    def money(v):
        try:
            return Decimal(str(v))
        except (ArithmeticError, ValueError):
            return None

    def earnings_reflect_job() -> bool:
        e = get("/tradie/earnings", tr) or {}
        earned, pending = money(e.get("earnedNet")), money(e.get("pendingNet"))
        return earned is not None and pending is not None and (earned > 0 or pending > 0)

    poll("earnings reflect the completed job", earnings_reflect_job, timeout=30)
    e = get("/tradie/earnings", tr) or {}
    for field in ("earnedNet", "pendingNet"):
        value = money(e.get(field))
        need(value is not None and value >= 0, f"/tradie/earnings {field} is not a non-negative decimal: {e.get(field)!r}")

    board = get("/tradie/available-jobs?pageSize=50", tr) or {}
    items = board.get("items", board.get("data", board)) if isinstance(board, dict) else board
    ids = {int(i["id"]) for i in items if isinstance(i, dict) and "id" in i} if isinstance(items, list) else set()
    need(board_job in ids, f"board job {board_job} no longer on /tradie/available-jobs")
    need(status_of(board_job, ho) == "Requested", f"board job {board_job} left Requested")

    prof = get("/profile", tr) or {}
    need(prof.get("isAvailable") is True, f"tradie left unavailable after the flow: {prof!r}")


FLOW = register(
    Flow(
        id="tradie_daily",
        native_gaps=(
            "Receipt upload for the pre-rolled completed job goes through the API (Native photo picker cannot be driven by integration_test).",
        ),
        title="Tradie daily — availability toggle, earnings, job lists & open-projects board",
        actors=("tradie",),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "tradie_dashboard_online",
            "tradie_availability_toggle",
            "tradie_earnings",
            "tradie_jobs_filters",
            "tradie_available_jobs_board",
            "tradie_open_booked_job",
            "tradie_incoming_request_alert",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
        job_scenarios={
            "booked_job": "tradie_daily_booked",
            "done_job": "tradie_daily_completed",
            "board_job": "tradie_daily_board",
        },
    )
)

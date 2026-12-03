"""No-show reporting — homeowner reports the tradie, in the app, after the 15-minute window (plan 12 U4.7, D1, R4).

Slow and opt-in (about 17 minutes): the app offers "Report no-show" only once `now > scheduledStartUtc + 15 min`
(ho_booked_screen.dart), so the flow waits for real. It is left out of `--tour` / `--all` and runs on its own:
`python3 scripts/e2e/run.py booking_no_show` (or `--tour --only booking_no_show`). It is the recorded U8.4 time exception.

Pre-roll: an hourly `SpecificDate` job that starts about 2 minutes ahead (create only requires a future start), booked
by a direct request that the tradie accepts, all before the start. The flow never edits the start into the past
(`PUT /jobs/{id}` has no future-date check; a test must not lean on a missing check, D7).
Scenes: the homeowner opens the booked job and the no-show action is absent; waits for start + 15 min + a margin,
reopens it, reports the no-show with "Cancel & refund"; the tradie, watching the same job, sees it end Cancelled.
Not covered (the app has no reason field, only Reassign / Cancel & refund; the tradie-side report is not exercised).
Post-asserts: job Cancelled for both sides, Booked -> Cancelled in the history, one RepeatNoShow flag on the tradie
naming this job, a second report refused, no refund on a v2 job.
"""
from __future__ import annotations

from datetime import datetime, timedelta, timezone
import time

from e2e.flows import register
from e2e.lib.api import expect_http_error, get, poll, post, status_of
from e2e.lib.asserts import need, parse_utc
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"
START_IN_S = 120  # create needs a future start; booking has to finish inside this
NO_SHOW_WINDOW = timedelta(minutes=15)
MARGIN = timedelta(seconds=60)  # covers clock drift between this machine, the API and the simulator
OPT_IN_REASON = "R4: waits 15 minutes after the scheduled start (about 17 minutes in total)"


def _iso_utc(moment: datetime) -> str:
    return moment.astimezone(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def no_show_open_at(scheduled_start: datetime) -> datetime:
    """When the homeowner may report: start + 15 minutes + a margin (the app's gate is strictly after start + 15 min)."""
    return scheduled_start + NO_SHOW_WINDOW + MARGIN


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    tradie_id = (get("/profile", tr) or {}).get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")

    start = datetime.now(timezone.utc) + timedelta(seconds=START_IN_S)
    job = post(
        "/jobs",
        ho,
        {
            "title": f"NoShow — {int(time.time() * 1000)}",
            "description": "Booked job whose tradie never arrives.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": int(ctx.manifest.get("serviceId") or 1),
            "timingPreference": "SpecificDate",
            "scheduledStartUtc": _iso_utc(start),
            "estimatedHours": 2,
        },
    ) or {}
    need("id" in job, f"POST /jobs returned no id: {job!r}")
    job_id = int(job["id"])

    offer = post(f"/jobs/{job_id}/request", ho, {"tradieId": tradie_id}) or {}
    need("id" in offer, f"POST /jobs/{job_id}/request returned no offer id: {offer!r}")
    post(f"/jobs/{job_id}/offers/{offer['id']}/respond", tr, {"response": "Accepted"})
    poll("NoShow job Booked", lambda: status_of(job_id, ho) == "Booked")

    booked = get(f"/jobs/{job_id}", ho) or {}
    scheduled = parse_utc(booked.get("scheduledStartUtc"))
    need(scheduled is not None, f"booked job has no scheduledStartUtc: {booked!r}")
    need(
        datetime.now(timezone.utc) < scheduled,
        f"booking finished after the scheduled start ({scheduled.isoformat()}): the 'action absent' scene would be wrong",
    )
    need(int(booked.get("flowVersion") or 1) >= 2, f"expected a v2 job, got flow {booked.get('flowVersion')!r}")
    return {
        "job": str(job_id),
        "tradie_id": str(tradie_id),
        "scheduled_start_utc": _iso_utc(scheduled),
        "no_show_open_at_utc": _iso_utc(no_show_open_at(scheduled)),
    }


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tradie_id = ctx.data["tradie_id"]
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")

    for who, token in (("homeowner", ho), ("tradie", tr)):
        status = status_of(job_id, token)
        need(status == "Cancelled", f"{who} sees the job as {status!r}, expected Cancelled after the no-show report")

    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    transitions = [(h.get("fromStatus"), h.get("toStatus")) for h in admin_job.get("statusHistory") or []]
    need(("Booked", "Cancelled") in transitions, f"statusHistory {transitions!r} has no Booked -> Cancelled transition")

    flags = [
        f for f in (get(f"/admin/users/{tradie_id}", st) or {}).get("flags", [])
        if f.get("type") == "RepeatNoShow" and not f.get("resolved") and f"job {job_id}" in (f.get("note") or "")
    ]
    need(len(flags) == 1, f"expected one open RepeatNoShow flag on tradie {tradie_id} naming job {job_id}: {flags!r}")

    # Reported once: the job is no longer Booked, so the same report is refused.
    expect_http_error("second no-show report on a cancelled job", lambda: post(f"/jobs/{job_id}/no-show", ho, {"cancelJob": True}))
    need(status_of(job_id, ho) == "Cancelled", "a refused second report changed the job")

    # v2: nothing was paid, so the report must not queue a refund.
    refunds = get("/admin/refunds/pending?page=1&pageSize=100", st) or {}
    items = refunds.get("items", refunds) if isinstance(refunds, dict) else refunds
    need(
        not [r for r in items or [] if r.get("jobId") == job_id],
        f"a v2 no-show queued a refund for job {job_id}",
    )


FLOW = register(
    Flow(
        id="booking_no_show",
        title="No-show — homeowner reports a tradie who never arrived (slow, opt-in)",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=("gate_closed", "wait_for_window", "report_no_show", "tradie_sees_cancelled"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "booking_no_show"},
        timeout_s=45 * 60,
        opt_in=OPT_IN_REASON,
    )
)

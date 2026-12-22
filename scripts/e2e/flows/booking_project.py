"""Project booking — competing quotes, quote sheet, s362F boundary, Declined vs Superseded (plan 12 U4.3).

Actors: homeowner + tradie (tradie simulator submits quotes as tradie 1 and tradie 2;
tradie 3 keeps a pending quote-request offer without quoting so post_asserts verifies
Superseded on pending offers alongside Declined on submitted quotes).

Quote validity (plan 12 U6.7 T8.3, absorbs the journey `quote-settings` scenario, closes O-T3): the pre-roll has
the superadmin set a distinctive `ValidityHours`, so every quote the tradies submit in the scenes is created under
it. The post-asserts require each quote's `validUntilUtc` to be its creation time plus that many hours, change the
setting again and require the existing quotes not to move, then require a quote created afterwards (the s362F
cases) to follow the new value. The original windows go back in the pre-roll on its own failure, in the
post-asserts `finally`, and in the flow's `cleanup` hook (which also runs after a failed scene or a timeout).
Needs the superadmin (FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD; demo seed admin@tradiehunter.nz / Admin1!TH).
"""
from __future__ import annotations

from decimal import Decimal
import time

from e2e.flows import register
from e2e.lib.api import API, expect_http_error, get, http, poll, post, status_of, superadmin_token
from e2e.lib.asserts import dec, need, other_than, quote_validity_hours
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"

# Distinctive validity windows (hours); other_than() keeps each different from the value it replaces.
VALIDITY_DURING_SCENES = 97
VALIDITY_AFTER_BOOKING = 25
# createdAtUtc and validUntilUtc are stamped by separate DateTime.UtcNow calls, so allow a little slack.
VALIDITY_TOLERANCE_HOURS = 5 / 60.0


def _windows(token: str) -> dict:
    body = get("/admin/settings/quotes", token) or {}
    need(
        isinstance(body.get("boardWindowHours"), int) and isinstance(body.get("validityHours"), int),
        f"GET /admin/settings/quotes should return whole-hour windows: {body!r}",
    )
    return body


def _set_windows(sa: str, board: int, validity: int) -> None:
    status, body = http("PUT", f"{API}/admin/settings/quotes", {"boardWindowHours": board, "validityHours": validity}, token=sa)
    need(status == 200, f"could not set the quote windows to {board}/{validity}: HTTP {status} {body!r}")


def _restore_windows(staff: str, board: int, validity: int) -> None:
    """Put the original windows back (a no-op when they already are) and read them back."""
    current = _windows(staff)
    if (current["boardWindowHours"], current["validityHours"]) != (board, validity):
        _set_windows(superadmin_token(), board, validity)
    back = _windows(staff)
    need(
        (back["boardWindowHours"], back["validityHours"]) == (board, validity),
        f"quote windows were not restored: {back!r}, expected {board}/{validity}",
    )


def _quote_validity_is(quote: dict, hours: int, label: str) -> None:
    got = quote_validity_hours(quote)
    need(
        abs(got - hours) <= VALIDITY_TOLERANCE_HOURS,
        f"{label}: validity is {got:.3f} h, expected ~{hours} h under the setting in force when it was created: {quote!r}",
    )


def _create_project_job(
    ho: str,
    prefix: str,
    *,
    budget: tuple[int, int] = (1200, 2400),
) -> int:
    body = post(
        "/jobs",
        ho,
        {
            "title": f"{prefix} — {int(time.time() * 1000)}",
            "description": "Project booking with competing quotes.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": budget[0],
            "budgetMax": budget[1],
            "scopeNotes": "Full project scope with itemised materials and labour.",
        },
    ) or {}
    need("id" in body, f"POST /jobs returned no id: {body!r}")
    return int(body["id"])


def _submit_quote(job_id: int, token: str, amount: Decimal) -> dict:
    return post(
        f"/jobs/{job_id}/quotes",
        token,
        {
            "pricingModel": "Fixed",
            "amount": amount,
            "scopeSummary": f"Fixed quote for {amount}",
        },
    ) or {}


def _prepare_jobs(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr1 = ctx.token("tradie", 0)
    tr2 = ctx.token("tradie", 1)
    tr3 = ctx.token("tradie", 2)

    for tok in (tr1, tr2, tr3):
        post("/profile/availability", tok, {"available": True})

    id1 = (get("/profile", tr1) or {}).get("id")
    id2 = (get("/profile", tr2) or {}).get("id")
    id3 = (get("/profile", tr3) or {}).get("id")
    need(bool(id1) and bool(id2) and bool(id3) and len({id1, id2, id3}) == 3, "need 3 distinct tradie ids")

    job_id = _create_project_job(ho, "ProjectQuotes")
    j = get(f"/jobs/{job_id}", ho) or {}
    need(int(j.get("flowVersion") or 1) >= 2, f"quotes need v2 job, got flow {j.get('flowVersion')!r}")

    # Zero-request precondition: (0, 0) on a fresh Project job.
    zero_id = _create_project_job(ho, "ProjectZeroReq")
    zj = get(f"/jobs/{zero_id}", ho) or {}
    need((zj.get("quotesRequested"), zj.get("quotesReceived")) == (0, 0), f"expected (0, 0) on zero-request project, got {zj!r}")

    # Request quotes from all 3 tradies.
    for tid in (id1, id2, id3):
        post(f"/jobs/{job_id}/request", ho, {"tradieId": tid})

    poll("3 requested, 0 received", lambda: (
        (lambda r: (r.get("quotesRequested"), r.get("quotesReceived")) == (3, 0))(get(f"/jobs/{job_id}", ho) or {})
    ))

    # Tradie view must hide quote counts (null).
    tj = get(f"/jobs/{job_id}", tr1) or {}
    need(tj.get("quotesRequested") is None and tj.get("quotesReceived") is None, "tradie should not see quote counts")

    tr2_p = ctx.persona("tradie", 1)
    return {
        "job": str(job_id),
        "tradie1_id": str(id1),
        "tradie2_id": str(id2),
        "tradie3_id": str(id3),
        "tradie2_email": tr2_p["email"],
        "tradie2_password": tr2_p["password"],
    }


def _assert_validity_unchanged(before: dict, after: dict) -> None:
    need(after == before, f"a settings change moved existing quotes' validUntilUtc: before {before!r}, after {after!r}")


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    sa = superadmin_token()  # fails by name (FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD) before anything changes
    st = ctx.token("staff")
    original = _windows(st)
    board, validity = original["boardWindowHours"], original["validityHours"]
    during = other_than(validity, VALIDITY_DURING_SCENES)
    _set_windows(sa, board, during)
    try:
        need(_windows(st)["validityHours"] == during, f"validity did not change to {during}")
        data = _prepare_jobs(ctx)
    except BaseException:
        _restore_windows(st, board, validity)
        restore_mode(ctx)
        raise
    return {**data, "orig_board": str(board), "orig_validity": str(validity), "validity_during": str(during)}


def _cleanup(ctx: FlowContext) -> None:
    if "orig_board" in ctx.data and "orig_validity" in ctx.data:
        _restore_windows(ctx.token("staff"), int(ctx.data["orig_board"]), int(ctx.data["orig_validity"]))
    restore_mode(ctx)


def _s362f_case(ho: str, tr1: str, id1: str, label: str, amount: Decimal, expect_gate: bool) -> dict:
    case_job = _create_project_job(ho, f"Contract{label}", budget=(1000, int(amount) + 1000))
    post(f"/jobs/{case_job}/request", ho, {"tradieId": id1})
    qid = int(_submit_quote(case_job, tr1, amount)["id"])
    if expect_gate:
        expect_http_error(
            f"{label}: accept without contract confirmation rejected",
            lambda: post(f"/jobs/{case_job}/quotes/{qid}/accept", ho, {"confirmWrittenContract": False}),
        )
        need(status_of(case_job, ho) == "Requested", f"{label}: job left Requested after gate")
        post(f"/jobs/{case_job}/quotes/{qid}/accept", ho, {"confirmWrittenContract": True})
    else:
        post(f"/jobs/{case_job}/quotes/{qid}/accept", ho, {"confirmWrittenContract": False})
    poll(f"{label} Booked", lambda: status_of(case_job, ho) == "Booked")
    need(dec((get(f"/jobs/{case_job}", ho) or {}).get("estimatedTotal")) == amount, f"{label}: estimatedTotal != {amount}")
    created = [q for q in (get(f"/jobs/{case_job}/quotes", ho) or []) if q.get("id") == qid]
    need(len(created) == 1, f"{label}: quote {qid} not listed for job {case_job}")
    return created[0]


def _post_asserts(ctx: FlowContext) -> None:
    board, original = int(ctx.data["orig_board"]), int(ctx.data["orig_validity"])
    try:
        _post_asserts_body(ctx)
    finally:
        try:
            _restore_windows(ctx.token("staff"), board, original)
        except Exception as err:  # noqa: BLE001 - must not mask the real failure; _cleanup tries again
            print(f"    warning: could not restore quote windows: {err}")


def _post_asserts_body(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    tr1_id = ctx.data["tradie1_id"]
    tr2_id = ctx.data["tradie2_id"]
    tr3_id = ctx.data["tradie3_id"]
    ho = ctx.token("homeowner")
    tr1 = ctx.token("tradie", 0)
    tr2 = ctx.token("tradie", 1)
    tr3 = ctx.token("tradie", 2)
    st = ctx.token("staff")

    j = get(f"/jobs/{job_id}", ho) or {}
    need(j.get("status") == "Booked", f"expected Booked, got {j.get('status')!r}")
    need(j.get("matchedTradieId") == tr2_id, f"matchedTradieId {j.get('matchedTradieId')!r} != {tr2_id!r}")
    need(j.get("agreedPricingModel") == "Fixed", f"agreedPricingModel {j.get('agreedPricingModel')!r} != 'Fixed'")
    need(j.get("quotesRequested") is None and j.get("quotesReceived") is None, "counts should be null once Booked")

    # Losing submitted quote -> Declined; winning quote -> Accepted.
    quotes = get(f"/jobs/{job_id}/quotes", ho) or []
    by_tradie = {q.get("tradieId"): q for q in quotes}
    need(by_tradie.get(tr2_id, {}).get("status") == "Accepted", f"winner quote not Accepted: {quotes!r}")
    need(by_tradie.get(tr1_id, {}).get("status") == "Declined", f"loser submitted quote not Declined: {quotes!r}")

    # Validity: both submitted quotes were created under the pre-roll's setting.
    during = int(ctx.data["validity_during"])
    for q in quotes:
        _quote_validity_is(q, during, f"quote {q.get('id')} (tradie {q.get('tradieId')})")
    need(len(quotes) >= 2, f"expected the winner and the loser quote, got {quotes!r}")
    before = {q.get("id"): q.get("validUntilUtc") for q in quotes}

    # Changing the setting is not retroactive: the existing quotes keep the validUntilUtc they were given.
    board = int(ctx.data["orig_board"])
    later = other_than(during, VALIDITY_AFTER_BOOKING)
    _set_windows(superadmin_token(), board, later)
    need(_windows(st)["validityHours"] == later, f"validity did not change to {later}")
    after = {q.get("id"): q.get("validUntilUtc") for q in (get(f"/jobs/{job_id}/quotes", ho) or [])}
    _assert_validity_unchanged(before, after)

    # 13b: pending quote-request offer with no quote -> Superseded.
    admin_job = get(f"/admin/jobs/{job_id}", st) or {}
    offers = admin_job.get("offers") or []
    tr3_offers = [o for o in offers if o.get("tradieId") == tr3_id]
    need(
        any(o.get("response") == "Superseded" for o in tr3_offers),
        f"expected Superseded offer for non-quoting tradie 3 ({tr3_id!r}): {offers!r}",
    )

    # Losing/superseded tradies cannot check in; winner can.
    expect_http_error("declined tradie cannot check in", lambda: post(f"/jobs/{job_id}/check-in", tr1))
    expect_http_error("superseded tradie cannot check in", lambda: post(f"/jobs/{job_id}/check-in", tr3))
    post(f"/jobs/{job_id}/check-in", tr2)
    poll("project job InProgress", lambda: status_of(job_id, ho) == "InProgress")

    # s362F boundary assertions (29,999.99 / 30,000.00 / 45,000.00).
    # A quote created after the change follows the new value (the first case doubles as the proof).
    fresh = _s362f_case(ho, tr1, tr1_id, "JustUnder", Decimal("29999.99"), expect_gate=False)
    _quote_validity_is(fresh, later, "quote created after the setting changed")
    _s362f_case(ho, tr1, tr1_id, "At", Decimal("30000.00"), expect_gate=True)
    _s362f_case(ho, tr1, tr1_id, "Over", Decimal("45000"), expect_gate=True)


FLOW = register(
    Flow(
        id="booking_project",
        title="Project booking — competing quotes, s362F gate, Declined & Superseded",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=3, staff=1),
        scenes=("tradie_submit_quotes", "homeowner_compare_and_accept"),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=_cleanup,
        payment_mode="Platform",
        job_scenarios={"job": "booking_project"},
    )
)

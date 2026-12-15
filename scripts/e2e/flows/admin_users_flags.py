"""Admin users and flags — list, flagged filter, user page, override, deactivate/reactivate, 403 (plan 12 U6.4).

Actors: admin only (staff persona). No simulators.

Story
  1. Staff open Users, search, and see a tradie and a homeowner.
  2. "Flagged accounts only" keeps the reported tradie and drops the clean homeowner.
  3. Staff open the tradie: the Abuse flag reads counter 3 + ThresholdHit, and the "Job suggestions"
     card lists why the tradie is not offered (13b A8 reason codes).
  4. Staff verify the tradie by hand (A4) and remove it again, each with a required reason.
  5. Staff resolve the flag; the flagged filter no longer lists the tradie.
  6. Staff deactivate the tradie (the note is required), the card now says "Account is deactivated."
     (`account_not_active` also covers "not verified", so the scene waits for the message), then reactivate
     with a note.
  7. The public /403 page reads "Access denied".

Throwaway accounts, never the fabric tradie
  Pre-roll registers one tradie and one homeowner through the real signup + OTP routes. The tradie has done
  no setup, so it is unverified (the only state in which "Verify manually" is offered) and not eligible.
  The homeowner files three Abuse reports through POST /profile/report (the backend counts reports per
  reported user, so three hit the threshold, SPECS section 8). Both are deactivated at the end, even when a
  scene fails, so later flows on the same fabric are untouched.

Pre-roll asserts the new `flaggedOnly` filter on GET /admin/users (added with this flow; the web checkbox
used to send a parameter the endpoint ignored). If the API was not rebuilt it fails there, by name.

Post-asserts (API)
  - The tradie is active again and signs in; verified is false and no override remains; the reactivation
    note is stored; the flag is resolved and the flagged filter excludes the tradie.
  - The deactivation note is NOT in any email sent to the tradie (SPECS section 8).
  - Audit rows `user.deactivate`, `user.reactivate`, `user.verify_override`, `user.verify_override_revoke`
    exist for the tradie, with old and new JSON where the service writes both.
  - Eligibility reasons are non-empty with known codes; the card's code is one of them.
  - Override survives a recalculation (A4): override via API, upload an Identity document, reject it, the
    tradie stays verified; revoke then falls back to the Identity document alone (unverified).
  - Own-account deactivation and an empty note are both 400.

Gaps, not worked around
  - There is no way to sign in as a homeowner/tradie to the admin console from here, so the RBAC wall is the
    public /403 page only (the route guard redirects to /login, covered by admin_ops).
  - Warn and Suspend share the confirm dialog with the actions above; they are not driven on screen.
"""
from __future__ import annotations

import json
import time
import urllib.parse

from e2e.flows import register
from e2e.lib.api import (
    API, StepFailed, deactivate_user, get, http, mailhog_messages, post, register_verified_user,
    try_login, upload_credential,
)
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

PASSWORD = "Demo1!TH"
REPORTS = 3
KNOWN_REASON_CODES = {
    "account_not_active", "unavailable", "offline", "no_location", "no_rate_for_service",
    "not_licensed", "no_insurance", "blocked", "out_of_area",
}
DEACTIVATE_NOTE = "E2E users flow: deactivated while reviewing reports"
REACTIVATE_NOTE = "E2E users flow: access restored after review"
OVERRIDE_REASON = "E2E users flow: identity checked by phone"
REVOKE_REASON = "E2E users flow: manual verification no longer needed"


def _q(value: str) -> str:
    return urllib.parse.quote(value, safe="")


def _users(st: str, **params) -> list[dict]:
    query = "&".join(f"{k}={_q(str(v).lower() if isinstance(v, bool) else str(v))}" for k, v in params.items())
    body = get(f"/admin/users?{query}", st) or {}
    return [u for u in body.get("items", []) if isinstance(u, dict)]


def _detail(st: str, user_id: str) -> dict:
    return get(f"/admin/users/{user_id}", st) or {}


def _open_abuse_flags(st: str, user_id: str) -> list[dict]:
    return [f for f in _detail(st, user_id).get("flags", []) if f.get("type") == "Abuse" and not f.get("resolved")]


def _audit_rows(st: str, action: str, entity_id: str) -> list[dict]:
    body = get(f"/admin/audit-logs?action={_q(action)}&pageSize=100", st) or {}
    return [r for r in body.get("items", []) if r.get("action") == action and str(r.get("entityId")) == entity_id]


def _reject_code(st: str) -> str:
    codes = get("/admin/applications/reject-codes", st)
    items = codes.get("items", codes) if isinstance(codes, dict) else codes
    for c in items or []:
        code = c.get("code") if isinstance(c, dict) else c
        if code and code != "other":
            return str(code)
    raise StepFailed(f"GET /admin/applications/reject-codes returned no usable code: {codes!r}")


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    st = ctx.token("staff")
    stamp = int(time.time() * 1000)
    prefix = f"e2e.users.{stamp}"
    tradie_email = f"{prefix}.tr@fixo.test"
    homeowner_email = f"{prefix}.ho@fixo.test"
    _, tradie_id = register_verified_user(tradie_email, PASSWORD, "E2E", "Flagged", "tradie")
    ho_token, homeowner_id = register_verified_user(homeowner_email, PASSWORD, "E2E", "Reporter", "homeowner")

    for n in range(1, REPORTS + 1):
        post("/profile/report", ho_token, {"reportedUserId": tradie_id, "reason": f"E2E users flow report {n}"})
    flags = _open_abuse_flags(st, tradie_id)
    need(
        len(flags) == 1 and flags[0].get("counter") == REPORTS and flags[0].get("thresholdHit") is True,
        f"expected one open Abuse flag at counter {REPORTS} with the threshold hit: {flags!r}",
    )

    # The flaggedOnly filter (added with this flow). A stale API would return both users.
    flagged = {u["id"] for u in _users(st, search=prefix, flaggedOnly=True)}
    everyone = {u["id"] for u in _users(st, search=prefix)}
    need(
        flagged == {tradie_id} and everyone == {tradie_id, homeowner_id},
        "GET /admin/users?flaggedOnly=true must list only the flagged tradie "
        f"(flagged={sorted(flagged)}, all={sorted(everyone)}); restart the API so the flaggedOnly filter is live",
    )

    tradie = _detail(st, tradie_id)
    details = tradie.get("tradieDetails") or {}
    reasons = details.get("eligibilityReasons") or []
    need(tradie.get("isVerified") is False, f"throwaway tradie should start unverified: {tradie.get('isVerified')!r}")
    need(details.get("isOfferable") is False and reasons, f"throwaway tradie should be ineligible with reasons: {details!r}")
    unknown = {r.get("code") for r in reasons} - KNOWN_REASON_CODES
    need(not unknown, f"unknown eligibility reason codes {sorted(unknown)} (known: {sorted(KNOWN_REASON_CODES)})")

    return {
        "prefix": prefix,
        "tradie_email": tradie_email,
        "tradie_id": tradie_id,
        "homeowner_email": homeowner_email,
        "homeowner_id": homeowner_id,
        "reason_code": str(reasons[0]["code"]),
        "reason_message": str(reasons[0].get("message") or ""),
        "deactivate_note": DEACTIVATE_NOTE,
        "reactivate_note": REACTIVATE_NOTE,
        "override_reason": OVERRIDE_REASON,
        "revoke_reason": REVOKE_REASON,
    }


def _post_asserts(ctx: FlowContext) -> None:
    st = ctx.token("staff")
    d = ctx.data
    tradie_id, tradie_email = d["tradie_id"], d["tradie_email"]
    try:
        # Account is back and nothing from the scenes lingers.
        need(try_login(tradie_email, PASSWORD), "tradie cannot sign in after the reactivate scene")
        user = _detail(st, tradie_id)
        need(user.get("isActive") is True, f"tradie should be active again: {user.get('isActive')!r}")
        need(user.get("isVerified") is False, "manual verification was removed on screen; tradie should be unverified")
        details = user.get("tradieDetails") or {}
        need(not details.get("verifiedOverrideAtUtc"), f"override still set after revoke: {details.get('verifiedOverrideAtUtc')!r}")
        need(
            (user.get("reactivation") or {}).get("note") == d["reactivate_note"],
            f"reactivation note not stored: {user.get('reactivation')!r}",
        )
        need(not _open_abuse_flags(st, tradie_id), "the Abuse flag should be resolved after the resolve scene")
        need(
            tradie_id not in {u["id"] for u in _users(st, search=d["prefix"], flaggedOnly=True)},
            "flagged filter still lists the tradie after the flag was resolved",
        )

        # The note stays in the audit log and on the user page; it is never emailed (SPECS section 8).
        for subject, text in mailhog_messages(tradie_email):
            need(
                DEACTIVATE_NOTE not in text and REACTIVATE_NOTE not in text,
                f"a staff note leaked into an email to the tradie: {subject!r}",
            )

        # Audit trail.
        deact = _audit_rows(st, "user.deactivate", tradie_id)
        need(deact and DEACTIVATE_NOTE in json.dumps(deact[0].get("newValues")), f"user.deactivate audit row missing the note: {deact[:1]!r}")
        react = _audit_rows(st, "user.reactivate", tradie_id)
        need(react and REACTIVATE_NOTE in json.dumps(react[0].get("newValues")), f"user.reactivate audit row missing the note: {react[:1]!r}")
        ovr = _audit_rows(st, "user.verify_override", tradie_id)
        need(ovr, "no user.verify_override audit row")
        need(ovr[0].get("oldValues") and ovr[0].get("newValues"), f"override audit row must carry old and new JSON: {ovr[0]!r}")
        need(OVERRIDE_REASON in json.dumps(ovr[0].get("newValues")), "override audit row is missing the reason")
        need(_audit_rows(st, "user.verify_override_revoke", tradie_id), "no user.verify_override_revoke audit row")

        # Guard rails: empty note and own account are both 400.
        staff_id = str(ctx.persona("staff").get("userId") or (get("/profile", st) or {}).get("id") or "")
        need(bool(staff_id), "cannot determine the staff user id")
        status, _ = http("POST", f"{API}/admin/users/{tradie_id}/deactivate", {"reason": "  "}, token=st)
        need(status == 400, f"deactivate with a blank note should be 400, got {status}")
        status, _ = http("POST", f"{API}/admin/users/{staff_id}/deactivate", {"reason": "self"}, token=st)
        need(status == 400, f"deactivating your own account should be 400, got {status}")

        # Override survives a recalculation (A4): reject the Identity document, tradie stays verified.
        tr_token = try_login(tradie_email, PASSWORD)
        uid = _q(tradie_id)
        post(f"/admin/applications/{uid}/verify-override", st, {"reason": OVERRIDE_REASON})
        cred_id = upload_credential(tr_token, "identity.png", "Identity")
        post(f"/admin/credentials/{cred_id}/review", st, {"status": "Rejected", "rejectReasonCode": _reject_code(st)})
        need(_detail(st, tradie_id).get("isVerified") is True, "a rejected Identity document removed a manual verification")
        post(f"/admin/applications/{uid}/verify-override/revoke", st, {"reason": REVOKE_REASON})
        need(
            _detail(st, tradie_id).get("isVerified") is False,
            "after revoke the tradie should follow the Identity document alone (rejected = unverified)",
        )
    finally:
        for user_id in (tradie_id, d["homeowner_id"]):
            deactivate_user(user_id, st, reason="admin_users_flags flow cleanup")


FLOW = register(
    Flow(
        id="admin_users_flags",
        native_gaps=(
            "Identity document is uploaded through the API (native file picker).",
        ),
        title="Admin — users list, flagged filter, flags, manual verification, deactivate / reactivate",
        actors=("admin",),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=1),
        scenes=(
            "users_list",
            "flagged_filter",
            "user_detail",
            "verify_override",
            "resolve_flags",
            "deactivate",
            "reactivate",
            "rbac_403",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
    )
)

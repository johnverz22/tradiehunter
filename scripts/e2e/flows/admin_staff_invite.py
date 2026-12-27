"""Admin staff invite — superadmin invites a throwaway staff member, who activates through the page and signs in (plan 12 U6.4, U6.7 T8.2).

Actors: admin only (the superadmin, then the new staff member, on the web console). The persona staff token
is used only for lookups and cleanup. No simulators.

Pre-roll (real API routes only)
  - Fails by name (FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD) if the superadmin cannot sign in.
  - The superadmin invites `e2e.staff.<stamp>@fixo.test` (never the persona staff) by `POST /admin/staff/invite`.
    There is no invite screen in `web/src`, so the invite is an API step; the scenes say so on screen.
  - The invite token is read from MailHog (`mailhog_wait` + `invite_token_from`). The email's activation link
    must point at `/staff/activate` (the page the console now has); anything else fails the pre-roll.
  - The new account is inactive and cannot sign in before it is accepted, and both sign-in routes
    (`/auth/login`, `/auth/admin-login`) answer 401 `invite_pending` with the pending-invite message.

Story (web console)
  1. invite_pending: the superadmin signs in and finds the invited account in Users: role Staff, Inactive.
  2. signin_before_accept: the invited email cannot sign in yet; the alert says the invite has not been accepted.
  3. accept_invite: the new staff member opens `/staff/activate?token=...` (path taken from the email), a
     confirmation that does not match is refused, then the matching password activates the account and the
     page links back to /login.
  4. staff_signin: the new staff member signs in on the web and reaches /dashboard.
  5. staff_role_limits: in Settings, the Quotes card is read-only: only a Superadmin may change it.

Cleanup: the throwaway is deactivated with a reason by the post-asserts `finally`, by the web module if a scene
fails (post-asserts do not run then), and by the pre-roll if it fails after the invite.

Post-asserts (API)
  - Before accept the account was inactive and could not sign in (recorded by the pre-roll); after accept it can.
  - Audit: one `staff.invite` row (actor: the superadmin, entity: the new user, role Staff) and one
    `staff.activate` row (actor and entity: the new user).
  - The token is single use: a second set-password with it is 400.
  - As the new staff: `PUT /admin/settings/quotes` is 403 and changes nothing; `POST /admin/staff/invite` is 403.
  - As the superadmin: inviting the same (now active) email is 409; an invalid email is 400.
  - After cleanup the account is inactive and cannot sign in.

Gaps, recorded, not worked around
  - No staff invite screen in `web/src`. MVP.md and SPECS.md section 1 require only the API
    (`POST /api/admin/staff/invite`, Superadmin only, 24 h token), so the invite step is API-only.
  - The 24 h token expiry is not waited for (R6).
"""
from __future__ import annotations

import re
import time

from e2e.flows import register
from e2e.lib.api import (
    API,
    deactivate_user,
    get,
    http,
    invite_token_from,
    mailhog_wait,
    superadmin_token,
    try_login,
)
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

INVITE_SUBJECT = "invited to the TradieHunter admin panel"
ACTIVATE_PATH = "/staff/activate"  # the page the invite email links to
PENDING_CODE = "invite_pending"
PENDING_MESSAGE = "This invite hasn't been accepted yet. Use the link in your invite email."
STAFF_ROLE = 2  # UserRole.Staff (serialised as a number)
DEACTIVATE_REASON = "admin_staff_invite cleanup: throwaway staff account"


def staff_identity(stamp: int) -> dict[str, str]:
    """Throwaway staff email and a password that meets the Identity rules (upper, lower, digit, symbol, 8+)."""
    return {
        "email": f"e2e.staff.{stamp}@fixo.test",
        "password": f"E2e!Staff{stamp % 1_000_000:06d}",
        "first": "E2E",
        "last": f"Staff {stamp % 10_000:04d}",
    }


def activation_path(body: str) -> str:
    """Path of the activation link in the invite email (`/staff/activate`), or '' when there is none."""
    m = re.search(r"https?://[^/\s\"'<>]+(/[^?\s\"'<>]*)\?token=", body)
    return m.group(1) if m else ""


def _invite(sa: str, email: str, first: str, last: str, role: int = STAFF_ROLE):
    return http(
        "POST", f"{API}/admin/staff/invite",
        {"email": email, "firstName": first, "lastName": last, "role": role}, token=sa,
    )


def _user_id(st: str, email: str) -> str:
    body = get(f"/admin/users?search={email}&pageSize=20", st) or {}
    hits = [u for u in body.get("items", []) if str(u.get("email", "")).lower() == email.lower()]
    need(len(hits) == 1, f"expected one user {email} in /admin/users, found {len(hits)}")
    return str(hits[0]["id"])


def pending_invite_refusal(status: int, body: object) -> str | None:
    """None when a sign-in answer is the pending-invite refusal (401, code and message), else what was wrong."""
    if status != 401:
        return f"expected 401, got {status}: {body!r}"
    code = body.get("code") if isinstance(body, dict) else None
    message = body.get("message") if isinstance(body, dict) else None
    if code != PENDING_CODE:
        return f"expected code {PENDING_CODE!r}, got {code!r}"
    if message != PENDING_MESSAGE:
        return f"expected message {PENDING_MESSAGE!r}, got {message!r}"
    return None


def audit_rows(sa: str, action: str, user_id: str) -> list[dict]:
    """Audit rows for `action` whose entity is `user_id` (the audit route filters by action; page size 100)."""
    body = get(f"/admin/audit-logs?action={action}&pageSize=100", sa) or {}
    return [r for r in body.get("items", []) if str(r.get("entityId")) == user_id]


def assert_invite_audit(sa: str, user_id: str, email: str) -> None:
    """Plan 12 D5: inviting and activating each write exactly one audit row, with the right actor."""
    invites = audit_rows(sa, "staff.invite", user_id)
    need(len(invites) == 1, f"expected one staff.invite audit row for {email}, found {len(invites)}")
    need(invites[0].get("entityType") == "ApplicationUser", f"staff.invite entity type is {invites[0].get('entityType')!r}")
    need(invites[0].get("userId") not in (None, "", user_id), "staff.invite actor should be the superadmin, not the invitee")
    new_values = str(invites[0].get("newValues") or "")
    need(email in new_values and "Staff" in new_values, f"staff.invite row should carry the email and role: {new_values[:160]!r}")
    activations = audit_rows(sa, "staff.activate", user_id)
    need(len(activations) == 1, f"expected one staff.activate audit row for {email}, found {len(activations)}")
    need(activations[0].get("userId") == user_id, "staff.activate actor should be the invitee")


def _cleanup(sa: str, st: str, user_id: str, email: str, password: str) -> None:
    # P2.7: only a Superadmin may deactivate staff accounts — the persona staff
    # token gets 403 here, which `http` swallows, leaving the throwaway active.
    deactivate_user(user_id, sa, reason=DEACTIVATE_REASON)
    detail = get(f"/admin/users/{user_id}", st) or {}
    need(detail.get("isActive") is False, f"throwaway staff {email} is still active after cleanup")
    need(try_login(email, password) is None, f"throwaway staff {email} can still sign in after cleanup")


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    st = ctx.token("staff")
    sa = superadmin_token()  # fails by name before any scene runs
    who = staff_identity(int(time.time() * 1000))

    status, body = _invite(sa, who["email"], who["first"], who["last"])
    need(status == 200, f"superadmin POST /admin/staff/invite should be 200, got {status}: {body!r}")
    user_id = ""
    try:
        user_id = _user_id(st, who["email"])
        detail = get(f"/admin/users/{user_id}", st) or {}
        need(detail.get("role") == "Staff", f"invited account role is {detail.get('role')!r}, expected Staff")
        need(detail.get("isActive") is False, "invited account must stay inactive until the invite is accepted")
        need(try_login(who["email"], who["password"]) is None, "invited account could sign in before accepting")
        for route in ("/auth/login", "/auth/admin-login"):
            status, body = http("POST", f"{API}{route}", {"email": who["email"], "password": who["password"]})
            wrong = pending_invite_refusal(status, body)
            need(wrong is None, f"POST {route} for a pending invite: {wrong}")

        email_text = mailhog_wait(who["email"], INVITE_SUBJECT)
        token = invite_token_from(email_text)
        path = activation_path(email_text)
        need(path == ACTIVATE_PATH, f"the invite email should link to {ACTIVATE_PATH}, it links to {path or '(no link)'}")
    except Exception:
        if user_id:  # pre-roll failures skip post-asserts: never leave the throwaway behind
            deactivate_user(user_id, sa, reason=DEACTIVATE_REASON)
        raise

    return {
        "staff_email": who["email"],
        "staff_password": who["password"],
        "staff_user_id": user_id,
        "invite_token": token,
        "activation_path": path,
        "deactivate_reason": DEACTIVATE_REASON,
    }


def _post_asserts(ctx: FlowContext) -> None:
    st = ctx.token("staff")
    sa = superadmin_token()
    d = ctx.data
    email, password, user_id = d["staff_email"], d["staff_password"], d["staff_user_id"]
    try:
        new_token = try_login(email, password)
        need(new_token, f"{email} cannot sign in after accepting the invite")
        detail = get(f"/admin/users/{user_id}", st) or {}
        need(detail.get("isActive") is True, f"{email} is not active after accepting the invite")

        status, _ = http(
            "POST", f"{API}/admin/staff/set-password",
            {"email": email, "token": d["invite_token"], "newPassword": password + "x"},
        )
        need(status == 400, f"reusing the invite token should be 400, got {status}")
        need(try_login(email, password), "a refused token reuse changed the new staff password")

        # Role limits as the new staff member.
        quotes = get("/admin/settings/quotes", new_token) or {}
        need("boardWindowHours" in quotes, f"new staff cannot read quote settings: {quotes!r}")
        status, _ = http("PUT", f"{API}/admin/settings/quotes", {
            "boardWindowHours": quotes["boardWindowHours"], "validityHours": quotes["validityHours"],
        }, token=new_token)
        need(status == 403, f"new staff PUT /admin/settings/quotes should be 403, got {status}")
        need((get("/admin/settings/quotes", st) or {}) == quotes, "a refused staff save changed the quote windows")
        status, _ = _invite(new_token, f"e2e.staff.never.{int(time.time())}@fixo.test", "E2E", "Never")
        need(status == 403, f"new staff POST /admin/staff/invite should be 403, got {status}")

        # Superadmin contracts.
        status, _ = _invite(sa, email, "E2E", "Again")
        need(status == 409, f"inviting an active account again should be 409, got {status}")
        status, _ = _invite(sa, "not-an-email", "E2E", "Bad")
        need(status == 400, f"inviting an invalid email should be 400, got {status}")

        # Audit (plan 12 D5): the invite and the activation each left one row.
        assert_invite_audit(sa, user_id, email)
    finally:
        _cleanup(sa, st, user_id, email, password)


FLOW = register(
    Flow(
        id="admin_staff_invite",
        title="Admin — superadmin invites staff, invite accepted, new staff signs in, role limits",
        actors=("admin",),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=1),
        scenes=(
            "invite_pending",
            "signin_before_accept",
            "accept_invite",
            "staff_signin",
            "staff_role_limits",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
    )
)

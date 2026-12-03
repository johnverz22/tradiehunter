"""Admin staff invite — superadmin invites a throwaway staff member, who activates and signs in (plan 12 U6.4).

Actors: admin only (the superadmin, then the new staff member, on the web console). The persona staff token
is used only for lookups and cleanup. No simulators.

Pre-roll (real API routes only)
  - Fails by name (FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD) if the superadmin cannot sign in.
  - The superadmin invites `e2e.staff.<stamp>@fixo.test` (never the persona staff) by `POST /admin/staff/invite`.
    There is no invite screen in `web/src`, so the invite is an API step; the scenes say so on screen.
  - The invite token is read from MailHog (`mailhog_wait` + `invite_token_from`), and the activation link path
    is recorded. The new account is inactive and cannot sign in before it is accepted.

Story (web console)
  1. invite_pending: the superadmin signs in and finds the invited account in Users: role Staff, Inactive.
  2. signin_before_accept: the invited email cannot sign in yet (the form shows an alert, stays on /login).
  3. accept_invite: the invite is accepted through `POST /admin/staff/set-password` with the emailed token.
     No set-password page exists (docs require only the API, see Gaps); the caption says so.
  4. staff_signin: the new staff member signs in on the web and reaches /dashboard.
  5. staff_role_limits: in Settings, the Quotes card refuses a save: only a Superadmin may change it.

Cleanup: the throwaway is deactivated with a reason by the post-asserts `finally`, by the web module if a scene
fails (post-asserts do not run then), and by the pre-roll if it fails after the invite.

Post-asserts (API)
  - Before accept the account was inactive and could not sign in (recorded by the pre-roll); after accept it can.
  - The token is single use: a second set-password with it is 400.
  - As the new staff: `PUT /admin/settings/quotes` is 403 and changes nothing; `POST /admin/staff/invite` is 403.
  - As the superadmin: inviting the same (now active) email is 409; an invalid email is 400.
  - After cleanup the account is inactive and cannot sign in.

Gaps, recorded, not worked around
  - No staff invite screen and no set-password page in `web/src`. MVP.md and SPECS.md section 1 require only
    the API (`POST /api/admin/staff/invite`, Superadmin only, 24 h token), so the accept step is API-only.
  - The invite email's activation link points at `/staff/activate?token=...` on the frontend base URL, a route the
    web console does not have: a real invitee following the link lands on a missing page. Recorded in plan 12.
  - Inviting writes no audit row (`InviteStaffAsync` has no audit call; SPECS' audited actions do not list
    invites). The flow looks for one and records its absence as a run note, never a failure.
  - Before accept, sign-in answers "Account is deactivated.", which misdescribes a pending invite.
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
    """Path of the activation link in the invite email (`/staff/activate` today), or '' when there is none."""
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


def _cleanup(st: str, user_id: str, email: str, password: str) -> None:
    deactivate_user(user_id, st, reason=DEACTIVATE_REASON)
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

        email_text = mailhog_wait(who["email"], INVITE_SUBJECT)
        token = invite_token_from(email_text)
        path = activation_path(email_text)
    except Exception:
        if user_id:  # pre-roll failures skip post-asserts: never leave the throwaway behind
            deactivate_user(user_id, st, reason=DEACTIVATE_REASON)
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

        # Gaps: reported, never failures.
        audit = get("/admin/audit-logs?pageSize=100", sa) or {}
        if not [r for r in audit.get("items", []) if str(r.get("entityId")) == user_id]:
            ctx.show.add_note("admin", "no audit row for the staff invite (InviteStaffAsync writes none)")
        path = d.get("activation_path") or ""
        ctx.show.add_note(
            "admin",
            f"invite email links to {path or '(no link)'}; web/src has no such page, accept step was API-only",
        )
    finally:
        _cleanup(st, user_id, email, password)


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

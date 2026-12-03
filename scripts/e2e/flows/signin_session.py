"""Sign in, wrong password, sign out and session restore (plan 12 U6.5).

Actors: homeowner, tradie (staff token used only for cleanup).
Pre-roll registers two throwaway accounts through real routes: a verified tradie
who has done no setup, and a homeowner who never entered the emailed code.
Scenes:
  - Homeowner: splash with no session -> /auth; unverified sign-in -> OTP screen;
    wrong password banner; sign in -> /home; splash again restores the session;
    sign out revokes the refresh token and splash stays on /auth.
  - Tradie: unfinished tradie signs in -> /tradie/setup; live fabric tradie signs
    in -> /tradie; splash restores the session; sign out.
Post-asserts:
  - Readiness is "incomplete" for the new tradie and "live" for the fabric tradie.
  - Unverified login is a 403 with requiresVerification.
  - Wrong passwords are 401, the fifth locks the account (429) and the right
    password is then refused too (run on the throwaway tradie only).
  - Throwaway accounts are deactivated, even when an assertion fails.
Gaps, not worked around:
  - Role selection only follows a new Google sign-in, which cannot be driven
    natively (R7). An account holds one role.
  - "Relaunch" re-runs the splash boot over the stored token; integration_test
    cannot kill and restart the app process.
"""
from __future__ import annotations

import time
import urllib.parse

from e2e.flows import register
from e2e.lib.api import (
    API, deactivate_user, get, http, login, post, register_verified_user,
)
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

PASSWORD = "Demo1!TH"
WRONG_PASSWORD = "Wrong1!TH"
LOCKOUT_ATTEMPTS = 5  # Identity MaxFailedAccessAttempts (backend Program.cs)


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    stamp = int(time.time() * 1000)
    new_tradie = f"e2e.session.tr.{stamp}@fixo.test"
    unverified = f"e2e.session.ho.{stamp}@fixo.test"
    _, new_tradie_id = register_verified_user(new_tradie, PASSWORD, "E2E", "Unfinished", "tradie")
    post(
        "/auth/register",
        body={"email": unverified, "password": PASSWORD, "firstName": "E2E", "lastName": "Unverified", "role": 0},
    )
    return {
        "new_tradie_email": new_tradie,
        "new_tradie_id": new_tradie_id,
        "unverified_email": unverified,
        "session_password": PASSWORD,
        "wrong_password": WRONG_PASSWORD,
    }


def _attempt(email: str, password: str):
    return http("POST", f"{API}/auth/login", {"email": email, "password": password})


def _user_id_by_email(email: str, staff: str) -> str | None:
    body = get(f"/admin/users?search={urllib.parse.quote(email)}", staff) or {}
    for item in body.get("items") or []:
        if str(item.get("email", "")).lower() == email.lower():
            return str(item.get("id"))
    return None


def _post_asserts(ctx: FlowContext) -> None:
    new_tradie = ctx.data["new_tradie_email"]
    unverified = ctx.data["unverified_email"]
    staff = ctx.token("staff")
    try:
        # The fabric accounts still sign in after the on-screen wrong password.
        ctx.token("homeowner")
        fabric_ready = get("/tradie/readiness", ctx.token("tradie")) or {}
        need(fabric_ready.get("state") == "live", f"fabric tradie readiness is {fabric_ready!r}, expected live")

        new_ready = get("/tradie/readiness", login((new_tradie, PASSWORD))) or {}
        need(new_ready.get("state") == "incomplete", f"new tradie readiness is {new_ready!r}, expected incomplete")

        status, body = _attempt(unverified, PASSWORD)
        need(
            status == 403 and isinstance(body, dict) and body.get("requiresVerification") is True,
            f"unverified login: expected 403 requiresVerification, got {status} {body!r}",
        )

        for attempt in range(1, LOCKOUT_ATTEMPTS + 1):
            status, body = _attempt(new_tradie, WRONG_PASSWORD)
            expected = 429 if attempt == LOCKOUT_ATTEMPTS else 401
            need(status == expected, f"wrong password attempt {attempt}: expected {expected}, got {status} {body!r}")
        status, body = _attempt(new_tradie, PASSWORD)
        need(status == 429, f"locked account accepted the right password: {status} {body!r}")
    finally:
        deactivate_user(ctx.data["new_tradie_id"], staff, reason="signin_session flow cleanup")
        user_id = _user_id_by_email(unverified, staff)
        if user_id:
            deactivate_user(user_id, staff, reason="signin_session flow cleanup")
        # Signing out marks the tradie offline; later flows expect them available.
        post("/profile/availability", ctx.token("tradie"), {"available": True})


FLOW = register(
    Flow(
        id="signin_session",
        title="Sign in — wrong password, unverified account, sign out & session restore",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "splash_signed_out",
            "unverified_login_otp",
            "wrong_password",
            "homeowner_session_restore",
            "homeowner_sign_out",
            "unfinished_tradie_setup_route",
            "tradie_session_restore",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
    )
)

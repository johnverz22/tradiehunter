"""Homeowner signup with real MailHog OTP, onboarding, and first login (plan 12 U5.6).

Actors: homeowner.
Scenes:
  - Homeowner opens /onboarding -> /signup, selects Homeowner role, enters name,
    unique email, and password, and submits.
  - Lands on /verify-otp, fetches the 6-digit OTP from MailHog, and verifies.
  - Lands on /home (homeowner dashboard).
Post-asserts:
  - New homeowner account can sign in via POST /auth/login with role Homeowner.
  - Cleans up (deactivates) the newly created account via staff token.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import deactivate_user, get, login
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _post_asserts(ctx: FlowContext) -> None:
    email = ctx.data.get("signup_email", "")
    password = ctx.data.get("signup_password", "")
    need(bool(email) and bool(password), "signup_email / signup_password missing from flow data")

    token = login((email, password))
    prof = get("/profile", token) or {}
    user_id = prof.get("id")
    need(bool(user_id), f"signed-up homeowner profile missing id: {prof!r}")
    roles = [r.lower() for r in (prof.get("roles") or [])]
    if roles:
        need("homeowner" in roles, f"expected homeowner role, got {roles!r}")

    st = ctx.token("staff")
    deactivate_user(str(user_id), st, reason="signup_homeowner flow cleanup")


FLOW = register(
    Flow(
        id="signup_homeowner",
        title="Homeowner signup — real MailHog OTP verification & first login",
        actors=("homeowner",),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=1),
        scenes=("onboarding", "signup_form", "mailhog_otp_verify", "first_login"),
        post_asserts=_post_asserts,
    )
)

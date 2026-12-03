"""Tradie signup with real MailHog OTP and 13b readiness routing (plan 12 U5.6).

Actors: tradie.
Scenes:
  - Tradie opens /signup, selects Tradie role, enters name, unique email, and
    password, and submits.
  - Lands on /verify-otp, fetches the 6-digit OTP from MailHog, and verifies.
  - Asserts 13b S1/S2 readiness routing: incomplete tradie lands on /tradie/setup.
Post-asserts:
  - New tradie account signs in via POST /auth/login.
  - GET /tradie/readiness reports state == "incomplete".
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
    need(bool(user_id), f"signed-up tradie profile missing id: {prof!r}")

    readiness = get("/tradie/readiness", token) or {}
    need(
        readiness.get("state") == "incomplete",
        f"expected new tradie readiness 'incomplete', got {readiness!r}",
    )

    st = ctx.token("staff")
    deactivate_user(str(user_id), st, reason="signup_tradie flow cleanup")


FLOW = register(
    Flow(
        id="signup_tradie",
        title="Tradie signup — real MailHog OTP & 13b readiness routing",
        actors=("tradie",),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=1),
        scenes=("signup_form_tradie", "mailhog_otp_verify", "readiness_setup_route"),
        post_asserts=_post_asserts,
    )
)

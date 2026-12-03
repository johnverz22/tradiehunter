"""Tradie profile setup checklist and 4-step wizard flow (plan 12 U3.3).

Actor: tradie (single simulator; staff token used only in post_asserts cleanup).
Pre-roll registers and OTP-verifies a fresh incomplete tradie account so the
shared manifest tradie stays live for other flows, and asserts that
GET /tradie/readiness reports `incomplete`.

Scenes (13b S1-S7):
  - Sign in -> lands on /tradie/setup checklist (`incomplete`).
  - Step 0 (Work area & Hours): negative unplaceable address (422 address_not_found)
    saves nothing, then valid address + hours saves and returns to checklist.
  - Step 1 (Trades & rates): GST hint visible, tick/untick/re-tick clears rate box,
    saves and returns to checklist.
  - Step 2 (Credentials): native file picker gap noted, Identity doc uploaded via API.
  - Step 3 (Payout & Business/GST): bank details, business name, GST switch ->
    checklist shows `waiting_for_review` and "Go to home" -> /tradie dashboard;
    "Not verified yet" banner routes back to /tradie/setup.
"""
from __future__ import annotations

import time

from e2e.flows import register
from e2e.lib.api import deactivate_user, get, login, register_verified_user
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

FRESH_PASSWORD = "Test1!TradieSetup"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    email = f"e2e.setup.{int(time.time() * 1000)}@tradiehunter.nz"
    token, user_id = register_verified_user(
        email=email,
        password=FRESH_PASSWORD,
        first_name="Setup",
        last_name="Tradie",
        role="tradie",
    )
    readiness = get("/tradie/readiness", token) or {}
    need(
        readiness.get("state") == "incomplete",
        f"fresh tradie readiness expected 'incomplete', got {readiness!r}",
    )
    return {
        "tradie_email": email,
        "tradie_password": FRESH_PASSWORD,
        "tradie_user_id": user_id,
    }


def _post_asserts(ctx: FlowContext) -> None:
    email = ctx.data["tradie_email"]
    password = ctx.data["tradie_password"]
    user_id = ctx.data["tradie_user_id"]
    staff_token = ctx.token("staff")

    try:
        tr_token = login((email, password))
        readiness = get("/tradie/readiness", tr_token) or {}
        need(
            readiness.get("state") == "waiting_for_review",
            f"expected readiness 'waiting_for_review' after setup, got {readiness!r}",
        )
        prof = get("/profile", tr_token) or {}
        need(bool(prof.get("address")), f"expected non-empty address after setup: {prof!r}")
        need(
            prof.get("isGstRegistered") is True,
            f"expected isGstRegistered=True after setup: {prof!r}",
        )
        need(
            bool(prof.get("businessName")),
            f"expected businessName set after setup: {prof!r}",
        )
    finally:
        deactivate_user(user_id, staff_token, reason="tradie_profile_setup cleanup")


FLOW = register(
    Flow(
        id="tradie_profile_setup",
        native_gaps=(
            "Identity document is uploaded through the API (native file picker).",
        ),
        uses_linz=True,
        title="Tradie profile setup — checklist, 1-step edits, GST hint & geocode gate",
        actors=("tradie",),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=1),
        scenes=(
            "setup_checklist",
            "work_area_and_hours",
            "trades_and_rates",
            "credentials_upload",
            "payout_and_gst",
            "dashboard_banner",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
    )
)

"""Profile and settings for both roles (plan 12 U6.5, 13b S4-S6).

Actors: homeowner, tradie.
Pre-roll records what the scenes change so post-asserts can put it back.
Scenes:
  - Homeowner: edits the phone number, picks Dark in Settings, reads the Region
    sheet, switches dark mode off on Profile, opens the jobs list from
    "Payments and receipts", opens their own public profile.
  - Tradie: edits the phone number, opens their public profile from the Rating
    row, opens the one-step screens from "Services and rates" and "Credentials",
    changes Monday's start time, saves a business name, then saves with the box
    empty and sees the stored name kept.
Post-asserts:
  - Both phone numbers are stored; the tradie's bank account is still checked.
  - Monday starts at 09:00 and the other days are unchanged.
  - The business name survived the empty save.
  - Public profiles carry no email, phone, address or bank details.
  - Original values are restored, even when an assertion fails (a business name
    that was never set is restored as empty text; the API cannot null it).
Gaps, not worked around:
  - Homeowners have no in-app link to their own public profile; it is opened by
    route.
  - The Settings notifications switch is device-local with no backend value.
"""
from __future__ import annotations

import json
import time

from e2e.flows import register
from e2e.lib.api import expect_http_error, get, post, _request
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

MONDAY = 1
NEW_START = "09:00:00"
PRIVATE_FIELDS = ("email", "phoneNumber", "address", "bankAccountName", "bankAccountNumber")


def _identity(profile: dict) -> dict:
    return {k: profile.get(k) for k in ("firstName", "lastName", "phoneNumber")}


def _slots(schedule) -> dict[int, tuple[str, str]]:
    return {int(s["weekday"]): (s["startTime"], s["endTime"]) for s in schedule or []}


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = get("/profile", ctx.token("homeowner")) or {}
    tr = get("/profile", ctx.token("tradie")) or {}
    schedule = get("/tradie/schedule", ctx.token("tradie")) or []
    monday = _slots(schedule).get(MONDAY)
    need(monday is not None, f"fabric tradie has no Monday hours: {schedule!r}")
    need(monday[0] != NEW_START, "Monday already starts at 09:00; a previous run was not restored")

    stamp = int(time.time()) % 1_000_000
    return {
        "homeowner_phone": f"+6421{stamp:06d}",
        "tradie_phone": f"+6422{stamp:06d}",
        "business_name": f"E2E Settings Plumbing {stamp}",
        "original_homeowner": json.dumps(_identity(ho)),
        "original_tradie": json.dumps({**_identity(tr), "businessName": tr.get("businessName") or ""}),
        "original_schedule": json.dumps(schedule),
    }


def _post_asserts(ctx: FlowContext) -> None:
    ho_token, tr_token = ctx.token("homeowner"), ctx.token("tradie")
    original_schedule = json.loads(ctx.data["original_schedule"])
    try:
        ho = get("/profile", ho_token) or {}
        tr = get("/profile", tr_token) or {}
        need(ho.get("phoneNumber") == ctx.data["homeowner_phone"], f"homeowner phone not saved: {ho.get('phoneNumber')!r}")
        need(tr.get("phoneNumber") == ctx.data["tradie_phone"], f"tradie phone not saved: {tr.get('phoneNumber')!r}")
        need(tr.get("businessName") == ctx.data["business_name"], f"business name not kept: {tr.get('businessName')!r}")
        need(tr.get("bankAccountVerified") is True, "unchanged bank account lost its staff check")

        before, after = _slots(original_schedule), _slots(get("/tradie/schedule", tr_token))
        expected = {**before, MONDAY: (NEW_START, before[MONDAY][1])}
        need(after == expected, f"weekly hours: expected {expected!r}, got {after!r}")

        # P2.4: public profiles require sign-in and only exist for active
        # tradies — a homeowner id is a 404, a tradie must not leak privates.
        expect_http_error(
            f"public profile for homeowner {ho['id']}",
            lambda: get(f"/profile/{ho['id']}", ho_token),
        )
        public = get(f"/profile/{tr['id']}", ho_token) or {}
        leaked = [f for f in PRIVATE_FIELDS if public.get(f)]
        need(not leaked, f"public profile {tr['id']} exposes {leaked}")
    finally:
        _request("PUT", "/profile", ho_token, json.loads(ctx.data["original_homeowner"]))
        _request("PUT", "/profile", tr_token, json.loads(ctx.data["original_tradie"]))
        post("/tradie/schedule", tr_token, {"schedule": original_schedule})


FLOW = register(
    Flow(
        id="profile_settings",
        title="Profile & settings — edit details, theme, public profile & one-step edits",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "homeowner_edit_details",
            "homeowner_theme_and_region",
            "homeowner_jobs_list",
            "homeowner_public_profile",
            "tradie_edit_details",
            "tradie_public_profile",
            "tradie_one_step_edits",
            "tradie_edit_hours",
            "tradie_business_name_kept",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        native_gaps=("Homeowners have no in-app link to their own public profile; opened by route.",),
    )
)

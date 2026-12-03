"""Tradie verification — Applications queue, claim/take-over, 13b rules & re-submit (plan 12 U3.3).

Actors: tradie + admin.
Pre-roll:
  1. Registers & OTP-verifies a fresh tradie with profile, hours, rates, and payout
     complete so only credential + bank verification remain.
  2. Uploads Identity, License, and Insurance documents via API (native picker gap).
  3. Asserts 13b API validation rules:
     - Approving a License without board/number/expiry returns 400.
     - Rejecting with `other` and no note returns 400.
  4. Has staff[1] claim the application and asserts staff[0] gets 409 on claim.
Scenes:
  - Admin opens /applications -> Review -> Take over -> approves Identity (verified),
    approves License (board, number, future expiry), rejects Insurance with code only.
  - Tradie sees Rejected Insurance wording on /tradie/onboarding?step=2 and re-submits
    Insurance via API.
  - Admin reloads -> approves Insurance with expiry -> checks bank account ->
    tradie sees `You are live` on /tradie/setup.
"""
from __future__ import annotations

import time
import urllib.parse

from e2e.flows import register
from e2e.lib.api import (
    API, deactivate_user, get, http, login, post, register_verified_user,
    upload_credential,
)
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"
FRESH_PASSWORD = "Test1!TradieVerify"


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    st0 = ctx.token("staff", 0)
    st1 = ctx.token("staff", 1)

    email = f"e2e.verify.{int(time.time() * 1000)}@tradiehunter.nz"
    tr_token, user_id = register_verified_user(
        email=email,
        password=FRESH_PASSWORD,
        first_name="Verify",
        last_name="Tradie",
        role="tradie",
    )

    service_id = int(ctx.manifest.get("serviceId") or 1)
    trade_type = str(ctx.manifest.get("tradeType") or "Plumber")

    # Complete profile + payout + schedule + service rate so readiness is waiting_for_review.
    http(
        "PUT",
        f"{API}/profile",
        {
            "firstName": "Verify",
            "lastName": "Tradie",
            "address": DEMO_ADDRESS,
            "latitude": -36.8485,
            "longitude": 174.7633,
            "serviceRadiusKm": 25,
            "tradeType": trade_type,
            "hourlyRate": 95,
            "bankAccountName": "Verify Tradie",
            "bankAccountNumber": "01-0123-0765432-00",
            "businessName": "Verify Plumbing Ltd",
        },
        token=tr_token,
    )
    slots = [{"weekday": d, "startTime": "08:00:00", "endTime": "18:00:00"} for d in range(7)]
    post("/tradie/schedule", tr_token, {"schedule": slots})
    post(
        "/tradie/rates",
        tr_token,
        {"rates": [{"serviceId": service_id, "hourlyRate": 95}]},
    )

    # Upload Identity, License, Insurance via API (native file picker gap).
    upload_credential(tr_token, "identity.png", "Identity")
    lic_id = upload_credential(tr_token, "licence.png", "License")
    ins_id = upload_credential(tr_token, "insurance.png", "Insurance")

    # 13b A1: bare License approval without board/number/expiry is 400.
    st_code, _ = http(
        "POST",
        f"{API}/admin/credentials/{lic_id}/review",
        {"status": "Approved"},
        token=st0,
    )
    need(st_code == 400, f"expected 400 on bare License approval, got {st_code}")

    # 13b A13: reject code `other` without note is 400.
    st_code, _ = http(
        "POST",
        f"{API}/admin/credentials/{ins_id}/review",
        {"status": "Rejected", "rejectReasonCode": "other"},
        token=st0,
    )
    need(st_code == 400, f"expected 400 on reject `other` without note, got {st_code}")

    # 13b A3: staff[1] claims; staff[0] gets 409 when trying to claim.
    quoted_uid = urllib.parse.quote(user_id)
    post(f"/admin/applications/{quoted_uid}/claim", st1, {})
    st_code, _ = http(
        "POST",
        f"{API}/admin/applications/{quoted_uid}/claim",
        {},
        token=st0,
    )
    need(st_code == 409, f"expected 409 when another staff holds claim, got {st_code}")

    return {
        "tradie_email": email,
        "tradie_password": FRESH_PASSWORD,
        "tradie_user_id": user_id,
    }


def _post_asserts(ctx: FlowContext) -> None:
    email = ctx.data["tradie_email"]
    password = ctx.data["tradie_password"]
    user_id = ctx.data["tradie_user_id"]
    staff_token = ctx.token("staff", 0)

    try:
        tr_token = login((email, password))
        prof = get("/profile", tr_token) or {}
        need(prof.get("isVerified") is True, f"expected isVerified=True after Identity approval: {prof!r}")

        readiness = get("/tradie/readiness", tr_token) or {}
        need(
            readiness.get("state") == "live",
            f"expected readiness 'live' after full verification, got {readiness!r}",
        )
    finally:
        deactivate_user(user_id, staff_token, reason="tradie_verification cleanup")


FLOW = register(
    Flow(
        id="tradie_verification",
        native_gaps=(
            "Identity, licence and insurance documents are uploaded through the API (native file picker).",
        ),
        title="Tradie verification — Applications queue, claim/take-over, licence/insurance & reject codes",
        actors=("tradie", "admin"),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=2),
        scenes=(
            "applications_queue",
            "take_over_and_review",
            "tradie_resubmit",
            "approve_and_verify_bank",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
    )
)

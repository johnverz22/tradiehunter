"""13b eligibility gates: service requirements, admin eligibility card, and matching exclusion (plan 12 U5.7).

Actors: homeowner + tradie + admin.
Personas: 1 homeowner + 2 tradies + 1 staff.
Pre-roll:
  - Saves original requirements of the target service (Tap Repair) so post_asserts
    always restores them in a finally block (R11: global setting).
  - Ensures tradie[0] is available & eligible, and rejects tradie[1]'s Insurance
    credential so tradie[1] is ineligible while the service requires insurance.
Scenes:
  - Admin opens /settings/services, edits the service, enables "Needs insurance" on
    the target service, and saves; then opens /users/:tradie2Id to inspect the
    Suggestion eligibility card reason.
  - Homeowner searches / posts for the target service: tradie[0] is eligible and
    tradie[1] is absent from quick match / tradie list / open board.
  - Tradie[1] re-submits & admin approves Insurance -> tradie[1] becomes eligible.
Post-asserts:
  - Asserts tradie[1] had eligibilityReasons when missing insurance and 0 reasons
    once approved; restores original service requirements in finally.
"""
from __future__ import annotations

import json

from e2e.flows import register
from e2e.lib.api import _request, get, post, upload_credential
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _pick_target_service(ctx: FlowContext, st: str) -> dict:
    """The service the fabric tradies actually rate (manifest serviceId).

    Eligibility reasons are computed per *rated* service, so gating any other
    service leaves every tradie offerable and the admin card shows no reason.
    """
    services = get("/admin/services", st) or []
    need(bool(services), "GET /admin/services returned empty list")
    want = int(ctx.manifest.get("serviceId") or 1)
    for s in services:
        if int(s.get("id") or -1) == want:
            return s
    for s in services:
        if "tap" in (s.get("name") or "").lower():
            return s
    return services[0]


def _has_approved_insurance(st: str, user_id: str) -> bool:
    app = get(f"/admin/applications/{user_id}", st) or {}
    return any(
        (c.get("type") or "").lower() == "insurance" and c.get("status") == "Approved"
        for c in app.get("credentials") or []
    )


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    tr0 = ctx.token("tradie", 0)
    tr1 = ctx.token("tradie", 1)
    st = ctx.token("staff")

    post("/profile/availability", tr0, {"available": True})
    post("/profile/availability", tr1, {"available": True})

    prof0 = get("/profile", tr0) or {}
    prof1 = get("/profile", tr1) or {}
    t0_id = str(prof0.get("id") or "")
    t1_id = str(prof1.get("id") or "")
    need(bool(t0_id) and bool(t1_id), "manifest tradies missing ids")

    svc = _pick_target_service(ctx, st)
    orig_req = {
        "requiresLicence": bool(svc.get("requiresLicence")),
        "licenceBoard": svc.get("licenceBoard"),
        "requiresInsurance": bool(svc.get("requiresInsurance")),
    }

    # Ensure tradie[1] has no active approved Insurance by rejecting its Insurance
    # credential if one exists, so enabling RequiresInsurance excludes tradie[1].
    app1 = get(f"/admin/applications/{t1_id}", st) or {}
    for cred in app1.get("credentials") or []:
        if (cred.get("type") or "").lower() == "insurance" and cred.get("status") == "Approved":
            post(
                f"/admin/credentials/{cred['id']}/review",
                st,
                {"status": "Rejected", "rejectReasonCode": "expired"},
            )

    # The gate must split the two tradies, so tradie[0] needs an approved
    # Insurance certificate even when the service did not require one at
    # provisioning time (the fabric only uploads Insurance on demand).
    if not _has_approved_insurance(st, t0_id):
        cred_id = upload_credential(tr0, "insurance_ok.png", "Insurance")
        post(
            f"/admin/credentials/{cred_id}/review",
            st,
            {"status": "Approved", "licenceExpiresOn": "2029-12-31"},
        )

    return {
        "tradie0_id": t0_id,
        "tradie1_id": t1_id,
        "service_id": str(svc["id"]),
        "service_name": str(svc["name"]),
        "orig_req_json": json.dumps(orig_req),
    }


def _post_asserts(ctx: FlowContext) -> None:
    st = ctx.token("staff")
    tr1 = ctx.token("tradie", 1)
    svc_id = int(ctx.data["service_id"])
    t1_id = ctx.data["tradie1_id"]
    orig_req = json.loads(ctx.data["orig_req_json"])

    try:
        # Approve a fresh Insurance credential for tradie[1] and verify eligibility clears.
        cred_id = upload_credential(tr1, "insurance_ok.png", "Insurance")
        post(
            f"/admin/credentials/{cred_id}/review",
            st,
            {"status": "Approved", "licenceExpiresOn": "2029-12-31"},
        )
        detail = get(f"/admin/users/{t1_id}", st) or {}
        reasons = detail.get("eligibilityReasons") or []
        need(
            not any(r.get("code") in ("no_insurance", "insurance_expired") for r in reasons),
            f"tradie[1] still has insurance eligibility reason after approval: {reasons!r}",
        )
    finally:
        # Always restore the global service requirements (R11).
        _request("PUT", f"/admin/services/{svc_id}/requirements", token=st, body=orig_req)


FLOW = register(
    Flow(
        id="eligibility_gates",
        native_gaps=(
            "Insurance documents are uploaded through the API (native file picker).",
        ),
        title="13b eligibility gates — service requirements, admin card & matching exclusion",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=2, staff=1),
        scenes=(
            "admin_set_service_requirements",
            "admin_inspect_ineligible_tradie",
            "homeowner_verify_eligible_tradie",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
    )
)

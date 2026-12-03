"""Notifications — in-app inbox, push deep links and the staff bell (plan 12 U6.2).

Actors: homeowner + tradie + admin.

Native gap (documented, not worked around): the simulators run with
FIXO_DISABLE_PUSH=true and the inbox is client-side only (FCM-fed, no backend
inbox endpoint, see notification_center.dart). The mobile scenes therefore feed
the inbox through the SAME production code the foreground FCM handler uses
(`ThNotification.fromRemote`) and resolve taps through the SAME production
router (`routeForMessage`), with payloads shaped exactly as the backend sends
them and carrying REAL job ids created in pre-roll. Only the FCM transport is
synthetic. The two real backend signals are asserted here instead:
  - staff bell: GET /api/admin/notifications rows written by real events
    (a credential upload), then the admin browser opens the bell and follows
    the row to the entity;
  - no_tradie_available: the homeowner fallback email and exactly one staff
    alert email in MailHog (no device token on personas, so push falls back).

Pre-roll (real API routes):
  - Project job with a tradie quote submitted (real `quote_submitted` payload id).
  - Remote (Invercargill) job nobody can serve -> held open (13b R3).
  - Tradie uploads an Insurance document -> staff notification row (N4.4).
Time-gated (R6): licence_expiring / licence_expired reminders are not waited
for; the tradie scene checks only the routing contract for those types.
"""
from __future__ import annotations

import time
from decimal import Decimal

from e2e.flows import register
from e2e.flows.booking_hourly_no_match_hold import (
    _has_homeowner_no_tradie_email,
    _mailhog_staff_alert_count,
)
from e2e.lib.api import delete, get, poll, post, status_of, upload_credential
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _staff_rows(st: str) -> list[dict]:
    body = get("/admin/notifications?limit=50", st) or {}
    items = body.get("items") if isinstance(body, dict) else body
    return [i for i in (items or []) if isinstance(i, dict)]


def _create_quoted_project(ho: str, tr: str, tradie_id: str) -> int:
    body = post(
        "/jobs",
        ho,
        {
            "title": f"E2E notifications quote — {int(time.time() * 1000)}",
            "description": "Project job so a real quote lands for the homeowner.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": 1200,
            "budgetMax": 2400,
            "scopeNotes": "Notification deep-link fixture.",
        },
    ) or {}
    need("id" in body, f"POST /jobs returned no id: {body!r}")
    job_id = int(body["id"])
    post(f"/jobs/{job_id}/request", ho, {"tradieId": tradie_id})
    quote = post(
        f"/jobs/{job_id}/quotes",
        tr,
        {"pricingModel": "Fixed", "amount": Decimal("1500.00"), "scopeSummary": "Fixed quote for 1500.00"},
    ) or {}
    need(quote.get("id") is not None, f"quote submit returned no id: {quote!r}")
    return job_id


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    ho = ctx.token("homeowner")
    tr = ctx.token("tradie")
    st = ctx.token("staff")

    post("/profile/availability", tr, {"available": True})
    tradie_id = (get("/profile", tr) or {}).get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    service_id = int(ctx.manifest.get("serviceId") or 1)

    quote_job = _create_quoted_project(ho, tr, str(tradie_id))

    # Remote job: no eligible tradie, so the job is held open (13b R3).
    hold = post(
        "/jobs",
        ho,
        {
            "title": "Notifications hold — Invercargill",
            "description": "Remote job with no eligible tradies nearby.",
            "urgency": "Medium",
            "latitude": -46.4132,
            "longitude": 168.3538,
            "address": "1 Tay Street, Invercargill",
            "serviceId": service_id,
            "timingPreference": "Flexible",
            "estimatedHours": 2,
        },
    ) or {}
    need(hold.get("id") is not None, f"POST /jobs (hold) returned no id: {hold!r}")
    hold_job = int(hold["id"])
    # Trigger matching so MatchingService exhausts -> NoTradieAvailable + staff alert.
    post(f"/jobs/{hold_job}/match", ho)

    # Tradie document upload -> persisted staff notification (plan 09 N4.4).
    cred_id = upload_credential(tr, "e2e-notifications-insurance.png", "Insurance")
    poll(
        "staff notification row for the credential upload",
        lambda: any(r.get("entityType") == "credential" and not r.get("readUtc") for r in _staff_rows(st)),
        timeout=30,
    )
    unread_before = (get("/admin/notifications?limit=50", st) or {}).get("unreadCount")
    need(isinstance(unread_before, int) and unread_before >= 1, f"staff unreadCount should be >= 1, got {unread_before!r}")

    return {
        "quote_job": str(quote_job),
        "hold_job": str(hold_job),
        "cred_id": str(cred_id),
        "staff_unread_before": str(unread_before),
    }


def _post_asserts(ctx: FlowContext) -> None:
    hold_job = int(ctx.data["hold_job"])
    ho_email = ctx.persona("homeowner").get("email")
    st_email = ctx.persona("staff").get("email")
    st = ctx.token("staff")

    # Real no_tradie_available signals (R3): homeowner fallback email + one staff alert.
    poll("homeowner no_tradie_available email", lambda: _has_homeowner_no_tradie_email(ho_email), timeout=90)
    poll("staff no-match alert email", lambda: _mailhog_staff_alert_count(st_email, hold_job) >= 1, timeout=90)
    count = _mailhog_staff_alert_count(st_email, hold_job)
    need(count == 1, f"expected exactly 1 staff alert email for job {hold_job}, got {count}")

    # The admin scene opened the bell row for the credential upload: it must now be read.
    rows = _staff_rows(st)
    cred_rows = [r for r in rows if r.get("entityType") == "credential"]
    need(bool(cred_rows), "no credential staff-notification row found after the flow")
    need(any(r.get("readUtc") for r in cred_rows), f"credential bell row was not marked read: {cred_rows!r}")

    # Clean up the held remote job so it never lingers on the board.
    ho = ctx.token("homeowner")
    delete(f"/jobs/{hold_job}", ho)
    poll("held job Cancelled", lambda: status_of(hold_job, ho) == "Cancelled", timeout=30)


FLOW = register(
    Flow(
        id="notifications",
        native_gaps=(
            "Insurance document is uploaded through the API (native file picker).",
            "Simulators run with FIXO_DISABLE_PUSH; the inbox is fed with backend-shaped payloads instead of a real push.",
        ),
        title="Notifications — inbox, push deep links (quote, no tradie, licence) and staff bell",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "homeowner_inbox_filters",
            "homeowner_quote_deep_link",
            "homeowner_no_tradie_deep_link",
            "tradie_licence_deep_link",
            "admin_bell_opens_credential",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"quote_job": "notifications_quote", "hold_job": "notifications_hold"},
    )
)

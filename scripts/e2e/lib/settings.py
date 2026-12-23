"""Payment & fee settings helpers for E2E flows (plan 15 E1.2, E2.1).

All writes go through GET/PUT /api/admin/settings/payments using the superadmin
token, snapshotting the previous state so `payment_mode` and `restore_mode`
restore it idempotently even when a flow fails.
"""
from __future__ import annotations

import json
from contextlib import contextmanager
from decimal import Decimal
from typing import Any, Iterator

from . import api

_SETTINGS_KEY = "_saved_payment_settings"

_ALIASES = {
    "mode": "mode",
    "homeowner_percent": "homeownerPercent",
    "homeownerPercent": "homeownerPercent",
    "tradie_percent": "tradiePercent",
    "tradiePercent": "tradiePercent",
    "trial_active": "trialActive",
    "trialActive": "trialActive",
    "period_day": "periodDay",
    "periodDay": "periodDay",
    "due_days": "dueDays",
    "dueDays": "dueDays",
    "auto_confirm_hours": "autoConfirmHours",
    "autoConfirmHours": "autoConfirmHours",
    "account_name": "accountName",
    "accountName": "accountName",
    "account_number": "accountNumber",
    "accountNumber": "accountNumber",
    "reference_format": "referenceFormat",
    "referenceFormat": "referenceFormat",
}


def get_payment_settings(token: str | None = None) -> dict[str, Any]:
    """Read current payment settings (defaults applied server-side where unset)."""
    tok = token or api.superadmin_token()
    return dict(api.get("/admin/settings/payments", tok) or {})


def set_payment_settings(token: str | None = None, **changes: Any) -> dict[str, Any]:
    """Merge `changes` into current payment settings and PUT /admin/settings/payments."""
    tok = token or api.superadmin_token()
    current = get_payment_settings(tok)
    if not changes:
        return current
    merged = dict(current)
    for k, v in changes.items():
        dto_key = _ALIASES.get(k)
        if dto_key is None:
            raise ValueError(f"unknown payment setting key: {k!r}")
        merged[dto_key] = v
    return dict(api.put("/admin/settings/payments", tok, merged) or {})


@contextmanager
def payment_mode(mode: str, **overrides: Any) -> Iterator[dict[str, Any]]:
    """Snapshot payment settings, switch to `mode` (+ overrides), and restore on exit."""
    tok = api.superadmin_token()
    original = get_payment_settings(tok)
    try:
        updated = set_payment_settings(token=tok, mode=mode, **overrides)
        yield updated
    finally:
        api.put("/admin/settings/payments", tok, original)


def pin_mode(ctx, mode: str, **overrides: Any) -> dict[str, Any]:
    """Snapshot current settings into `ctx.data` and switch to `mode` (+ overrides)."""
    tok = api.superadmin_token()
    if _SETTINGS_KEY not in ctx.data:
        original = get_payment_settings(tok)
        ctx.data[_SETTINGS_KEY] = json.dumps(original, default=api._json_default)
    return set_payment_settings(token=tok, mode=mode, **overrides)


def pin_platform(ctx) -> dict[str, Any]:
    """Pin Payments.Mode to Platform for the duration of the flow."""
    return pin_mode(ctx, "Platform")


def restore_mode(ctx) -> None:
    """Idempotently restore payment settings saved by `pin_mode` / `pin_platform`."""
    raw = ctx.data.get(_SETTINGS_KEY)
    if not raw:
        return
    original = json.loads(raw, parse_float=Decimal)
    tok = api.superadmin_token()
    api.put("/admin/settings/payments", tok, original)
    ctx.data.pop(_SETTINGS_KEY, None)


# ── P14: staff verification (Verification.AdminEnabled) ──────────────────────

def pin_staff_verification(on: bool = True) -> dict[str, Any] | None:
    """Set the staff-verification switch. Returns the earlier settings, or None if unreachable.

    The existing flows expect staff to approve credentials and licensed jobs to start without a homeowner
    check, so the runner turns the switch on for a run. Never raises: an API without the endpoint behaves
    that way already.
    """
    try:
        tok = api.superadmin_token()
        original = dict(api.get("/admin/settings/verification", tok) or {})
        if original.get("adminEnabled") != on:
            api.put("/admin/settings/verification", tok, {**original, "adminEnabled": on})
        return original
    except Exception as err:  # noqa: BLE001
        print(f"warn: could not set staff verification: {err}")
        return None


def restore_staff_verification(original: dict[str, Any] | None) -> None:
    """Put back what `pin_staff_verification` returned. Never raises."""
    if not original:
        return
    try:
        api.put("/admin/settings/verification", api.superadmin_token(), original)
    except Exception as err:  # noqa: BLE001
        print(f"warn: could not restore staff verification: {err}")

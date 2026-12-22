"""Admin operations — sign-in guard, quote settings (staff read-only, superadmin writes), overdue payments, audit log (plan 12 U6.4).

Actors: admin only (staff persona, then the superadmin for one scene). No simulators.

Story
  1. A browser with no session that opens /dashboard is sent to /login (login_guard).
  2. Wrong credentials are refused and the form stays on /login (login_rejected).
  3. Staff sign in, open Settings, see the "Quotes" card with the effective windows. Saving a changed
     value is refused: only a Superadmin may change them (quote_settings_staff).
  4. The superadmin signs in, changes both windows, saves, reloads and sees them kept. A value of 0 and
     a value of 721 are stopped by the form with the range message. The original values are put back
     (quote_settings_superadmin).
  5. Overdue payments opens without an error (overdue_payments).
  6. The audit log, filtered to `settings.quotes.update`, lists the superadmin's change; "View diff" shows the
     before and after values (audit_log).

Quote windows are a GLOBAL setting (R11). The pre-roll captures the originals, the web scene restores them
in a `finally` (so a failed scene cannot leave them changed), and the post-asserts check and restore again.

Post-asserts (API)
  - Windows equal the originals again (restored even when an assert before it fails).
  - Staff may read the quote settings (200) and may not change them (403), and the refused save changed nothing.
  - The superadmin gets 400 for 0 and for 721 (the server enforces the same range as the form).
  - An audit row `settings.quotes.update` carries old and new JSON with the values the scene saved.
  - `GET /admin/payments/overdue` has the paged shape; every row has a job id and a decimal amount.
  - A `service.update` audit row (13b D1) is looked for. It is written by `eligibility_gates`, not here:
    when the stack has none, that is a run note, never a failure.

Gaps, not worked around
  - Overdue payments are time-gated (R6); the flow shows the page and asserts the contract, it never waits.
  - The same-browser guard can only prove the redirect, not the cookie lifetime.
"""
from __future__ import annotations

import json
from decimal import Decimal

from e2e.flows import register
from e2e.lib.api import API, get, http, superadmin_token
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds
from e2e.lib.settings import pin_platform, restore_mode

QUOTE_AUDIT_ACTION = "settings.quotes.update"
SERVICE_AUDIT_ACTION = "service.update"
WRONG_PASSWORD = "Wrong!Pass1"


def _other_than(current: int, preferred: int) -> int:
    """A valid window value that differs from `current` (so a save is a real change)."""
    return preferred if current != preferred else preferred + 1


def _quote_settings(token: str) -> dict:
    body = get("/admin/settings/quotes", token) or {}
    need(
        isinstance(body.get("boardWindowHours"), int) and isinstance(body.get("validityHours"), int),
        f"GET /admin/settings/quotes should return whole-hour windows: {body!r}",
    )
    return body


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    pin_platform(ctx)
    st = ctx.token("staff")
    superadmin_token()  # fails by name (FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD) before any scene runs
    original = _quote_settings(st)
    board, validity = original["boardWindowHours"], original["validityHours"]
    return {
        "orig_board": board,
        "orig_validity": validity,
        "new_board": _other_than(board, 48),
        "new_validity": _other_than(validity, 96),
        "staff_board": _other_than(board, 50),
        "wrong_password": WRONG_PASSWORD,
        "audit_action": QUOTE_AUDIT_ACTION,
    }


def _restore(sa: str, board: int, validity: int) -> None:
    status, _ = http("PUT", f"{API}/admin/settings/quotes", {"boardWindowHours": board, "validityHours": validity}, token=sa)
    need(status == 200, f"could not restore the quote windows to {board}/{validity}: HTTP {status}")


def _audit_rows(token: str, action: str) -> list[dict]:
    body = get(f"/admin/audit-logs?action={action}&pageSize=100", token) or {}
    return [r for r in body.get("items", []) if r.get("action") == action]


def _post_asserts(ctx: FlowContext) -> None:
    st = ctx.token("staff")
    sa = superadmin_token()
    d = ctx.data
    orig_board, orig_validity = int(d["orig_board"]), int(d["orig_validity"])
    new_board, new_validity = int(d["new_board"]), int(d["new_validity"])
    try:
        # Staff read, staff cannot write, and the refused save changed nothing.
        current = _quote_settings(st)
        status, _ = http("PUT", f"{API}/admin/settings/quotes", {"boardWindowHours": int(d["staff_board"]), "validityHours": orig_validity}, token=st)
        need(status == 403, f"staff PUT /admin/settings/quotes should be 403, got {status}")
        need(_quote_settings(st) == current, "a refused staff save changed the quote windows")

        # The server enforces the range the form shows (1 to 720).
        for bad in (0, 721):
            status, _ = http("PUT", f"{API}/admin/settings/quotes", {"boardWindowHours": bad, "validityHours": orig_validity}, token=sa)
            need(status == 400, f"superadmin PUT with a window of {bad} should be 400, got {status}")
        need(_quote_settings(st) == current, "a rejected out-of-range save changed the quote windows")

        # Audit trail of the superadmin's change: old and new JSON with the values the scene used.
        rows = _audit_rows(sa, QUOTE_AUDIT_ACTION)
        need(rows, f"no {QUOTE_AUDIT_ACTION} audit row after the superadmin saved new windows")
        mine = [
            r for r in rows
            if str(new_board) in json.dumps(r.get("newValues")) and str(new_validity) in json.dumps(r.get("newValues"))
        ]
        need(mine, f"no {QUOTE_AUDIT_ACTION} audit row carries the saved windows {new_board}/{new_validity}: {rows[:2]!r}")
        need(mine[0].get("oldValues") and mine[0].get("newValues"), f"audit row must carry old and new JSON: {mine[0]!r}")
        need(
            "boardwindowhours" in json.dumps(mine[0]["newValues"]).lower(),
            f"audit new values do not name the board window: {mine[0]['newValues']!r}",
        )

        # Overdue payments: paged shape, decimal amounts (time-gated, so rows may be empty).
        overdue = get("/admin/payments/overdue?pageSize=100", st) or {}
        need(isinstance(overdue.get("items"), list), f"overdue payments should be a paged result: {overdue!r}")
        for row in overdue["items"]:
            need(row.get("jobId") is not None, f"overdue row without a job id: {row!r}")
            need(isinstance(row.get("amount"), (Decimal, int)), f"overdue amount should be a decimal, got {row.get('amount')!r}")

        # D1: service requirement edits are audited by eligibility_gates; absence is a note, not a failure.
        if not _audit_rows(sa, SERVICE_AUDIT_ACTION):
            ctx.show.add_note("admin", f"no {SERVICE_AUDIT_ACTION} audit row on this stack (run eligibility_gates to produce one)")
    finally:
        # Always leave the global setting as found, even when an assert above failed.
        _restore(sa, orig_board, orig_validity)
        back = _quote_settings(st)
        need(
            (back["boardWindowHours"], back["validityHours"]) == (orig_board, orig_validity),
            f"quote windows were not restored: {back!r}",
        )


FLOW = register(
    Flow(
        id="admin_ops",
        title="Admin — sign-in guard, quote settings (staff vs superadmin), overdue payments, audit log",
        actors=("admin",),
        personas=PersonaNeeds(homeowners=0, tradies=0, staff=1),
        scenes=(
            "login_guard",
            "login_rejected",
            "quote_settings_staff",
            "quote_settings_superadmin",
            "overdue_payments",
            "audit_log",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        cleanup=restore_mode,
        payment_mode="Platform",
    )
)

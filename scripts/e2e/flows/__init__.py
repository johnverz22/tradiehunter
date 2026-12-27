"""Flow registry and tour ordering (plan 12 U2.1, section 4.4)."""
from __future__ import annotations

import importlib
from pathlib import Path
from typing import Sequence

from e2e.lib.flow import Flow

# Contracted tour order from docs/todos/12_e2e_flow_unification_plan.md section 4.4.
TOUR_ORDER: tuple[str, ...] = (
    "signup_homeowner",
    "signup_tradie",
    "signin_session",
    "tradie_profile_setup",
    "tradie_verification",
    "eligibility_gates",
    "homeowner_search",
    "booking_hourly_direct",
    "booking_urgent_direct",
    "booking_hourly",
    "booking_hourly_reoffer",
    "booking_hourly_no_match_hold",
    "chat",
    "change_schedule",
    "booking_extra_cost",
    "booking_project",
    "booking_project_complete",
    "booking_project_board",
    "booking_price_change",
    "payment_receipt_resubmit",
    "booking_cancel",
    "booking_no_show",
    "booking_dispute",
    "booking_review",
    "tradie_daily",
    "notifications",
    "safety_blocks_reports",
    "profile_settings",
    "admin_users_flags",
    "admin_payouts_refunds",
    "admin_staff_invite",
    "admin_ops",
    "direct_payment_happy",
    "direct_payment_part_and_reject",
    "direct_payment_waived",
    "direct_payment_auto_confirm",
    "direct_fee_statement",
    "direct_fee_freeze",
    "direct_mode_stamping",
    "admin_direct_ops",
    "credential_confirm",
    "credential_reject",
    "warning_dispute",
)

REGISTRY: dict[str, Flow] = {}
_DISCOVERED = False


def register(flow: Flow) -> Flow:
    """Register a Flow descriptor; rejects duplicate IDs."""
    if flow.id in REGISTRY:
        raise ValueError(f"duplicate flow id: {flow.id!r}")
    REGISTRY[flow.id] = flow
    return flow


def discover_flows(force: bool = False) -> dict[str, Flow]:
    """Import every scripts/e2e/flows/<name>.py module so it self-registers."""
    global _DISCOVERED
    if _DISCOVERED and not force:
        return REGISTRY
    flows_dir = Path(__file__).resolve().parent
    for path in sorted(flows_dir.glob("*.py")):
        if path.name.startswith("_"):
            continue
        importlib.import_module(f"e2e.flows.{path.stem}")
    _DISCOVERED = True
    return REGISTRY


def get_flow(flow_id: str) -> Flow:
    discover_flows()
    if flow_id not in REGISTRY:
        known = ", ".join(sorted(REGISTRY)) or "none"
        raise KeyError(f"unknown flow {flow_id!r} (registered: {known})")
    return REGISTRY[flow_id]


def list_flows() -> list[Flow]:
    """Return registered flows in TOUR_ORDER first, then extras alphabetically."""
    discover_flows()
    order_index = {fid: idx for idx, fid in enumerate(TOUR_ORDER)}
    return sorted(REGISTRY.values(), key=lambda f: (order_index.get(f.id, len(TOUR_ORDER)), f.id))


def resolve_flows(
    flow_ids: Sequence[str] = (),
    *,
    run_all: bool = False,
    tour: bool = False,
    skip: Sequence[str] = (),
    only: Sequence[str] = (),
) -> list[Flow]:
    """Resolve CLI selection (<flow>... | --all | --tour, with --skip / --only) to ordered Flows."""
    discover_flows()
    skip_set = {s.strip() for s in skip if s.strip()}
    only_set = {s.strip() for s in only if s.strip()}

    def wanted(f: Flow) -> bool:
        # Parked flows never run in bulk. Opt-in (slow) flows run in bulk only when --only names them.
        return not f.parked and (not f.opt_in or f.id in only_set)

    if tour:
        selected = [REGISTRY[fid] for fid in TOUR_ORDER if fid in REGISTRY and wanted(REGISTRY[fid])]
    elif run_all:
        selected = [f for f in list_flows() if wanted(f)]
    elif flow_ids:
        selected = [get_flow(fid) for fid in flow_ids]
    else:
        raise ValueError("select one or more <flow> ids, --all, --tour, or --list")

    if only_set:
        # Validate explicit --only names against REGISTRY when flows are registered.
        unknown_only = [fid for fid in only_set if fid not in REGISTRY]
        if unknown_only:
            raise KeyError(f"unknown flow(s) in --only: {', '.join(sorted(unknown_only))}")
        selected = [f for f in selected if f.id in only_set]

    if skip_set:
        selected = [f for f in selected if f.id not in skip_set]

    return selected

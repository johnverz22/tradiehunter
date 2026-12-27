#!/usr/bin/env python3
"""API-only project money verification (plan 18 T2.1).

Exercises the full project lifecycle without simulators:
post project -> request -> quote -> accept -> check-in -> (adjustments) ->
check-out -> approve -> pay -> admin verify -> payout.

Asserts exact Decimal amounts for Fixed, Fixed + extra, HourlyWithCap (under
and over cap), and EstimateRange.
"""
from __future__ import annotations

import argparse
import sys
import tempfile
import time
from decimal import Decimal
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from e2e.lib.api import API, get, http, login, post, superadmin_token, upload_receipt  # noqa: E402
from e2e.lib.asserts import dec, need  # noqa: E402
from e2e.lib.fabric import cleanup_fabric, load_manifest, provision_fabric, require_local_stack  # noqa: E402
from e2e.lib.settings import get_payment_settings, set_payment_settings  # noqa: E402

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _d(val) -> Decimal:
    out = dec(val)
    need(out is not None, f"expected decimal money value, got {val!r}")
    return out


def _find_payout(staff_token: str, job_id: int) -> dict:
    body = get("/admin/payouts/pending?page=1&pageSize=100", staff_token) or {}
    items = body.get("items") if isinstance(body, dict) else body
    if isinstance(items, list):
        for p in items:
            if p.get("jobId") == job_id:
                return p
    need(False, f"payout not found for job {job_id} in /admin/payouts/pending")
    return {}


def _run_case(
    name: str,
    *,
    ho_token: str,
    tr_token: str,
    tr_id: str,
    st_token: str,
    quote_body: dict,
    checkout_body: dict,
    expected_labour: Decimal,
    expected_final: Decimal,
    expected_commission: Decimal,
    expected_net: Decimal,
    approved_extra: Decimal | None = None,
    declined_extra: Decimal | None = None,
) -> None:
    print(f"--- Case: {name} ---")
    job = post(
        "/jobs",
        ho_token,
        {
            "title": f"T2.1 {name} {int(time.time() * 1000)}",
            "description": f"API-only project money test: {name}",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": 800,
            "budgetMax": 1500,
            "scopeNotes": "Full project scope.",
            "openToBoard": False,
        },
    ) or {}
    job_id = int(job["id"])

    post(f"/jobs/{job_id}/request", ho_token, {"tradieId": tr_id})
    quote = post(
        f"/jobs/{job_id}/quotes",
        tr_token,
        {
            "inclusions": "Labour and standard fittings",
            "exclusions": "Council consent",
            "materialsIncluded": False,
            "gstIncluded": False,
            "proposedStartDate": "2027-02-01T09:00:00Z",
            "estimatedDuration": "1 day",
            **quote_body,
        },
    ) or {}
    quote_id = int(quote["id"])

    post(f"/jobs/{job_id}/quotes/{quote_id}/accept", ho_token, {"writtenContractConfirmed": True})
    post(f"/jobs/{job_id}/check-in", tr_token, {})

    if approved_extra is not None:
        adj = post(
            f"/jobs/{job_id}/adjustments",
            tr_token,
            {"kind": "Materials", "description": "Approved extra", "amount": str(approved_extra)},
        ) or {}
        post(f"/jobs/{job_id}/adjustments/{adj['id']}/respond", ho_token, {"approve": True})

    if declined_extra is not None:
        adj = post(
            f"/jobs/{job_id}/adjustments",
            tr_token,
            {"kind": "Materials", "description": "Declined extra", "amount": str(declined_extra)},
        ) or {}
        post(f"/jobs/{job_id}/adjustments/{adj['id']}/respond", ho_token, {"approve": False})

    summary = post(f"/jobs/{job_id}/check-out", tr_token, checkout_body) or {}
    need(_d(summary.get("labourAmount")) == expected_labour,
         f"[{name}] check-out labourAmount={summary.get('labourAmount')!r} != {expected_labour}")
    need(_d(summary.get("finalAmount")) == expected_final,
         f"[{name}] check-out finalAmount={summary.get('finalAmount')!r} != {expected_final}")

    job_after = get(f"/jobs/{job_id}", ho_token) or {}
    need(_d(job_after.get("labourAmount")) == expected_labour,
         f"[{name}] job.labourAmount={job_after.get('labourAmount')!r} != {expected_labour}")
    need(_d(job_after.get("finalAmount")) == expected_final,
         f"[{name}] job.finalAmount={job_after.get('finalAmount')!r} != {expected_final}")

    post(f"/jobs/{job_id}/approve", ho_token, {})
    pay = get(f"/jobs/{job_id}/payment", ho_token) or {}
    need(_d(pay.get("amount")) == expected_final,
         f"[{name}] payment.amount={pay.get('amount')!r} != {expected_final}")

    upload_receipt(job_id, ho_token)
    pay_id = int(pay["paymentId"])
    status, body = http("POST", f"{API}/admin/payments/{pay_id}/verify", {}, token=st_token)
    need(status == 200, f"[{name}] admin verify failed: HTTP {status} {body!r}")

    payout = _find_payout(st_token, job_id)
    need(_d(payout.get("grossAmount")) == expected_final,
         f"[{name}] payout.grossAmount={payout.get('grossAmount')!r} != {expected_final}")
    need(_d(payout.get("commissionAmount")) == expected_commission,
         f"[{name}] payout.commissionAmount={payout.get('commissionAmount')!r} != {expected_commission}")
    need(_d(payout.get("netAmount")) == expected_net,
         f"[{name}] payout.netAmount={payout.get('netAmount')!r} != {expected_net}")
    print(f"    PASS: labour={expected_labour} final={expected_final} commission={expected_commission} net={expected_net}")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--manifest", help="Reuse an existing manifest instead of provisioning")
    ap.add_argument("--keep-accounts", action="store_true", help="Do not deactivate provisioned accounts")
    args = ap.parse_args()

    require_local_stack()
    sa = superadmin_token()
    orig_pay = get_payment_settings(sa)
    provisioned = False
    manifest_path: Path | None = None

    with tempfile.TemporaryDirectory() as tmp:
        run_dir = Path(tmp)
        try:
            if args.manifest:
                manifest_path = Path(args.manifest).resolve()
            else:
                manifest_path = provision_fabric(run_dir, run_prefix="t21money", homeowners=1, tradies=1, staff=1)
                provisioned = True

            manifest = load_manifest(manifest_path, required_roles=("homeowner", "tradie", "staff"),
                                     min_counts={"homeowner": 1, "tradie": 1, "staff": 1})
            ho_p = next(p for p in manifest["personas"] if p["role"] == "homeowner")
            tr_p = next(p for p in manifest["personas"] if p["role"] == "tradie")
            st_p = next(p for p in manifest["personas"] if p["role"] == "staff")

            ho_tok = login((ho_p["email"], ho_p["password"]))
            tr_tok = login((tr_p["email"], tr_p["password"]))
            st_tok = login((st_p["email"], st_p["password"]))
            tr_id = tr_p["userId"]

            if orig_pay.get("mode") != "Platform":
                set_payment_settings(sa, mode="Platform")

            # 1. Fixed 1200.00
            _run_case(
                "Fixed 1200",
                ho_token=ho_tok, tr_token=tr_tok, tr_id=tr_id, st_token=st_tok,
                quote_body={"pricingModel": "Fixed", "amount": 1200.00},
                checkout_body={"finalHours": 2, "notes": "Fixed price work complete"},
                expected_labour=Decimal("1200.00"),
                expected_final=Decimal("1200.00"),
                expected_commission=Decimal("150.00"),
                expected_net=Decimal("1050.00"),
            )

            # 2. Fixed 1200.00 + approved 150.00 + declined 80.00
            _run_case(
                "Fixed + extra",
                ho_token=ho_tok, tr_token=tr_tok, tr_id=tr_id, st_token=st_tok,
                quote_body={"pricingModel": "Fixed", "amount": 1200.00},
                checkout_body={"finalHours": 2, "notes": "Fixed + extra"},
                approved_extra=Decimal("150.00"),
                declined_extra=Decimal("80.00"),
                expected_labour=Decimal("1200.00"),
                expected_final=Decimal("1350.00"),
                expected_commission=Decimal("150.00"),
                expected_net=Decimal("1200.00"),
            )

            # 3. HourlyWithCap under (rate 90, cap 900, 8 h -> 720.00)
            _run_case(
                "HourlyWithCap under",
                ho_token=ho_tok, tr_token=tr_tok, tr_id=tr_id, st_token=st_tok,
                quote_body={"pricingModel": "HourlyWithCap", "amount": 90.00, "cap": 900.00},
                checkout_body={"finalHours": 8, "notes": "Under cap"},
                expected_labour=Decimal("720.00"),
                expected_final=Decimal("720.00"),
                expected_commission=Decimal("90.00"),
                expected_net=Decimal("630.00"),
            )

            # 4. HourlyWithCap over (rate 90, cap 900, 12 h -> clamped to 900.00 per D3)
            _run_case(
                "HourlyWithCap over",
                ho_token=ho_tok, tr_token=tr_tok, tr_id=tr_id, st_token=st_tok,
                quote_body={"pricingModel": "HourlyWithCap", "amount": 90.00, "cap": 900.00},
                checkout_body={"finalHours": 12, "notes": "Over cap"},
                expected_labour=Decimal("900.00"),
                expected_final=Decimal("900.00"),
                expected_commission=Decimal("112.50"),
                expected_net=Decimal("787.50"),
            )

            # 5. EstimateRange (800-1200 -> tradie enters 1000.00 per D2)
            _run_case(
                "EstimateRange",
                ho_token=ho_tok, tr_token=tr_tok, tr_id=tr_id, st_token=st_tok,
                quote_body={"pricingModel": "EstimateRange", "minAmount": 800.00, "maxAmount": 1200.00},
                checkout_body={"finalHours": 5, "finalLabourAmount": 1000.00, "notes": "EstimateRange within range"},
                expected_labour=Decimal("1000.00"),
                expected_final=Decimal("1000.00"),
                expected_commission=Decimal("125.00"),
                expected_net=Decimal("875.00"),
            )

            print("ALL T2.1 CASES PASSED")
            return 0
        finally:
            if orig_pay.get("mode"):
                set_payment_settings(sa, mode=orig_pay["mode"])
            if provisioned and manifest_path and not args.keep_accounts:
                cleanup_fabric(manifest_path)


if __name__ == "__main__":
    sys.exit(main())

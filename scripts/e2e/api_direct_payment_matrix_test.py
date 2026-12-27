#!/usr/bin/env python3
"""API-only Direct payment matrix, trial stamping, and Platform commission tests (plan 18 T5.1–T5.4).

Uses persona fabric accounts (1 homeowner, 1 tradie, 1 staff) against the live stack.
Always restores Payments.Mode and Fees.TrialActive in finally.
"""
from __future__ import annotations

import argparse
import sys
import tempfile
import time
from decimal import Decimal
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from e2e.lib.api import (  # noqa: E402
    API,
    admin_fee_ledger,
    confirm_direct_receipt,
    direct_summary,
    expect_http_error,
    get,
    http,
    login,
    post,
    status_of,
    submit_direct_receipt,
    superadmin_token,
    upload_receipt,
)
from e2e.lib.asserts import dec, need  # noqa: E402
from e2e.lib.fabric import cleanup_fabric, ensure_fee_account, load_manifest, provision_fabric, require_local_stack  # noqa: E402
from e2e.lib.settings import get_payment_settings, set_payment_settings  # noqa: E402

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _d(val) -> Decimal:
    out = dec(val)
    need(out is not None, f"expected decimal, got {val!r}")
    return out


def _create_project_to_awaiting_confirmation(
    ho_tok: str, tr_tok: str, tr_id: str, title: str, amount: Decimal = Decimal("1200.00")
) -> int:
    job = post(
        "/jobs",
        ho_tok,
        {
            "title": f"{title} {int(time.time() * 1000)}",
            "description": "Direct payment matrix test project.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Project",
            "budgetMin": 1000,
            "budgetMax": 1500,
            "openToBoard": False,
        },
    ) or {}
    jid = int(job["id"])
    post(f"/jobs/{jid}/request", ho_tok, {"tradieId": tr_id})
    q = post(
        f"/jobs/{jid}/quotes",
        tr_tok,
        {"pricingModel": "Fixed", "amount": float(amount), "gstIncluded": False},
    ) or {}
    post(f"/jobs/{jid}/quotes/{q['id']}/accept", ho_tok, {"writtenContractConfirmed": True})
    post(f"/jobs/{jid}/check-in", tr_tok, {})
    post(f"/jobs/{jid}/check-out", tr_tok, {"finalHours": 2})
    return jid


def _assert_no_payout(st_tok: str, job_id: int) -> None:
    payouts = (get("/admin/payouts/pending?page=1&pageSize=100", st_tok) or {}).get("items") or []
    need(not any(int(p.get("jobId") or 0) == job_id for p in payouts),
         f"Direct job {job_id} unexpectedly queued a payout")


def _assert_one_ledger(st_tok: str, tr_id: str, job_id: int, *, waived: bool) -> None:
    ledger = admin_fee_ledger(st_tok, tradieId=tr_id, pageSize=50) or {}
    rows = [r for r in (ledger.get("items") or []) if int(r.get("jobId") or 0) == job_id]
    need(len(rows) == 1, f"expected 1 ledger row for job {job_id}, got {rows!r}")
    need(rows[0].get("waived") is waived, f"ledger row waived={rows[0].get('waived')!r} != {waived}")
    owed = _d(rows[0].get("platformOwed"))
    if waived:
        need(owed == Decimal("0.00"), f"waived ledger owed={owed} != 0")
    else:
        need(owed > Decimal("0.00"), f"non-waived ledger owed={owed} <= 0")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--manifest", help="Reuse an existing manifest")
    ap.add_argument("--keep-accounts", action="store_true")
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
                manifest_path = provision_fabric(run_dir, run_prefix="t5direct", homeowners=1, tradies=1, staff=1)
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
            ensure_fee_account()
            post("/profile/availability", tr_tok, {"available": True})

            # T5.1a: Project Fixed + Direct + Trial ON
            set_payment_settings(sa, mode="Direct", trialActive=True)
            j_on = _create_project_to_awaiting_confirmation(ho_tok, tr_tok, tr_id, "T5.1-TrialOn")
            post(f"/jobs/{j_on}/approve", ho_tok, {})
            s_on = direct_summary(j_on, ho_tok) or {}
            need(s_on.get("feeWaived") is True, f"T5.1a feeWaived={s_on.get('feeWaived')!r}")
            need(_d(s_on.get("amountDue")) == Decimal("1200.00"), f"T5.1a amountDue={s_on.get('amountDue')!r}")
            r_on = submit_direct_receipt(j_on, Decimal("1200.00"), ho_tok) or {}
            rid_on = int(r_on["receipts"][-1]["id"])
            confirm_direct_receipt(j_on, rid_on, tr_tok)
            need(status_of(j_on, ho_tok) == "Completed", "T5.1a not Completed")
            _assert_one_ledger(st_tok, tr_id, j_on, waived=True)
            _assert_no_payout(st_tok, j_on)
            print("PASS: T5.1a Project Fixed Direct Trial ON -> due 1200.00, waived ledger, no payout")

            # T5.1b + T5.4: Project Fixed + Direct + Trial OFF, over-balance, part payment, double confirm
            set_payment_settings(sa, mode="Direct", trialActive=False)
            j_off = _create_project_to_awaiting_confirmation(ho_tok, tr_tok, tr_id, "T5.1-TrialOff")
            post(f"/jobs/{j_off}/approve", ho_tok, {})
            s_off = direct_summary(j_off, ho_tok) or {}
            ho_fee = _d(s_off.get("homeownerFee"))
            due_off = _d(s_off.get("amountDue"))
            need(ho_fee > Decimal("0.00"), f"T5.1b homeownerFee={ho_fee}")
            need(due_off == Decimal("1200.00") + ho_fee, f"T5.1b amountDue={due_off} != 1200 + {ho_fee}")

            # T5.4: over-balance refused
            expect_http_error("over-balance project receipt",
                              lambda: submit_direct_receipt(j_off, due_off + Decimal("10.00"), ho_tok))
            # T5.4: part payment + remaining
            part1 = Decimal("500.00")
            after_part = submit_direct_receipt(j_off, part1, ho_tok) or {}
            need(_d(after_part.get("remainingToSubmit")) == due_off - part1,
                 f"T5.4 remaining={after_part.get('remainingToSubmit')!r}")
            rid1 = int(after_part["receipts"][-1]["id"])
            confirm_direct_receipt(j_off, rid1, tr_tok)
            # T5.4: double confirm refused
            expect_http_error("double confirm receipt",
                              lambda: confirm_direct_receipt(j_off, rid1, tr_tok))
            # Pay remaining
            after_part2 = submit_direct_receipt(j_off, due_off - part1, ho_tok) or {}
            rid2 = int(after_part2["receipts"][-1]["id"])
            confirm_direct_receipt(j_off, rid2, tr_tok)
            need(status_of(j_off, ho_tok) == "Completed", "T5.1b not Completed")
            _assert_one_ledger(st_tok, tr_id, j_off, waived=False)
            _assert_no_payout(st_tok, j_off)
            print(f"PASS: T5.1b & T5.4 Project Fixed Direct Trial OFF -> due {due_off}, over-balance/part/double-confirm")

            # T5.2: Flip Fees.TrialActive between posting and approval both ways
            set_payment_settings(sa, mode="Direct", trialActive=True)
            j_flip1 = _create_project_to_awaiting_confirmation(ho_tok, tr_tok, tr_id, "T5.2-TrueToFalse")
            set_payment_settings(sa, mode="Direct", trialActive=False)
            post(f"/jobs/{j_flip1}/approve", ho_tok, {})
            s_f1 = direct_summary(j_flip1, ho_tok) or {}
            need(s_f1.get("feeWaived") is True, f"T5.2 true->false did not keep stamped feeWaived=True: {s_f1!r}")

            j_flip2 = _create_project_to_awaiting_confirmation(ho_tok, tr_tok, tr_id, "T5.2-FalseToTrue")
            set_payment_settings(sa, mode="Direct", trialActive=True)
            post(f"/jobs/{j_flip2}/approve", ho_tok, {})
            s_f2 = direct_summary(j_flip2, ho_tok) or {}
            need(s_f2.get("feeWaived") is False, f"T5.2 false->true did not keep stamped feeWaived=False: {s_f2!r}")
            print("PASS: T5.2 job keeps stamped Fees.TrialActive when flipped mid-flight")

            # T5.3: Platform job completed with trial ON still has commission deducted
            set_payment_settings(sa, mode="Platform", trialActive=True)
            j_plat = _create_project_to_awaiting_confirmation(ho_tok, tr_tok, tr_id, "T5.3-PlatformTrialOn")
            post(f"/jobs/{j_plat}/approve", ho_tok, {})
            pay = get(f"/jobs/{j_plat}/payment", ho_tok) or {}
            upload_receipt(j_plat, ho_tok)
            st, body = http("POST", f"{API}/admin/payments/{pay['paymentId']}/verify", {}, token=st_tok)
            need(st == 200, f"T5.3 verify failed: {st} {body!r}")
            payouts = (get("/admin/payouts/pending?page=1&pageSize=100", st_tok) or {}).get("items") or []
            payout = next((p for p in payouts if p.get("jobId") == j_plat), None)
            need(payout is not None, "T5.3 payout missing")
            need(_d(payout.get("commissionAmount")) == Decimal("150.00"),
                 f"T5.3 commission={payout.get('commissionAmount')!r} != 150.00")
            need(_d(payout.get("netAmount")) == Decimal("1050.00"),
                 f"T5.3 net={payout.get('netAmount')!r} != 1050.00")
            print("PASS: T5.3 Platform job with Trial ON still deducts 150.00 commission")

            print("ALL T5.1–T5.4 CASES PASSED")
            return 0
        finally:
            if orig_pay.get("mode") is not None:
                set_payment_settings(sa, mode=orig_pay["mode"], trialActive=orig_pay.get("trialActive"))
            if provisioned and manifest_path and not args.keep_accounts:
                cleanup_fabric(manifest_path)


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""API-only posting & accepting negative tests (plan 18 T3.3).

Uses persona fabric accounts (1 homeowner, 4 tradies) against the live stack:
1. Accept withdrawn offer -> 409.
2. Re-ask after decline -> 409 tradie_already_declined.
3. Another tradie accepting someone else's offer -> 403/404.
4. Two concurrent accepts on a project -> one wins 200, the other gets 409.
5. 4th concurrent quote request on a project -> 409 refused.
"""
from __future__ import annotations

import argparse
import concurrent.futures
import sys
import tempfile
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from e2e.lib.api import API, http, login, post  # noqa: E402
from e2e.lib.asserts import need  # noqa: E402
from e2e.lib.fabric import cleanup_fabric, load_manifest, provision_fabric, require_local_stack  # noqa: E402

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _create_job(ho_tok: str, *, job_type: str = "Hourly", prefix: str = "T3.3") -> int:
    body = {
        "title": f"{prefix} {int(time.time() * 1000)}",
        "description": "T3.3 API negative test job.",
        "urgency": "Medium",
        "latitude": -36.8485,
        "longitude": 174.7633,
        "address": DEMO_ADDRESS,
        "serviceId": 1,
        "timingPreference": "Flexible",
        "jobType": job_type,
        "estimatedHours": 2 if job_type == "Hourly" else None,
        "budgetMin": 800 if job_type == "Project" else None,
        "budgetMax": 1500 if job_type == "Project" else None,
        "openToBoard": False,
    }
    res = post("/jobs", ho_tok, {k: v for k, v in body.items() if v is not None}) or {}
    return int(res["id"])


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--manifest", help="Reuse an existing manifest")
    ap.add_argument("--keep-accounts", action="store_true")
    args = ap.parse_args()

    require_local_stack()
    provisioned = False
    manifest_path: Path | None = None

    with tempfile.TemporaryDirectory() as tmp:
        run_dir = Path(tmp)
        try:
            if args.manifest:
                manifest_path = Path(args.manifest).resolve()
            else:
                manifest_path = provision_fabric(run_dir, run_prefix="t33neg", homeowners=1, tradies=4, staff=1)
                provisioned = True

            manifest = load_manifest(manifest_path, required_roles=("homeowner", "tradie"),
                                     min_counts={"homeowner": 1, "tradie": 4})
            ho_p = next(p for p in manifest["personas"] if p["role"] == "homeowner")
            tr_ps = [p for p in manifest["personas"] if p["role"] == "tradie"]
            ho_tok = login((ho_p["email"], ho_p["password"]))
            tr_toks = [login((p["email"], p["password"])) for p in tr_ps]
            tr_ids = [p["userId"] for p in tr_ps]

            for tok in tr_toks:
                post("/profile/availability", tok, {"available": True})

            # 1. Accept withdrawn offer -> 409
            j1 = _create_job(ho_tok, prefix="T3.3-withdrawn")
            offer1 = post(f"/jobs/{j1}/request", ho_tok, {"tradieId": tr_ids[0]}) or {}
            oid1 = int(offer1["id"])
            post(f"/jobs/{j1}/offers/{oid1}/withdraw", ho_tok, {})
            st, body = http("POST", f"{API}/jobs/{j1}/offers/{oid1}/respond", {"response": "Accepted"}, token=tr_toks[0])
            need(st == 409, f"accepting withdrawn offer returned HTTP {st}: {body!r}")
            print("PASS: accept withdrawn -> 409")

            # 2. Another tradie accepting someone else's offer -> 403/404/409
            j2 = _create_job(ho_tok, prefix="T3.3-other-tradie")
            offer2 = post(f"/jobs/{j2}/request", ho_tok, {"tradieId": tr_ids[0]}) or {}
            oid2 = int(offer2["id"])
            st, body = http("POST", f"{API}/jobs/{j2}/offers/{oid2}/respond", {"response": "Accepted"}, token=tr_toks[1])
            need(st in (403, 404, 409), f"other tradie accepting offer returned HTTP {st}: {body!r}")
            print(f"PASS: other tradie accept -> {st}")

            # 3. Re-ask after decline -> 409 tradie_already_declined
            post(f"/jobs/{j2}/offers/{oid2}/respond", tr_toks[0], {"response": "Declined"})
            st, body = http("POST", f"{API}/jobs/{j2}/request", {"tradieId": tr_ids[0]}, token=ho_tok)
            need(st == 409 and isinstance(body, dict) and body.get("code") == "tradie_already_declined",
                 f"re-ask after decline returned HTTP {st}: {body!r}")
            print("PASS: re-ask after decline -> 409 tradie_already_declined")

            # 4. 4th concurrent quote request on a project -> 409 refused
            j3 = _create_job(ho_tok, job_type="Project", prefix="T3.3-project-limit")
            q_offers = []
            for idx in range(3):
                o = post(f"/jobs/{j3}/request", ho_tok, {"tradieId": tr_ids[idx]}) or {}
                q_offers.append(int(o["id"]))
            st, body = http("POST", f"{API}/jobs/{j3}/request", {"tradieId": tr_ids[3]}, token=ho_tok)
            need(st == 409, f"4th concurrent quote request returned HTTP {st}: {body!r}")
            print("PASS: 4th concurrent quote request -> 409")

            # 5. Two concurrent quote accepts at once -> one wins 200, one gets 409
            q0 = post(f"/jobs/{j3}/quotes", tr_toks[0], {"pricingModel": "Fixed", "amount": 1000, "gstIncluded": False}) or {}
            q1 = post(f"/jobs/{j3}/quotes", tr_toks[1], {"pricingModel": "Fixed", "amount": 1100, "gstIncluded": False}) or {}

            def _accept(qid: int):
                return http("POST", f"{API}/jobs/{j3}/quotes/{qid}/accept", {"writtenContractConfirmed": True}, token=ho_tok)

            with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
                f0 = pool.submit(_accept, int(q0["id"]))
                f1 = pool.submit(_accept, int(q1["id"]))
                r0, r1 = f0.result(), f1.result()
            statuses = sorted([r0[0], r1[0]])
            need(statuses == [200, 409], f"concurrent quote accepts returned {statuses}: {r0!r}, {r1!r}")
            print("PASS: concurrent quote accepts -> [200, 409]")

            print("ALL T3.3 CASES PASSED")
            return 0
        finally:
            if provisioned and manifest_path and not args.keep_accounts:
                cleanup_fabric(manifest_path)


if __name__ == "__main__":
    sys.exit(main())

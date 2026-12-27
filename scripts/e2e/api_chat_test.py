#!/usr/bin/env python3
"""API & SignalR chat verification (plan 18 T4.2, T4.3, T4.5, T4.6).

Uses persona fabric accounts (1 homeowner, 2 tradies) against the live stack:
- T4.2: 55+ messages paged with beforeId + pageSize=20, newest-first, no gaps or repeats.
- T4.3: REST & SignalR hub limits (2000/2001 chars, empty, configurable hub message rate limit).
- T4.5: Non-participant cannot read/send (404); send after Cancelled refused (409).
- T4.6: Chat works on a Project job after quote acceptance.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tempfile
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from e2e.lib import REPO, WEB  # noqa: E402
from e2e.lib.api import API, get, http, login, post  # noqa: E402
from e2e.lib.asserts import need  # noqa: E402
from e2e.lib.fabric import cleanup_fabric, load_manifest, provision_fabric, require_local_stack  # noqa: E402

DEMO_ADDRESS = "1 Queen Street, Auckland Central, Auckland"


def _create_booked_hourly(ho_tok: str, tr_tok: str, tr_id: str) -> int:
    job = post(
        "/jobs",
        ho_tok,
        {
            "title": f"T4 chat hourly {int(time.time() * 1000)}",
            "description": "Chat API test hourly job.",
            "urgency": "Medium",
            "latitude": -36.8485,
            "longitude": 174.7633,
            "address": DEMO_ADDRESS,
            "serviceId": 1,
            "timingPreference": "Flexible",
            "jobType": "Hourly",
            "estimatedHours": 2,
        },
    ) or {}
    jid = int(job["id"])
    offer = post(f"/jobs/{jid}/request", ho_tok, {"tradieId": tr_id}) or {}
    post(f"/jobs/{jid}/offers/{offer['id']}/respond", tr_tok, {"response": "Accepted"})
    return jid


def _run_hub_script(token: str, job_id: int) -> dict:
    hub_url = API.removesuffix("/api") + "/hubs/chat"
    node_script = """
const signalR = require(process.argv[1]);
const hubUrl = process.argv[2];
const token = process.argv[3];
const jobId = process.argv[4];

const stages = ["boot"];
function stage(s) { stages.push(s); console.error("[hub] " + s); }
function withTimeout(p, ms, what) {
  return Promise.race([
    p,
    new Promise((_, rej) => setTimeout(() => rej(new Error(what + " timed out after " + ms + "ms")), ms)),
  ]);
}

(async () => {
  stage("build");
  const conn = new signalR.HubConnectionBuilder()
    .withUrl(hubUrl, { accessTokenFactory: () => token })
    .build();
  stage("start");
  await withTimeout(conn.start(), 15000, "conn.start");
  stage("started");
  await withTimeout(conn.invoke("JoinJob", jobId), 15000, "JoinJob");
  stage("joined");

  const emptyRes = await withTimeout(conn.invoke("SendMessage", jobId, "   "), 15000, "SendMessage(empty)");
  stage("empty-sent");
  const msg2000 = await withTimeout(conn.invoke("SendMessage", jobId, "a".repeat(2000)), 15000, "SendMessage(2000)");
  stage("len2000-sent");
  const msg2001 = await withTimeout(conn.invoke("SendMessage", jobId, "b".repeat(2001)), 15000, "SendMessage(2001)");
  stage("len2001-sent");

  // Send messages until the limiter rejects one. The actual limit comes from
  // RateLimits__ChatMessagesPerMinute: 30 in production, 600 in dev compose, so
  // send up to 650 and require a rejection. The 3 earlier sends count toward the
  // same per-user window.
  const rateLimitCap = 650; // above any configured value
  let rateLimited = false;
  let rateError = "";
  let rateLimitedAt = 0;
  for (let i = 0; i < rateLimitCap; i++) {
    try {
      await withTimeout(conn.invoke("SendMessage", jobId, "drain-" + i), 15000, "SendMessage(drain)");
      stage("drain-" + i);
    } catch (e) {
      rateLimited = true;
      rateError = String(e.message || e);
      rateLimitedAt = i + 1 + 3; // +3 for empty/2000/2001 already sent
      break;
    }
  }
  stage("flood-done totalSent=" + (3 + rateLimitedAt));

  await conn.stop();
  console.log(JSON.stringify({
    emptyRes,
    len2000: msg2000 && msg2000.content ? msg2000.content.length : null,
    len2001: msg2001 && msg2001.content ? msg2001.content.length : null,
    rateLimited,
    rateLimitedAt,
    rateError,
  }));
  process.exit(0);
})().catch((err) => {
  console.error("[hub] failed at stage '" + stages[stages.length - 1] + "': " + String(err && err.message || err));
  process.exit(1);
});

// Hard watchdog: never let a stuck backend turn this into a 90s hang.
setTimeout(() => {
  console.error("[hub] watchdog fired; stages reached: " + stages.join(" > "));
  process.exit(3);
}, 120000);
"""
    signalr_cjs = str(WEB / "node_modules" / "@microsoft" / "signalr" / "dist" / "cjs" / "index.js")
    if not Path(signalr_cjs).exists():
        need(False, f"signalr CJS entry missing: {signalr_cjs} (run npm install in web/)")
    try:
        proc = subprocess.run(
            ["node", "-e", node_script, signalr_cjs, hub_url, token, str(job_id)],
            cwd=str(REPO),
            capture_output=True,
            text=True,
            timeout=135,
        )
    except subprocess.TimeoutExpired as err:
        need(False, f"SignalR node check exceeded 135s (hub unreachable or persistence hung): {err}")
    stderr_tail = "\n".join((proc.stderr or "").strip().splitlines()[-6:])
    need(proc.returncode == 0,
         f"SignalR node check failed (exit {proc.returncode}); last stage: {stderr_tail or proc.stdout}")
    return json.loads(proc.stdout.strip().splitlines()[-1])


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
                manifest_path = provision_fabric(run_dir, run_prefix="t4chat", homeowners=1, tradies=2, staff=1)
                provisioned = True

            manifest = load_manifest(manifest_path, required_roles=("homeowner", "tradie"),
                                     min_counts={"homeowner": 1, "tradie": 2})
            ho_p = next(p for p in manifest["personas"] if p["role"] == "homeowner")
            tr_ps = [p for p in manifest["personas"] if p["role"] == "tradie"]
            ho_tok = login((ho_p["email"], ho_p["password"]))
            tr_tok = login((tr_ps[0]["email"], tr_ps[0]["password"]))
            other_tok = login((tr_ps[1]["email"], tr_ps[1]["password"]))

            post("/profile/availability", tr_tok, {"available": True})
            jid = _create_booked_hourly(ho_tok, tr_tok, tr_ps[0]["userId"])

            # T4.2: 55 messages paged via beforeId + pageSize=20
            expected_ids = []
            for i in range(55):
                m = post(f"/jobs/{jid}/messages", ho_tok, {"content": f"page-msg-{i:02d}"}) or {}
                expected_ids.append(int(m["id"]))

            collected_ids = []
            before_id = None
            while True:
                qs = f"?pageSize=20" + (f"&beforeId={before_id}" if before_id is not None else "")
                page = get(f"/jobs/{jid}/messages{qs}", tr_tok) or {}
                items = page.get("messages") or []
                collected_ids.extend(int(m["id"]) for m in items)
                if not page.get("hasMore"):
                    break
                before_id = page.get("oldestId")
                need(before_id is not None, "hasMore=True but oldestId is null")

            need(collected_ids == list(reversed(expected_ids)),
                 f"T4.2 paging mismatch: got {len(collected_ids)} ids vs {len(expected_ids)}")
            print("PASS: T4.2 55 messages paged newest-first with no gaps/repeats")

            # T4.3 (REST limits): 2000 ok, 2001 -> 400, empty -> 400
            st, _ = http("POST", f"{API}/jobs/{jid}/messages", {"content": "x" * 2000}, token=ho_tok)
            need(st == 200, f"REST 2000 chars returned {st}")
            st, _ = http("POST", f"{API}/jobs/{jid}/messages", {"content": "x" * 2001}, token=ho_tok)
            need(st == 400, f"REST 2001 chars returned {st}")
            st, _ = http("POST", f"{API}/jobs/{jid}/messages", {"content": "   "}, token=ho_tok)
            need(st == 400, f"REST empty message returned {st}")
            print("PASS: T4.3 REST limits (2000=200, 2001=400, empty=400)")

            # T4.3 (SignalR hub limits): empty=null, 2000=2000, 2001->2000, rate limited within window
            hub_res = _run_hub_script(tr_tok, jid)
            need(hub_res["emptyRes"] is None, f"hub empty message returned {hub_res['emptyRes']!r}")
            need(hub_res["len2000"] == 2000, f"hub 2000 len={hub_res['len2000']}")
            need(hub_res["len2001"] == 2000, f"hub 2001 not truncated: len={hub_res['len2001']}")
            need(hub_res["rateLimited"] is True,
                 f"hub was never rate limited within 650 messages: {hub_res!r}")
            print(f"PASS: T4.3 SignalR hub limits (2000/2001 truncated, rate-limited at msg "
                  f"{hub_res.get('rateLimitedAt','?')}: {hub_res['rateError']})")

            # T4.5: non-participant cannot read/send; send after Cancelled refused (409)
            st, _ = http("GET", f"{API}/jobs/{jid}/messages", token=other_tok)
            need(st == 404, f"non-participant GET returned {st}")
            st, _ = http("POST", f"{API}/jobs/{jid}/messages", {"content": "intrude"}, token=other_tok)
            need(st == 404, f"non-participant POST returned {st}")
            post(f"/jobs/{jid}/cancel", ho_tok, {"reasonCode": "homeowner_changed_mind"})
            st, body = http("POST", f"{API}/jobs/{jid}/messages", {"content": "after cancel"}, token=ho_tok)
            need(st == 409, f"POST after Cancelled returned {st}: {body!r}")
            print("PASS: T4.5 non-participant 404 + closed-chat 409")

            # T4.6: chat on a Project job after quote acceptance
            proj = post(
                "/jobs",
                ho_tok,
                {
                    "title": f"T4.6 project chat {int(time.time() * 1000)}",
                    "description": "Project chat test.",
                    "urgency": "Medium",
                    "latitude": -36.8485,
                    "longitude": 174.7633,
                    "address": DEMO_ADDRESS,
                    "serviceId": 1,
                    "timingPreference": "Flexible",
                    "jobType": "Project",
                    "budgetMin": 800,
                    "budgetMax": 1200,
                    "openToBoard": False,
                },
            ) or {}
            pjid = int(proj["id"])
            post(f"/jobs/{pjid}/request", ho_tok, {"tradieId": tr_ps[0]["userId"]})
            q = post(f"/jobs/{pjid}/quotes", tr_tok, {"pricingModel": "Fixed", "amount": 1000, "gstIncluded": False}) or {}
            post(f"/jobs/{pjid}/quotes/{q['id']}/accept", ho_tok, {"writtenContractConfirmed": True})
            m = post(f"/jobs/{pjid}/messages", ho_tok, {"content": "project-chat-ok"}) or {}
            need(m.get("content") == "project-chat-ok", f"project chat failed: {m!r}")
            print("PASS: T4.6 project job chat after quote acceptance")

            print("ALL T4.2/T4.3/T4.5/T4.6 CASES PASSED")
            return 0
        finally:
            if provisioned and manifest_path and not args.keep_accounts:
                cleanup_fabric(manifest_path)


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Unified E2E flow runner (plan 12 U2.2 / U2.3).

Single entry point for all recordable E2E flows and the full tour:

    python3 scripts/e2e/run.py --list
    python3 scripts/e2e/run.py booking_hourly_direct
    python3 scripts/e2e/run.py --tour --record
    python3 scripts/e2e/run.py --all --fail-fast
    python3 scripts/e2e/run.py --cleanup --manifest PATH
"""
from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))  # scripts/ -> `e2e` package

from e2e.flows import list_flows, resolve_flows  # noqa: E402
from e2e.lib import MOBILE, REPO, WEB  # noqa: E402
from e2e.lib.api import API, http, set_poll_timeout, superadmin_creds, try_login  # noqa: E402
from e2e.lib.fabric import (  # noqa: E402
    PERSONAS, check_fabric, cleanup_fabric, ensure_fee_account, load_manifest, make_job_recorder,
    provision_fabric, require_local_stack,
)
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds  # noqa: E402
from e2e.lib.settings import pin_staff_verification, restore_staff_verification  # noqa: E402
from e2e.lib.report import (  # noqa: E402
    RUNTIME_BUDGET_S, linz_key_present, native_gap_lines, over_budget, write_junit, write_report, write_summary,
)
from e2e.lib.sims import arrange_windows, pick_simulators_for  # noqa: E402
from e2e.lib.stage import (  # noqa: E402
    Actor, Show, die, ensure_web, log, make_sim_capture_callback, paint, start_recording,
    start_signal_server, stop_recording, wait_for,
)

FLUTTER = os.environ.get("FLUTTER_BIN") or shutil.which("flutter") or str(Path.home() / "Develop/flutter/bin/flutter")
WEB_FLOW_RUNNER = WEB / "e2e" / "flows" / "run.mjs"


def build_parser() -> argparse.ArgumentParser:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("flows", nargs="*", help="flow id(s) to run")
    ap.add_argument("--all", action="store_true", help="run all registered flows except parked and opt-in ones (an opt-in flow joins when --only names it)")
    ap.add_argument("--tour", action="store_true", help="run all registered flows in tour order")
    ap.add_argument("--list", action="store_true", help="list registered flows and exit")
    ap.add_argument("--skip", default="", help="comma-separated flow ids to skip (with --all / --tour)")
    ap.add_argument("--only", default="", help="comma-separated flow ids to keep (with --all / --tour)")
    ap.add_argument("--pace", type=float, default=3, help="seconds each screen is held (default 3)")
    ap.add_argument("--countdown", type=int, default=15, help="seconds between 'ready' and the first scene (default 15)")
    ap.add_argument("--wait-enter", action="store_true", help="start when you press Enter instead of a countdown")
    ap.add_argument("--record", action="store_true", help="screen-record the main display with `screencapture -v`")
    ap.add_argument("--capture-sims", action="store_true",
                    help="save a PNG per scene per simulator using xcrun simctl io screenshot")
    ap.add_argument("--say", action="store_true", help="speak each scene title with macOS `say`")
    ap.add_argument("--theme", choices=["light", "dark"], default="light", help="mobile theme (default light)")
    ap.add_argument("--homeowner-udid", help="iOS simulator UDID for homeowner")
    ap.add_argument("--tradie-udid", help="iOS simulator UDID for tradie")
    ap.add_argument("--web-port", type=int, default=8090, help="admin web dev server port (default 8090)")
    ap.add_argument("--port", type=int, default=5099, help="signal server port (default 5099)")
    ap.add_argument("--window", default="1280x860+0+0", help="admin browser window WxH+X+Y")
    ap.add_argument("--no-arrange", action="store_true", help="don't try to position simulator windows")
    ap.add_argument("--build-timeout", type=int, default=900, help="seconds allowed for each simulator build")
    ap.add_argument("--timeout", type=int, default=None, help="per-flow / poll timeout in seconds")
    ap.add_argument("--retry", type=int, default=0, help="retry a failed flow up to N times (default 0)")
    ap.add_argument("--repeat", type=int, default=1, metavar="N",
                    help="run the selected flows N times back to back on the same fabric, with no cleanup in between "
                         "(plan 12 U8.1: proves a flow leaves nothing behind that breaks its own next run)")
    ap.add_argument("--runtime-budget", type=int, default=RUNTIME_BUDGET_S, metavar="SECONDS",
                    help="flag flows slower than this in the run summary (default 480; opt-in flows are exempt)")
    ap.add_argument("--fail-fast", action="store_true", help="stop on first flow failure")
    ap.add_argument("--allow-fallbacks", action="store_true",
                    help="allow API fallbacks without failing the flow (for demo recording)")
    ap.add_argument("--only-preflight", action="store_true", help="check the environment, change nothing")
    ap.add_argument("--manifest", metavar="PATH",
                    help="reuse an existing persona-fabric manifest instead of provisioning a new run "
                         "(its accounts are not deactivated on exit)")
    ap.add_argument("--keep-accounts", action="store_true",
                    help="don't deactivate the accounts this run provisioned when it exits")
    ap.add_argument("--cleanup", action="store_true",
                    help="with --manifest PATH: deactivate that run's accounts (e2e-personas.py --cleanup) and exit")
    return ap


def print_flow_list() -> int:
    flows = list_flows()
    if not flows:
        print("No flows registered yet.")
        return 0
    print(f"{'ID':<30} {'ACTORS':<24} {'PERSONAS':<12} {'TITLE'}")
    print("-" * 96)
    for f in flows:
        actors = ",".join(f.actors)
        p = f.personas
        personas = f"H{p.homeowners}/T{p.tradies}/S{p.staff}"
        note = f" [PARKED: {f.parked}]" if f.parked else (f" [OPT-IN: {f.opt_in}]" if f.opt_in else "")
        print(f"{f.id:<30} {actors:<24} {personas:<12} {f.title}{note}")
    return 0


def read_payment_header() -> dict | None:
    """Best-effort read of Payments.Mode and Fees.TrialActive for preflight & report headers (E1.5)."""
    email, password = superadmin_creds()
    tok = try_login(email, password)
    if not tok:
        return None
    status, body = http("GET", f"{API}/admin/settings/payments", token=tok)
    if status == 200 and isinstance(body, dict):
        return {"mode": body.get("mode"), "trialActive": body.get("trialActive")}
    return None


def _has_direct_flows(flows: list[Flow]) -> bool:
    return any(f.id.startswith("direct_") or f.id == "admin_direct_ops" for f in flows)


def preflight(args, flows: list[Flow]) -> tuple[dict[str, str], PersonaNeeds]:
    log("demo", "preflight")
    require_local_stack()
    status, _ = http("POST", f"{API}/auth/login", {})
    if status == 0:
        die(f"API not reachable at {API} — start the stack: `docker compose up -d`")
    pay_hdr = read_payment_header()
    if pay_hdr:
        log("demo", f"payment settings: Payments.Mode={pay_hdr.get('mode')} Fees.TrialActive={pay_hdr.get('trialActive')}")

    all_actors = tuple(dict.fromkeys(a for f in flows for a in f.actors))
    needs = PersonaNeeds.merge(f.personas for f in flows)

    if any(a in ("homeowner", "tradie") for a in all_actors):
        if not Path(FLUTTER).exists() and not shutil.which(FLUTTER):
            die(f"flutter not found ({FLUTTER}); set FLUTTER_BIN")

    if "admin" in all_actors:
        if not (WEB / "node_modules" / "@playwright").exists():
            die("web/node_modules missing Playwright — run `npm ci` in web/")
        if not any((Path.home() / "Library/Caches/ms-playwright").glob("chromium-*")):
            die("Playwright Chromium missing — run `npx playwright install chromium` in web/")
        if not WEB_FLOW_RUNNER.is_file():
            die(f"web flow runner missing: {WEB_FLOW_RUNNER}")

    if args.manifest:
        manifest = load_manifest(
            Path(args.manifest),
            required_roles=needs.required_roles(),
            min_counts=needs.as_counts(),
        )
        for w in check_fabric(manifest, required_roles=needs.required_roles(), direct_mode=_has_direct_flows(flows)):
            log("demo", f"note: {w}")
        log("demo", f"manifest OK: run {manifest.get('runId')} ({args.manifest})")
    else:
        if http("GET", f"{PERSONAS.mailhog_base()}/api/v2/messages?limit=1")[0] != 200:
            die(f"MailHog not reachable at {PERSONAS.mailhog_base()} — e2e-personas.py reads OTPs from it "
                "(`docker compose up -d`), or pass --manifest PATH to reuse a fabric run")
        try:
            PERSONAS.admin_login()
        except PERSONAS.Unreachable as err:
            die(str(err))
        log("demo", f"personas will be provisioned fresh (H={needs.homeowners}, T={needs.tradies}, S={needs.staff})")

    sim_udids = pick_simulators_for(all_actors, args.homeowner_udid, args.tradie_udid)
    if sim_udids:
        log("demo", " | ".join(f"{role} sim {udid}" for role, udid in sim_udids.items()))
    return sim_udids, needs


def _dart_cmd(flow: Flow, persona: str, udid: str, manifest_path: Path, ctl: str, args) -> list[str]:
    return [
        FLUTTER, "test", "integration_test/flow_runner_test.dart", "--reporter", "expanded",
        "--device-id", udid,
        "--dart-define", f"FLOW={flow.id}",
        "--dart-define", f"FIXO_PERSONA={persona}",
        "--dart-define", f"E2E_MANIFEST={manifest_path}",
        "--dart-define", f"DEMO_CTL={ctl}",
        "--dart-define", f"DEMO_PACE={int(args.pace)}",
        "--dart-define", f"DEMO_THEME={args.theme}",
        "--dart-define", "FIXO_DISABLE_PUSH=true",
    ]


def run_single_flow(
    flow: Flow,
    args,
    manifest_path: Path,
    manifest: dict,
    sim_udids: dict[str, str],
    run_dir: Path,
    provisioned: bool,
    interactive_countdown: bool,
) -> tuple[bool, str | None]:
    """Execute one flow end-to-end: pre_roll -> actors -> go -> post_asserts -> report."""
    t_flow = time.time()
    flow_dir = run_dir / flow.id
    if getattr(args, "_run_no", 1) > 1:
        flow_dir = run_dir / f"{flow.id}-run{args._run_no}"
    flow_dir.mkdir(parents=True, exist_ok=True)
    show = Show(args.say)
    server = start_signal_server(show, args.port)
    ctl = f"http://127.0.0.1:{args.port}"

    if args.capture_sims and flow.mobile_actors:
        show.step_callbacks.append(
            make_sim_capture_callback(show, flow_dir, sim_udids.get("homeowner"), sim_udids.get("tradie"))
        )

    if flow.job_scenarios:
        show.on_data = make_job_recorder(manifest_path, flow.job_scenarios)

    ctx = FlowContext(
        flow=flow,
        manifest_path=manifest_path,
        manifest=manifest,
        run_dir=flow_dir,
        show=show,
        ctl=ctl,
    )

    actors: list[Actor] = []
    recorder: subprocess.Popen | None = None
    ok = False
    err_msg: str | None = None
    try:
        if flow.pre_roll:
            log("demo", f"[{flow.id}] running pre-roll")
            seed_data = flow.pre_roll(ctx) or {}
            for k, v in seed_data.items():
                ctx.data[str(k)] = str(v)
                http("POST", f"{ctl}/data/{k}", {"value": str(v)})

        if flow.has_admin:
            sa_email, sa_password = superadmin_creds()  # the web scenes read env only
            admin = Actor(
                "admin",
                ["node", str(WEB_FLOW_RUNNER)],
                REPO,
                {
                    **os.environ,
                    "FIXO_ADMIN_EMAIL": sa_email,
                    "FIXO_ADMIN_PASSWORD": sa_password,
                    "FLOW": flow.id,
                    "E2E_MANIFEST": str(manifest_path),
                    "DEMO_CTL": ctl,
                    "DEMO_PACE": str(args.pace),
                    "DEMO_WINDOW": args.window,
                    "DEMO_WEB_URL": f"http://localhost:{args.web_port}",
                    "DEMO_API_URL": API,
                },
                flow_dir / "admin.log",
            )
            actors.append(admin)
            wait_for(show, "admin_ready", actors, 120, "the admin browser")
            log("admin", f"[{flow.id}] browser ready")

        # Flutter builds share mobile/build, so bring simulators up one at a time.
        for persona in flow.mobile_actors:
            log(persona, f"[{flow.id}] building + launching app…")
            a = Actor(
                persona,
                _dart_cmd(flow, persona, sim_udids[persona], manifest_path, ctl, args),
                MOBILE,
                {**os.environ},
                flow_dir / f"{persona}.log",
            )
            actors.append(a)
            wait_for(show, f"{persona}_ready", actors, args.build_timeout, f"the {persona} simulator")
            log(persona, f"[{flow.id}] app ready")

        if not args.no_arrange and len(flow.mobile_actors) == 2:
            try:
                arrange_windows(sim_udids["homeowner"], sim_udids["tradie"])
            except Exception:  # noqa: BLE001
                pass

        if interactive_countdown:
            if args.wait_enter:
                input(paint("demo", f"\n[{flow.id}] Ready. Start your recording, then press Enter… "))
            elif args.countdown > 0:
                print(paint("demo", f"\n[{flow.id}] Ready. Starting in {args.countdown}s…"))
                for i in range(args.countdown, 0, -1):
                    print(f"\r  {i:>2}s ", end="", flush=True)
                    time.sleep(1)
                print()

        if args.record:
            recorder = start_recording(flow_dir / "recording.mov")

        show.t0 = time.time()
        http("POST", f"{ctl}/signal/go")
        log("demo", f"[{flow.id}] ▶ go")

        flow_timeout = args.timeout or flow.timeout_s or 1800
        deadline = time.time() + flow_timeout
        expected = flow.expected_done_signals
        while True:
            snap = show.snapshot()["signals"]
            if all(sig in snap for sig in expected):
                break
            if time.time() >= deadline:
                missing = [sig for sig in expected if sig not in snap]
                raise RuntimeError(f"[{flow.id}] timed out after {flow_timeout}s waiting for {missing}")
            for a in actors:
                if not a.alive() and f"{a.name}_done" not in snap and a.proc.returncode not in (0, None):
                    raise RuntimeError(
                        f"[{flow.id}] {a.name} failed (exit {a.proc.returncode})\n  " + "\n  ".join(a.tail[-15:])
                    )
            time.sleep(1)

        for a in actors:
            try:
                a.proc.wait(timeout=60)
            except subprocess.TimeoutExpired:
                pass
        if not all(a.proc.returncode in (0, None) for a in actors):
            bad = [f"{a.name}={a.proc.returncode}" for a in actors if a.proc.returncode not in (0, None)]
            raise RuntimeError(f"[{flow.id}] actor(s) exited non-zero: {', '.join(bad)}")

        if flow.post_asserts:
            log("demo", f"[{flow.id}] running post-assertions")
            ctx.data.update(show.snapshot()["data"])
            flow.post_asserts(ctx)

        if show.gaps and not flow.native_gaps:
            raise RuntimeError(
                f"[{flow.id}] Demo.gap recorded ({show.gaps[0]['message']}) but Flow.native_gaps is empty"
            )
        if show.fallbacks and not getattr(args, "allow_fallbacks", False):
            summary = "; ".join(f"[{f['actor']}] {f['message']}" for f in show.fallbacks)
            raise RuntimeError(
                f"[{flow.id}] {len(show.fallbacks)} API fallback(s) recorded "
                f"(pass --allow-fallbacks to ignore): {summary}"
            )

        ok = True
    except KeyboardInterrupt:
        err_msg = "interrupted"
        raise
    except Exception as err:  # noqa: BLE001
        err_msg = str(err)
        log("warn", f"[{flow.id}] {err_msg}")
    finally:
        stop_recording(recorder)
        for a in actors:
            a.stop()
        server.shutdown()
        server.server_close()
        if flow.cleanup:
            try:
                flow.cleanup(ctx)
            except Exception as cleanup_err:  # noqa: BLE001 - never mask the run's own result
                log("warn", f"[{flow.id}] cleanup failed: {cleanup_err}")
        write_report(show, flow_dir, ok, manifest_path, provisioned,
                     native_gaps=native_gap_lines(flow, linz_key_present(REPO / ".env")),
                     runtime_s=time.time() - t_flow,
                     payment_settings=read_payment_header())

    return ok, err_msg


def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)

    if args.list:
        return print_flow_list()

    if args.cleanup:
        if not args.manifest:
            die("--cleanup needs --manifest PATH")
        require_local_stack()
        return 0 if cleanup_fabric(Path(args.manifest).resolve()) else 1

    try:
        selected = resolve_flows(
            args.flows,
            run_all=args.all,
            tour=args.tour,
            skip=args.skip.split(",") if args.skip else (),
            only=args.only.split(",") if args.only else (),
        )
    except (KeyError, ValueError) as err:
        die(str(err))

    if not selected:
        die("no flows matched selection (check --list, --only, --skip)")

    if args.repeat < 1:
        die("--repeat must be >= 1")
    if args.timeout:
        set_poll_timeout(args.timeout)

    sim_udids, needs = preflight(args, selected)
    if args.only_preflight:
        log("demo", f"preflight OK ({len(selected)} flow(s))")
        return 0

    run_dir = Path(tempfile.gettempdir()) / "fixo-e2e" / time.strftime("%Y%m%d-%H%M%S")
    run_dir.mkdir(parents=True, exist_ok=True)
    log("demo", f"logs: {run_dir}")

    vite: subprocess.Popen | None = None
    manifest_path: Path | None = None
    provisioned = False
    pay_hdr: dict | None = None
    verification_before: dict | None = None
    rows: list[tuple[str, float, str | None]] = []
    results: list[dict] = []
    t_start = time.time()

    try:
        if any(f.has_admin for f in selected):
            vite = ensure_web(args.web_port)

        if args.manifest:
            manifest_path = Path(args.manifest).resolve()
        else:
            prefix = selected[0].id if len(selected) == 1 else "tour"
            manifest_path = provision_fabric(
                run_dir,
                run_prefix=prefix[:16],
                homeowners=needs.homeowners,
                tradies=needs.tradies,
                staff=needs.staff,
            )
            provisioned = True

        manifest = load_manifest(
            manifest_path,
            required_roles=needs.required_roles(),
            min_counts=needs.as_counts(),
        )
        log("demo", f"persona fabric run {manifest.get('runId')} -> {manifest_path}")

        verification_before = pin_staff_verification(True)
        linz = linz_key_present(REPO / ".env")
        pay_hdr = read_payment_header()
        if _has_direct_flows(selected):
            ensure_fee_account()
        stop = False
        for run_no in range(1, args.repeat + 1):
            if args.repeat > 1:
                log("demo", f"=== back-to-back run {run_no}/{args.repeat} (same fabric, no cleanup) ===")
            args._run_no = run_no
            for idx, flow in enumerate(selected):
                attempts = max(1, args.retry + 1)
                flow_ok = False
                flow_err: str | None = None
                t0 = time.time()
                for attempt in range(1, attempts + 1):
                    if attempt > 1:
                        log("demo", f"[{flow.id}] retry {attempt - 1}/{args.retry}")
                    flow_ok, flow_err = run_single_flow(
                        flow, args, manifest_path, manifest, sim_udids, run_dir,
                        provisioned, interactive_countdown=(run_no == 1 and idx == 0 and attempt == 1),
                    )
                    if flow_ok:
                        break
                dt = time.time() - t0
                label = flow.id if args.repeat == 1 else f"{flow.id}#{run_no}"
                rows.append((label, dt, None if flow_ok else (flow_err or "failed")))
                slow = over_budget(flow, dt, args.runtime_budget)
                if slow:
                    log("warn", f"[{flow.id}] took {dt:.0f}s, over the {args.runtime_budget}s budget: split it (plan 12 U8.4)")
                results.append({
                    "flow": flow.id, "run": run_no, "ok": flow_ok, "seconds": round(dt, 1),
                    "overBudget": slow, "optIn": bool(flow.opt_in),
                    "nativeGaps": native_gap_lines(flow, linz),
                    **({"error": flow_err} if flow_err else {}),
                })
                if not flow_ok and args.fail_fast:
                    log("warn", f"stopping early (--fail-fast) after {flow.id} failed")
                    stop = True
                    break
            if stop:
                break
    except KeyboardInterrupt:
        log("warn", "interrupted")
    finally:
        restore_staff_verification(verification_before)
        if vite:
            vite.terminate()
        if rows:
            write_junit(run_dir / "junit.xml", rows, time.time() - t_start)
            write_summary(run_dir, results, args.runtime_budget, payment_settings=pay_hdr)
        if provisioned and manifest_path and not args.keep_accounts:
            cleanup_fabric(manifest_path)

    expected_rows = len(selected) * args.repeat
    passed = sum(1 for _, _, e in rows if e is None)
    failed = len(rows) - passed
    print()
    log("demo", f"{'PASS' if failed == 0 and len(rows) == expected_rows else 'FAIL'} — "
                f"{passed}/{expected_rows} flow run(s) passed in {time.time() - t_start:.1f}s")
    log("demo", f"reports + logs: {run_dir}")
    return 0 if (failed == 0 and len(rows) == expected_rows) else 1


if __name__ == "__main__":
    sys.exit(main())

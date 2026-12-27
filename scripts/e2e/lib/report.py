"""Run reports (moved from scripts/e2e-demo.py and scripts/e2e-journey.py, plan 12 U1.1/U1.2)."""
from __future__ import annotations

import json
import os
from pathlib import Path
from xml.sax.saxutils import quoteattr

from .stage import Show

# Plan 12 U8.4: a flow that runs longer than this is split, unless it is opt-in (booking_no_show waits 17 minutes by design).
RUNTIME_BUDGET_S = 480


def linz_key_present(env_file: Path | None = None) -> bool:
    """Whether LINZ_API_KEY is set in the environment or in the repo `.env` (the backend reads it from there)."""
    if os.environ.get("LINZ_API_KEY", "").strip():
        return True
    if env_file and env_file.is_file():
        for line in env_file.read_text().splitlines():
            k, _, v = line.partition("=")
            if k.strip() == "LINZ_API_KEY" and v.strip().strip("'\""):
                return True
    return False


def native_gap_lines(flow, linz_present: bool) -> list[str]:
    """Native gaps for a flow's report: static ones plus the LINZ fallback when the key is missing."""
    lines = list(getattr(flow, "native_gaps", ()) or ())
    if getattr(flow, "uses_linz", False) and not linz_present:
        lines.append("LINZ_API_KEY is not set: address entry falls back to the API instead of the native lookup.")
    return lines


def over_budget(flow, seconds: float, budget: int = RUNTIME_BUDGET_S) -> bool:
    return bool(seconds > budget and not getattr(flow, "opt_in", None))


def write_report(show: Show, run_dir: Path, ok: bool, manifest_path: Path | None = None,
                 provisioned: bool = False, native_gaps: list[str] | None = None,
                 runtime_s: float | None = None, payment_settings: dict | None = None) -> None:
    jobs: list = []
    run_id = None
    if manifest_path and manifest_path.is_file():
        try:
            m = json.loads(manifest_path.read_text())
            run_id = m.get("runId")
            jobs = [j for j in m.get("jobs", []) if str(j.get("scenario", "")).startswith("demo")]
        except ValueError:
            pass
    (run_dir / "timeline.json").write_text(json.dumps(
        {"ok": ok, "manifest": str(manifest_path) if manifest_path else None, "runId": run_id,
         "provisionedByDemo": provisioned, "demoJobs": jobs, "steps": show.steps, "notes": show.notes,
         "gaps": show.gaps, "fallbacks": show.fallbacks,
         "nativeGaps": native_gaps or [], "runtimeSeconds": None if runtime_s is None else round(runtime_s, 1),
         "paymentSettings": payment_settings}, indent=2))
    lines = ["# e2e demo timeline", ""]
    if payment_settings:
        lines += [f"Payment settings: `Payments.Mode={payment_settings.get('mode')}`, "
                  f"`Fees.TrialActive={payment_settings.get('trialActive')}`", ""]
    if manifest_path:
        lines += [f"Persona fabric run `{run_id}` — manifest `{manifest_path}`"
                  + (" (provisioned by this demo)" if provisioned else " (reused)"),
                  "Demo jobs: " + (", ".join(f"{j['id']} ({j['scenario']})" for j in jobs) or "none recorded"), ""]
    if runtime_s is not None:
        lines += [f"Runtime: {int(runtime_s // 60)}m{int(runtime_s % 60):02d}s", ""]
    lines += ["| time | actor | scene |", "|---|---|---|"]
    for s in show.steps:
        m, sec = divmod(int(s["t"]), 60)
        lines.append(f"| {m:02d}:{sec:02d} | {s['actor']} | {s['title']} |")
    if show.fallbacks:
        lines += ["", "## API fallbacks", ""] + [f"- [{n['actor']}] {n['message']}" for n in show.fallbacks]
    if show.gaps:
        lines += ["", "## Recorded gaps", ""] + [f"- [{n['actor']}] {n['message']}" for n in show.gaps]
    if show.notes:
        lines += ["", "## Notes", ""] + [f"- [{n['actor']}] {n['message']}" for n in show.notes]
    if native_gaps:
        lines += ["", "## Native gaps", ""] + [f"- {g}" for g in native_gaps]
    (run_dir / "timeline.md").write_text("\n".join(lines) + "\n")


def write_junit(path, rows, total):
    fails = sum(1 for _, _, e in rows if e)
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<testsuite name="e2e-journey" tests="%d" failures="%d" time="%.2f">' % (len(rows), fails, total),
    ]
    for name, dt, err in rows:
        lines.append('  <testcase classname="journey" name=%s time="%.2f"%s' % (
            quoteattr(name), dt, ">" if err else "/>"))
        if err:
            lines.append("    <failure message=%s/>" % quoteattr(err))
            lines.append("  </testcase>")
    lines.append("</testsuite>")
    with open(path, "w") as f:
        f.write("\n".join(lines) + "\n")


def write_summary(run_dir: Path, results: list[dict], budget: int = RUNTIME_BUDGET_S,
                  payment_settings: dict | None = None) -> None:
    """Run-level summary (plan 12 U8.3, U8.4): one row per flow run with runtime, over-budget marker and native gaps.

    Each result: {flow, run, ok, seconds, overBudget, optIn, nativeGaps}.
    """
    (run_dir / "summary.json").write_text(json.dumps(
        {"budgetSeconds": budget, "paymentSettings": payment_settings, "results": results}, indent=2))
    lines = ["# e2e run summary", ""]
    if payment_settings:
        lines += [f"Payment settings: `Payments.Mode={payment_settings.get('mode')}`, "
                  f"`Fees.TrialActive={payment_settings.get('trialActive')}`", ""]
    lines += [f"Runtime budget per flow: {budget // 60} min (opt-in flows exempt).", "",
              "| flow | run | result | runtime | note |", "|---|---|---|---|---|"]
    for r in results:
        m, sec = divmod(int(r["seconds"]), 60)
        note = "OVER BUDGET: split this flow" if r.get("overBudget") else ("opt-in, exempt" if r.get("optIn") else "")
        lines.append(f"| {r['flow']} | {r['run']} | {'PASS' if r['ok'] else 'FAIL'} | {m}m{sec:02d}s | {note} |")
    gaps = [(r["flow"], g) for r in results if r["run"] == 1 for g in r.get("nativeGaps", [])]
    if gaps:
        lines += ["", "## Native gaps", ""] + [f"- **{f}**: {g}" for f, g in gaps]
    (run_dir / "summary.md").write_text("\n".join(lines) + "\n")

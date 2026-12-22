"""Persona-fabric glue (moved from scripts/e2e-demo.py, plan 12 U1.1).

Provisions / reuses / cleans up a fabric run through scripts/e2e-personas.py (real signup,
OTP and credential review, never DB writes) and records flow jobs in the manifest.
`PERSONAS` is the loaded e2e-personas.py module (hyphenated file name, so imported by path).
"""
from __future__ import annotations

import importlib.util
import json
import os
import re
import subprocess
import sys
import threading
import time
from pathlib import Path

from . import REPO, SCRIPTS
from .api import API, http, superadmin_creds, try_login as login
from .stage import die, log


def _load_script(name: str, filename: str):
    """Import a hyphen-named sibling script so flows reuse the fabric's own helpers."""
    spec = importlib.util.spec_from_file_location(name, SCRIPTS / filename)
    mod = importlib.util.module_from_spec(spec)  # type: ignore[arg-type]
    sys.modules[name] = mod
    spec.loader.exec_module(mod)  # type: ignore[union-attr]
    return mod


PERSONAS = _load_script("e2e_personas", "e2e-personas.py")  # provisioning, credential upload, payout details

def require_local_stack() -> None:
    """Same safety rule as the fabric: local docker stack only."""
    try:
        PERSONAS.api_base()
        PERSONAS.mailhog_base()
    except PERSONAS.Unreachable as err:
        die(str(err))


def load_manifest(
    path: Path,
    required_roles: tuple[str, ...] = ("homeowner", "tradie", "staff"),
    min_counts: dict[str, int] | None = None,
) -> dict:
    try:
        m = json.loads(Path(path).read_text())
    except (OSError, ValueError) as err:
        die(f"cannot read manifest {path}: {err}")
    if m.get("schemaVersion") != 1:
        die(f"manifest {path} has schemaVersion {m.get('schemaVersion')!r}, expected 1")
    missing = [r for r in required_roles if persona_of(m, r) is None]
    if missing:
        die(f"manifest {path} has no {'/'.join(missing)} persona — "
            "(provision with e2e-personas.py)")
    if min_counts:
        for role, needed in min_counts.items():
            if needed <= 0:
                continue
            have = len([p for p in m.get("personas", []) if p.get("role") == role])
            if have < needed:
                die(f"manifest {path} has {have} {role}(s), but flow needs {needed}")
    return m


def persona_of(manifest: dict, role: str) -> dict | None:
    return next((p for p in manifest.get("personas", []) if p.get("role") == role), None)


def check_fabric(
    manifest: dict,
    required_roles: tuple[str, ...] = ("homeowner", "tradie", "staff"),
    direct_mode: bool = False,
) -> list[str]:
    """Read-only: every required persona must log in and the tradie must be verified. Returns warnings."""
    warnings: list[str] = []
    tokens = {}
    for role in required_roles:
        p = persona_of(manifest, role)
        if not p:
            die(f"manifest has no {role} persona")
        tokens[role] = login(p["email"], p["password"])
        if not tokens[role]:
            die(f"cannot log in as manifest {role} {p['email']} (deactivated by --cleanup? re-provision)")
    if "tradie" not in tokens:
        return warnings
    prof = http("GET", f"{API}/profile", token=tokens["tradie"])[1] or {}
    if prof.get("isVerified") is not True:
        die("manifest tradie is not verified — fabric personas must hold an approved Identity document (13b D3)")
    ready = (http("GET", f"{API}/tradie/readiness", token=tokens["tradie"])[1] or {})
    if ready.get("state") != "live":
        warnings.append(f"manifest tradie readiness is {ready.get('state')!r} (missing {ready.get('missing')}), not 'live'; "
                        "the manifest predates the 13b fabric — re-provision (e2e-personas.py) for flows that depend on setup state")
    if prof.get("bankAccountNumber") and prof.get("bankAccountVerified") is not True:
        warnings.append("manifest tradie payout account is not staff-checked (13b A7/A11): their payouts stay Pending "
                        "until checked — re-provision, or flows that pay out will hold the payout")
    if prof.get("isAvailable") is False:
        warnings.append("manifest tradie is unavailable; the demo will set availability through the API")
    if not prof.get("bankAccountNumber") or not prof.get("bankAccountName"):
        warnings.append("manifest tradie has no payout/pay-to bank details; the demo will add them through the API "
                        "(e2e-personas.py ensure_payout_details) so payout and Direct pay-to scenes can run")
    if direct_mode:
        tok = tokens.get("staff") or login(*superadmin_creds())
        if tok:
            st, body = http("GET", f"{API}/admin/settings/payments", token=tok)
            if st == 200 and isinstance(body, dict):
                if not str(body.get("accountName") or "").strip() or not str(body.get("accountNumber") or "").strip():
                    warnings.append("platform fee account (Fees.AccountName / Fees.AccountNumber) is not set; "
                                    "Direct fee statement flows need a configured fee account")
    return warnings


def ensure_fee_account(token: str | None = None) -> None:
    """Ensure Fees.AccountName / AccountNumber are populated when Direct flows run."""
    from .settings import get_payment_settings, set_payment_settings

    cur = get_payment_settings(token)
    updates: dict[str, object] = {}
    if not str(cur.get("accountName") or "").strip():
        updates["accountName"] = "TradieHunter Fees Ltd"
    if not str(cur.get("accountNumber") or "").strip():
        updates["accountNumber"] = "01-0101-0101010-00"
    if not str(cur.get("referenceFormat") or "").strip():
        updates["referenceFormat"] = "TH-FEE-{statementId}"
    if updates:
        set_payment_settings(token=token, **updates)
        log("demo", "configured default test fee account in payment settings for Direct flows")


def provision_fabric(run_dir: Path, run_prefix: str = "demo", homeowners: int = 1, tradies: int = 1,
                     staff: int = 1) -> Path:
    """Runs e2e-personas.py for this run and returns the manifest path it reports.

    Per-flow sizing (plan 12 U2.3) passes the minimum persona counts; defaults match the old demo."""
    run_id = run_prefix + time.strftime("%m%d%H%M%S")
    cmd = [sys.executable, str(REPO / "scripts" / "e2e-personas.py"), "--run-id", run_id,
           "--homeowners", str(homeowners), "--tradies", str(tradies), "--staff", str(staff), "--retry", "2"]
    log("demo", f"provisioning personas: {' '.join(cmd[1:])}")
    proc = subprocess.Popen(cmd, cwd=REPO, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    lines: list[str] = []
    for line in proc.stdout:  # type: ignore[union-attr]
        lines.append(line.rstrip())
        if line.strip():
            log("demo", f"personas | {line.rstrip()}")
    proc.wait()
    (run_dir / "personas.log").write_text("\n".join(lines) + "\n")
    found = re.search(r"^MANIFEST=(.+)$", "\n".join(lines), re.M)
    if proc.returncode != 0 or not found:
        partial = re.search(r"partial manifest: (.+?)\)", "\n".join(lines))
        if partial and Path(partial.group(1)).is_file():  # don't leave half a run active
            cleanup_fabric(Path(partial.group(1)))
        die(f"persona provisioning failed (exit {proc.returncode}); see {run_dir / 'personas.log'}")
    return Path(found.group(1)).resolve()


def cleanup_fabric(manifest_path: Path) -> bool:
    """e2e-personas.py --cleanup: deactivates the run's qa+ accounts (rows stay, logins stop)."""
    log("demo", f"deactivating personas of {manifest_path}")
    proc = subprocess.run([sys.executable, str(REPO / "scripts" / "e2e-personas.py"), "--cleanup", str(manifest_path)],
                          cwd=REPO, capture_output=True, text=True)
    for line in (proc.stdout + proc.stderr).splitlines():
        if line.strip():
            log("demo", f"cleanup | {line}")
    if proc.returncode != 0:
        log("warn", f"persona cleanup reported failures (exit {proc.returncode})")
    return proc.returncode == 0


# ── Manifest job recording ─────────────────────────────────────────────────────


def record_job(manifest_path: Path, job_id: int, scenario: str) -> bool:
    """Append a job to the manifest's `jobs` array (same shape as e2e-journey.py's record_job:
    {id, scenario, homeownerEmail, tradieEmail} of the first persona of each role). Atomic write.
    Returns False when the job was already recorded."""
    path = str(manifest_path)
    with open(path) as fh:
        m = json.load(fh)
    if any(j.get("id") == job_id for j in m.get("jobs", [])):
        return False
    ho, tr = persona_of(m, "homeowner"), persona_of(m, "tradie")
    m.setdefault("jobs", []).append(
        {"id": job_id, "scenario": scenario, "homeownerEmail": ho["email"], "tradieEmail": tr["email"]}
    )
    tmp = path + ".tmp"
    with open(tmp, "w") as fh:
        json.dump(m, fh, indent=2)
        fh.write("\n")
    os.replace(tmp, path)
    return True


def make_job_recorder(manifest_path: Path, scenarios: dict[str, str]):
    """on_data hook: `scenarios` maps a signal-server data key to the scenario name recorded in the
    manifest (e.g. {"job": "demo", "dispute_job": "demo-dispute"})."""
    lock = threading.Lock()

    def record(key: str, value: str) -> None:
        scenario = scenarios.get(key)
        if not scenario or not value.isdigit():
            return
        with lock:
            if record_job(manifest_path, int(value), scenario):
                log("demo", f"recorded job {value} in manifest as scenario '{scenario}'")

    return record

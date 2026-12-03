"""HTTP, polling and upload helpers (moved unchanged from scripts/e2e-journey.py, plan 12 U1.2).

Two flavours on purpose:
  * `get/post/delete/_request` raise StepFailed on HTTP >= 400 and parse money as Decimal.
  * `http` never raises (status 0 = unreachable); `try_login` returns a token or None.
Only ever points at the local docker stack: call `require_local()` first.
"""
from __future__ import annotations

import base64
import email as email_mod
import json
import os
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from decimal import Decimal

API_BASE = os.environ.get("FIXO_API_URL", "http://localhost:5000").rstrip("/")
API = API_BASE + "/api"

HTTP_TIMEOUT = 15
POLL_TIMEOUT = 45
POLL_INTERVAL = 2

# Smallest valid PNG; a unique suffix defeats the server's receipt dedupe.
_PNG = base64.b64decode(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
)


class StepFailed(Exception):
    pass


class Unreachable(Exception):
    pass


def require_local():
    host = (urllib.parse.urlparse(API_BASE).hostname or "").lower()
    if host not in ("localhost", "127.0.0.1", "::1"):
        raise Unreachable("refusing FIXO_API_URL %r: not localhost (local docker stack only)" % API_BASE)


def set_poll_timeout(seconds):
    """`--timeout` hook. (In e2e-journey.py the old `global POLL_TIMEOUT` assignment never reached
    poll(), whose default was bound at definition time; this makes the flag actually work.)"""
    global POLL_TIMEOUT
    POLL_TIMEOUT = int(seconds)


# ── Raising, Decimal-aware client ────────────────────────────────────────────


def _json_default(o):
    """Request bodies may carry Decimal amounts: integral values go out as ints
    (exact), others as floats (fine for the 2dp test amounts used here)."""
    if isinstance(o, Decimal):
        return int(o) if o == o.to_integral_value() else float(o)
    raise TypeError("cannot serialise %r" % (o,))


def _request(method, path, token=None, body=None, raw=None, content_type=None):
    headers = {}
    data = None
    if token:
        headers["Authorization"] = "Bearer " + token
    if raw is not None:
        data, headers["Content-Type"] = raw, content_type
    elif body is not None:
        data, headers["Content-Type"] = json.dumps(body, default=_json_default).encode(), "application/json"
    req = urllib.request.Request(API + path, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=HTTP_TIMEOUT) as r:
            status, text = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        status, text = e.code, e.read().decode("utf-8", "replace")
    except (urllib.error.URLError, OSError) as e:
        raise Unreachable("%s %s: %s" % (method, path, e))
    if status >= 400:
        raise StepFailed("%s %s -> HTTP %d: %s" % (method, path, status, text[:300]))
    if status == 204 or not text.strip():
        return None
    try:
        # Money is a JSON number server-side; parse it as Decimal so amounts
        # are compared exactly (never through binary floats).
        return json.loads(text, parse_float=Decimal)
    except ValueError:
        return {"_raw": text}


def get(path, token=None):
    return _request("GET", path, token)


def post(path, token=None, body=None):
    return _request("POST", path, token, body if body is not None else {})


def delete(path, token=None):
    return _request("DELETE", path, token)


def _upload_png(path, field_name, filename, token):
    boundary = "fixojourney%d" % int(time.time() * 1000)
    payload = _PNG + ("|fixo-journey-%d" % time.time_ns()).encode()
    head = (
        '--%s\r\nContent-Disposition: form-data; name="%s"; '
        'filename="%s"\r\nContent-Type: image/png\r\n\r\n' % (boundary, field_name, filename)
    ).encode()
    tail = ("\r\n--%s--\r\n" % boundary).encode()
    return _request(
        "POST",
        path,
        token,
        raw=head + payload + tail,
        content_type="multipart/form-data; boundary=" + boundary,
    )


def upload_receipt(job_id, token):
    return _upload_png("/jobs/%d/payment/upload-receipt" % job_id, "receipt", "receipt.png", token)


def upload_photo(job_id, token):
    return _upload_png("/jobs/%d/photos" % job_id, "files", "issue.png", token)


def upload_credential(token: str, filename: str, cred_type: str) -> int:
    """POST /tradie/credentials (multipart) as the tradie; returns the credential id."""
    boundary = "fixocred%d" % int(time.time() * 1000)
    payload = _PNG + ("|fixo-cred-%d" % time.time_ns()).encode()
    parts = [
        ('--%s\r\nContent-Disposition: form-data; name="type"\r\n\r\n%s\r\n' % (boundary, cred_type)).encode(),
        (
            '--%s\r\nContent-Disposition: form-data; name="file"; '
            'filename="%s"\r\nContent-Type: image/png\r\n\r\n' % (boundary, filename)
        ).encode(),
        payload,
        ("\r\n--%s--\r\n" % boundary).encode(),
    ]
    cred = _request(
        "POST",
        "/tradie/credentials",
        token,
        raw=b"".join(parts),
        content_type="multipart/form-data; boundary=" + boundary,
    )
    cred_id = (cred or {}).get("id")
    if cred_id is None:
        listing = get("/tradie/credentials", token)
        cred_id = (listing[-1] if isinstance(listing, list) and listing else {}).get("id")
    if cred_id is None:
        raise StepFailed("credential upload (%s) returned no id" % filename)
    return int(cred_id)


def _mailhog_base() -> str:
    base = os.environ.get("MAILHOG_URL", "http://localhost:8025").rstrip("/")
    host = (urllib.parse.urlparse(base).hostname or "").lower()
    if host not in ("localhost", "127.0.0.1", "::1"):
        raise Unreachable("refusing MAILHOG_URL %r: not localhost" % base)
    return base


def _message_text(raw: str) -> tuple[str, str]:
    msg = email_mod.message_from_string(raw)
    subject = str(msg.get("Subject") or "")
    parts = []
    for part in msg.walk() if msg.is_multipart() else [msg]:
        ctype = part.get_content_type()
        if ctype in ("text/plain", "text/html"):
            payload = part.get_payload(decode=True)
            if payload is not None:
                parts.append(payload.decode(part.get_content_charset() or "utf-8", errors="replace"))
    return subject, "\n".join(parts)


def mailhog_otp(to_addr: str, subject_has: str = "verification code", timeout: float = 45.0) -> str:
    """Poll MailHog for the newest 6-digit OTP email sent to `to_addr`."""
    url = "%s/api/v2/search?kind=to&query=%s&limit=50" % (_mailhog_base(), urllib.parse.quote(to_addr))
    end = time.time() + timeout
    while True:
        status, body = http("GET", url, timeout=10)
        if status == 200 and isinstance(body, dict):
            for item in (body.get("items") or []):
                raw = (item.get("Raw") or {}).get("Data")
                if not raw:
                    continue
                subject, text = _message_text(raw)
                if subject_has.lower() in subject.lower():
                    m = re.search(r"(?<![\w#])(\d{6})(?![\w])", text)
                    if m:
                        return m.group(1)
        if time.time() >= end:
            raise StepFailed(
                "no MailHog OTP email to %s with subject %r after %ds" % (to_addr, subject_has, timeout)
            )
        time.sleep(1.5)


def register_verified_user(
    email: str,
    password: str,
    first_name: str,
    last_name: str,
    role: str,
) -> tuple[str, str]:
    """Register + MailHog OTP verify-email. Returns (jwt, user_id)."""
    role_code = {"homeowner": 0, "tradie": 1}[role]
    post(
        "/auth/register",
        body={
            "email": email,
            "password": password,
            "firstName": first_name,
            "lastName": last_name,
            "role": role_code,
        },
    )
    code = mailhog_otp(email)
    auth = post("/auth/verify-email", body={"email": email, "code": code}) or {}
    token = auth.get("token")
    if not token:
        raise StepFailed("verify-email for %s returned no token" % email)
    prof = get("/profile", token) or {}
    user_id = str(prof.get("id") or "")
    if not user_id:
        raise StepFailed("profile for %s returned no id" % email)
    return token, user_id


def deactivate_user(user_id: str, staff_token: str, reason: str = "e2e flow cleanup") -> None:
    """Deactivate a throwaway E2E user via admin API (idempotent on 400/404)."""
    http(
        "POST",
        f"{API}/admin/users/{urllib.parse.quote(str(user_id))}/deactivate",
        {"reason": reason},
        token=staff_token,
    )


def login(creds):
    """creds = (email, password). Raises Unreachable with a hint when the account is missing."""
    try:
        body = post("/auth/login", body={"email": creds[0], "password": creds[1]})
    except StepFailed as e:
        raise Unreachable(
            "cannot log in as %s (%s) — run: bash scripts/seed-test-accounts.sh"
            % (creds[0], str(e)[:160].replace("\n", " "))
        )
    token = (body or {}).get("token")
    if not token:
        raise Unreachable("login for %s returned no token: %r" % (creds[0], body))
    return token


def poll(desc, fn, timeout=None):
    timeout = POLL_TIMEOUT if timeout is None else timeout
    end = time.time() + timeout
    last = None
    while time.time() < end:
        last = fn()
        if last:
            return last
        time.sleep(POLL_INTERVAL)
    raise StepFailed("timed out after %ds waiting for: %s" % (timeout, desc))


def status_of(job_id, token):
    return (get("/jobs/%d" % job_id, token) or {}).get("status")


def expect_http_error(desc, fn):
    """Run `fn()` and require it to raise StepFailed (HTTP >= 400)."""
    try:
        res = fn()
    except StepFailed:
        return
    raise StepFailed("expected HTTP >= 400 for %s, got 2xx (%r)" % (desc, res))


def wait_status(job_id, token, expected):
    def check():
        s = status_of(job_id, token)
        return s == expected

    try:
        poll("job %d status == %s" % (job_id, expected), check)
    except StepFailed:
        raise StepFailed(
            "job %d never reached %s (now %s)" % (job_id, expected, status_of(job_id, token))
        )


# ── Superadmin and MailHog helpers for the admin flows (plan 12 U6.4, T1.2 / T1.4) ──


def superadmin_creds() -> tuple[str, str]:
    """Superadmin credentials, same env names and defaults as scripts/e2e-personas.py."""
    return (
        os.environ.get("FIXO_ADMIN_EMAIL", "admin@tradiehunter.nz"),
        os.environ.get("FIXO_ADMIN_PASSWORD", "Admin1!TH"),
    )


def superadmin_token() -> str:
    """Log in as the superadmin or fail naming the env vars to set (never changes anything)."""
    email, password = superadmin_creds()
    token = try_login(email, password)
    if not token:
        raise Unreachable(
            "cannot log in as superadmin %s - set FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD "
            "(admin flows that change settings or invite staff need the superadmin)" % email
        )
    return token


def mailhog_messages(to_addr: str, limit: int = 50) -> list[tuple[str, str]]:
    """Newest-first (subject, text) of every MailHog message to `to_addr`. [] when none or unreachable."""
    url = "%s/api/v2/search?kind=to&query=%s&limit=%d" % (_mailhog_base(), urllib.parse.quote(to_addr), limit)
    status, body = http("GET", url, timeout=10)
    out: list[tuple[str, str]] = []
    if status == 200 and isinstance(body, dict):
        for item in body.get("items") or []:
            raw = (item.get("Raw") or {}).get("Data")
            if raw:
                out.append(_message_text(raw))
    return out


def mailhog_wait(to_addr: str, subject_has: str, timeout: float = 45.0) -> str:
    """Poll MailHog for the newest message to `to_addr` whose subject contains `subject_has`; returns its text."""
    end = time.time() + timeout
    while True:
        for subject, text in mailhog_messages(to_addr):
            if subject_has.lower() in subject.lower():
                return text
        if time.time() >= end:
            raise StepFailed("no MailHog message to %s with subject containing %r after %ds" % (to_addr, subject_has, timeout))
        time.sleep(1.5)


def invite_token_from(body: str) -> str:
    """Staff-invite token from the email text: `token=` in the activation link, else the longest
    base64url word (the invite token is WebEncoders base64url). Same rule as e2e-personas.py."""
    m = re.search(r"token=([^\s\"'&<>]+)", body)
    if m:
        return urllib.parse.unquote(m.group(1))
    candidates = [w for w in body.split() if re.fullmatch(r"[A-Za-z0-9_-]{20,}", w)]
    if candidates:
        return max(candidates, key=len)
    raise StepFailed("could not find an invite token in the staff-invite email")


# ── Non-raising client (used by the stage/fabric preflight and the signal server) ──


def http(method: str, url: str, body: object = None, token: str | None = None, timeout: float = 15):
    """Absolute-URL request. Returns (status, parsed body); status 0 when unreachable. Never raises."""
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data=data, method=method)
    if data is not None:
        req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read().decode()
            try:
                return resp.status, (json.loads(raw) if raw else None)
            except json.JSONDecodeError:
                return resp.status, raw
    except urllib.error.HTTPError as err:
        raw = err.read().decode()
        try:
            return err.code, json.loads(raw) if raw else None
        except json.JSONDecodeError:
            return err.code, raw
    except (urllib.error.URLError, OSError):
        return 0, None


def form_body(fields: dict[str, object], boundary: str) -> bytes:
    """multipart/form-data body with plain text parts only (no files). None values are left out."""
    out = []
    for name, value in fields.items():
        if value is None:
            continue
        out.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n')
    out.append(f"--{boundary}--\r\n")
    return "".join(out).encode()


def http_form(method: str, url: str, fields: dict[str, object], token: str | None = None, timeout: float = 15):
    """Like `http`, but sends `fields` as multipart/form-data (for [FromForm] routes such as refund processing).
    Returns (status, parsed body); status 0 when unreachable. Never raises."""
    boundary = "fixoform%d" % time.time_ns()
    req = urllib.request.Request(url, data=form_body(fields, boundary), method=method)
    req.add_header("Content-Type", f"multipart/form-data; boundary={boundary}")
    if token:
        req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read().decode()
            status = resp.status
    except urllib.error.HTTPError as err:
        raw, status = err.read().decode(), err.code
    except (urllib.error.URLError, OSError):
        return 0, None
    try:
        return status, (json.loads(raw) if raw else None)
    except json.JSONDecodeError:
        return status, raw


def try_login(email: str, password: str) -> str | None:
    status, body = http("POST", f"{API}/auth/login", {"email": email, "password": password})
    return body.get("token") if status == 200 and isinstance(body, dict) else None

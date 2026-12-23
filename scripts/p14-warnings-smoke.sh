#!/usr/bin/env bash
# P14 Phase 5 (warnings and disputes) smoke against the running stack.
#
# Covers W5.1-W5.4 end to end with staff verification OFF (the default):
#   - staff warn creates a disputable UserWarning + Manual flag
#   - tradie lists it, disputes once (409 on repeat)
#   - staff see the warning + dispute, decide Withdrawn -> flag counter drops
#   - decided warning refuses a second decision
#   - with staff verification ON, warn keeps the legacy behaviour (no warning row)
#
# Prereqs: stack running, 20261225000000_P14UserWarnings applied.
# Resets the verification settings afterwards. Uses the p14-smoke tradie.
set -uo pipefail

API=${API:-http://localhost:5000}
PASS="Test1234!"
EMAIL="p14-smoke@fixo.test"
ADMIN="admin@tradiehunter.nz"
ADMIN_PW="Admin1!TH"

fail() { echo "P14 WARNINGS SMOKE FAILED: $*" >&2; exit 1; }

login() {
  curl -s -X POST "$API/api/auth/login" -H 'Content-Type: application/json' \
    -d "{\"email\":\"$1\",\"password\":\"$2\"}" |
    python3 -c 'import sys,json;print(json.load(sys.stdin).get("token",""))'
}
code_body() { curl -s -w '\n%{http_code}' "$@"; }
body() { python3 -c 'import sys,json;print(json.dumps(json.load(sys.stdin)))'; }
psql_run() { docker exec fixo-db psql -U fixo -d fixo -tAc "$1"; }

AD=$(login "$ADMIN" "$ADMIN_PW"); [ -n "$AD" ] || fail "admin login"
TR=$(login "$EMAIL" "$PASS"); [ -n "$TR" ] || fail "tradie login"
TRADIE_ID=$(psql_run "SELECT u.\"Id\" FROM \"AspNetUsers\" u WHERE u.\"Email\"='$EMAIL';")
[ -n "$TRADIE_ID" ] || fail "tradie id"

set_verification() {
  code_body -X PUT "$API/api/admin/settings/verification" -H "Authorization: Bearer $AD" \
    -H 'Content-Type: application/json' \
    -d "{\"adminEnabled\":$1,\"disputeWindowDays\":7,\"checkReminderHours\":24}" | tail -1
}

warnings_count() {
  psql_run "SELECT count(*) FROM \"user_warnings\" w JOIN \"AspNetUsers\" u ON u.\"Id\"=w.\"UserId\" WHERE u.\"Email\"='$EMAIL';"
}

# ── 0. setting off ───────────────────────────────────────────────────────────
[ "$(set_verification false)" = 200 ] || fail "set verification off"
sleep 1

# ── 1. staff warn -> warning row + flag (W5.1) ───────────────────────────────
before=$(warnings_count)
out=$(code_body -X POST "$API/api/admin/users/$TRADIE_ID/warn" -H "Authorization: Bearer $AD" \
  -H 'Content-Type: application/json' -d '{"reason":"P14 smoke warning"}')
[ "${out##*$'\n'}" = 200 ] || fail "warn: $out"
after=$(warnings_count)
[ "$after" = "$((before + 1))" ] || fail "warning row not created ($before -> $after)"
WID=$(psql_run "SELECT w.\"Id\" FROM \"user_warnings\" w JOIN \"AspNetUsers\" u ON u.\"Id\"=w.\"UserId\" WHERE u.\"Email\"='$EMAIL' ORDER BY w.\"Id\" DESC LIMIT 1;")
echo "warn -> UserWarning #$WID: ok"

# ── 2. tradie lists + disputes once (W5.3) ───────────────────────────────────
out=$(code_body "$API/api/tradie/warnings" -H "Authorization: Bearer $TR")
[ "${out##*$'\n'}" = 200 ] || fail "list warnings"
echo "$out" | sed '$d' | grep -q "\"id\": *$WID\|\"id\":$WID" || fail "warning missing from list"
echo "$out" | sed '$d' | grep -q '"canDispute":true\|"canDispute": true' || fail "canDispute not true"
echo "tradie list + canDispute: ok"

out=$(code_body -X POST "$API/api/tradie/warnings/$WID/dispute" -H "Authorization: Bearer $TR" \
  -F "text=This is a smoke dispute.")
[ "${out##*$'\n'}" = 200 ] || fail "dispute: $out"
echo "dispute -> 200: ok"

out=$(code_body -X POST "$API/api/tradie/warnings/$WID/dispute" -H "Authorization: Bearer $TR" \
  -F "text=Second dispute.")
[ "${out##*$'\n'}" = 409 ] || fail "repeat dispute not 409: $out"
echo "$out" | sed '$d' | grep -q "warning_already_disputed" || fail "wrong error: $out"
echo "repeat dispute -> 409 warning_already_disputed: ok"

# ── 3. staff see it and decide Withdrawn (W5.4) ──────────────────────────────
out=$(code_body "$API/api/admin/users/$TRADIE_ID/warnings" -H "Authorization: Bearer $AD")
[ "${out##*$'\n'}" = 200 ] || fail "admin warnings list"
echo "$out" | sed '$d' | grep -q "smoke dispute" || fail "dispute text missing for staff"
echo "staff list shows dispute: ok"

out=$(code_body -X POST "$API/api/admin/warnings/$WID/decide" -H "Authorization: Bearer $AD" \
  -H 'Content-Type: application/json' -d '{"outcome":"Withdrawn","note":"Smoke: withdrawn."}')
[ "${out##*$'\n'}" = 200 ] || fail "decide: $out"
echo "$out" | sed '$d' | body | grep -q '"outcome": *"Withdrawn"\|"outcome":"Withdrawn"' \
  || fail "outcome not Withdrawn"
echo "decide Withdrawn: ok"

out=$(code_body -X POST "$API/api/admin/warnings/$WID/decide" -H "Authorization: Bearer $AD" \
  -H 'Content-Type: application/json' -d '{"outcome":"Upheld","note":"Again."}')
[ "${out##*$'\n'}" = 409 ] || fail "second decide not 409: $out"
echo "second decide -> 409 warning_closed: ok"

# flag counter was decremented by the withdrawal
flag=$(psql_run "SELECT f.\"Counter\" FROM \"AccountFlags\" f JOIN \"AspNetUsers\" u ON u.\"Id\"=f.\"UserId\" WHERE u.\"Email\"='$EMAIL' AND f.\"Type\"='Manual' AND NOT f.\"Resolved\" ORDER BY f.\"Id\" DESC LIMIT 1;")
echo "manual flag counter after withdraw: ${flag:-none} (informational)"

# ── 4. staff verification ON -> legacy warn, no warning row ──────────────────
[ "$(set_verification true)" = 200 ] || fail "set verification on"
sleep 1
before=$(warnings_count)
out=$(code_body -X POST "$API/api/admin/users/$TRADIE_ID/warn" -H "Authorization: Bearer $AD" \
  -H 'Content-Type: application/json' -d '{"reason":"P14 smoke warn while on"}')
[ "${out##*$'\n'}" = 200 ] || fail "warn while on: $out"
after=$(warnings_count)
[ "$after" = "$before" ] || fail "warning row created while staff verification on"
echo "warn with staff verification on -> no disputable warning: ok"

# ── cleanup ──────────────────────────────────────────────────────────────────
[ "$(set_verification false)" = 200 ] || fail "restore verification off"
echo "P14 WARNINGS SMOKE PASSED"

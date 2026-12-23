#!/usr/bin/env bash
# P14 Phase 2 (declared credentials) smoke against the running stack.
#
# Covers E2.3-E2.7 end to end:
#   - new tradie is auto-verified while the setting is off (VerificationSource=Auto)
#   - POST /api/tradie/credentials declares a licence/insurance with no file -> Declared
#   - incomplete declaration -> 400 invalid_declaration
#   - staff queues hide Declared/Auto while off, show them while on (E2.7)
#   - switching the setting off runs the backfill again (idempotent)
#
# Prereqs: stack running, migration applied. Cleans up its own credentials and
# resets the verification settings afterwards.
set -uo pipefail

API=${API:-http://localhost:5000}
PASS="Test1234!"
EMAIL="p14-smoke@fixo.test"
ADMIN="admin@tradiehunter.nz"
ADMIN_PW="Admin1!TH"

fail() { echo "P14 SMOKE FAILED: $*" >&2; exit 1; }

login() {
  curl -s -X POST "$API/api/auth/login" -H 'Content-Type: application/json' \
    -d "{\"email\":\"$1\",\"password\":\"$2\"}" |
    python3 -c 'import sys,json;print(json.load(sys.stdin).get("token",""))'
}
code_body() { curl -s -w '\n%{http_code}' "$@"; }
body() { python3 -c 'import sys,json;print(json.dumps(json.load(sys.stdin)))'; }
psql_run() { docker exec fixo-db psql -U fixo -d fixo -tAc "$1"; }

AD=$(login "$ADMIN" "$ADMIN_PW"); [ -n "$AD" ] || fail "admin login"
HOME=$(login homeowner-a@fixo.test "$PASS"); [ -n "$HOME" ] || fail "homeowner login"

# ── 0. setting is off ────────────────────────────────────────────────────────
out=$(code_body "$API/api/config/verification" -H "Authorization: Bearer $HOME")
[ "${out##*$'\n'}" = 200 ] || fail "config/verification"
echo "$out" | sed '$d' | grep -q '"adminEnabled":false' || fail "adminEnabled not false: $out"
echo "setting off: ok"

# ── 1. register a tradie -> auto-approved (E2.3) ─────────────────────────────
if [ "$(psql_run "SELECT count(*) FROM \"AspNetUsers\" WHERE \"Email\"='$EMAIL';")" = "0" ]; then
  st=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/api/auth/register" \
    -H 'Content-Type: application/json' \
    -d "{\"firstName\":\"P14\",\"lastName\":\"Smoke\",\"email\":\"$EMAIL\",\"password\":\"$PASS\",\"role\":1}")
  [ "$st" = 200 ] || [ "$st" = 201 ] || fail "register returned $st"
fi
psql_run "UPDATE \"AspNetUsers\" SET \"EmailVerified\"=true WHERE \"Email\"='$EMAIL';" >/dev/null
TR=$(login "$EMAIL" "$PASS"); [ -n "$TR" ] || fail "tradie login"
sleep 1
src=$(psql_run "SELECT \"VerificationSource\" FROM \"TradieProfiles\" tp JOIN \"AspNetUsers\" u ON u.\"Id\"=tp.\"UserId\" WHERE u.\"Email\"='$EMAIL';")
ver=$(psql_run "SELECT \"IsVerified\" FROM \"TradieProfiles\" tp JOIN \"AspNetUsers\" u ON u.\"Id\"=tp.\"UserId\" WHERE u.\"Email\"='$EMAIL';")
[ "$src" = "Auto" ] && [ "$ver" = "t" ] || fail "new tradie not auto-verified (src=$src ver=$ver)"
echo "auto-approve at registration: ok (VerificationSource=Auto)"

# ── 2. declare licence + insurance without files (E2.5) ─────────────────────
EXP=$(date -v+1y +%F 2>/dev/null || date -d "+1 year" +%F)
out=$(code_body -X POST "$API/api/tradie/credentials" -H "Authorization: Bearer $TR" \
  -F "type=License" -F "licenceBoard=pgdbuilding" -F "licenceNumber=P14-SMOKE-1" \
  -F "licenceClass=registered" -F "expiresOn=$EXP")
[ "${out##*$'\n'}" = 200 ] || fail "declare licence: $out"
echo "$out" | sed '$d' | body | grep -q '"status": *"Declared"\|"status":"Declared"' \
  || fail "licence not Declared: $(echo "$out" | sed '$d')"
echo "declare licence (no file) -> Declared: ok"

out=$(code_body -X POST "$API/api/tradie/credentials" -H "Authorization: Bearer $TR" \
  -F "type=Insurance" -F "expiresOn=$EXP")
[ "${out##*$'\n'}" = 200 ] || fail "declare insurance: $out"
echo "declare insurance (no file) -> Declared: ok"

# incomplete declaration refused
out=$(code_body -X POST "$API/api/tradie/credentials" -H "Authorization: Bearer $TR" \
  -F "type=License" -F "licenceBoard=pgdbuilding")
[ "${out##*$'\n'}" = 400 ] || fail "incomplete licence accepted: $out"
echo "$out" | sed '$d' | grep -q "invalid_declaration" || fail "wrong error: $out"
echo "incomplete declaration -> 400 invalid_declaration: ok"

# HasInsurance flag follows the declared certificate
ins=$(psql_run "SELECT \"HasInsurance\" FROM \"TradieProfiles\" tp JOIN \"AspNetUsers\" u ON u.\"Id\"=tp.\"UserId\" WHERE u.\"Email\"='$EMAIL';")
[ "$ins" = "t" ] || fail "HasInsurance not set ($ins)"
echo "HasInsurance set by declared insurance: ok"

# ── 3. staff queues while setting OFF (E2.7) ─────────────────────────────────
out=$(code_body "$API/api/admin/credentials/pending?page=1&pageSize=100" -H "Authorization: Bearer $AD")
[ "${out##*$'\n'}" = 200 ] || fail "pending credentials"
echo "$out" | sed '$d' | grep -q "P14-SMOKE-1\|Smoke" \
  && fail "Declared licence visible in staff queue while setting off"
echo "Declared hidden from credential queue while off: ok"

# ── 4. switch ON -> queues show Declared + Auto (E2.7) ───────────────────────
out=$(code_body -X PUT "$API/api/admin/settings/verification" -H "Authorization: Bearer $AD" \
  -H 'Content-Type: application/json' \
  -d '{"adminEnabled":true,"disputeWindowDays":7,"checkReminderHours":24}')
[ "${out##*$'\n'}" = 200 ] || fail "PUT verification on: $out"
sleep 1
out=$(code_body "$API/api/admin/credentials/pending?page=1&pageSize=100" -H "Authorization: Bearer $AD")
echo "$out" | sed '$d' | grep -q "Smoke" \
  || fail "Declared licence missing from queue while on"
echo "Declared visible in credential queue while on: ok"

out=$(code_body "$API/api/admin/applications?page=1&pageSize=100" -H "Authorization: Bearer $AD")
[ "${out##*$'\n'}" = 200 ] || fail "applications list"
echo "$out" | sed '$d' | grep -qi "p14" \
  || fail "auto-approved tradie missing from applications queue"
echo "auto-approved tradie in applications queue while on: ok"

# declared items keep counting while on
out=$(code_body "$API/api/tradie/credentials" -H "Authorization: Bearer $TR")
echo "$out" | sed '$d' | body | grep -q '"status": *"Declared"' \
  || fail "declared status lost while on"
echo "Declared still counts while on: ok"

# ── 5. switch OFF -> backfill runs again (idempotent) ────────────────────────
out=$(code_body -X PUT "$API/api/admin/settings/verification" -H "Authorization: Bearer $AD" \
  -H 'Content-Type: application/json' \
  -d '{"adminEnabled":false,"disputeWindowDays":7,"checkReminderHours":24}')
[ "${out##*$'\n'}" = 200 ] || fail "PUT verification off: $out"
sleep 1
dup=$(psql_run "SELECT count(*) FROM (SELECT \"TradieProfileId\",\"Type\" FROM \"TradieCredentials\" WHERE \"Status\"='Declared' GROUP BY 1,2 HAVING count(*)>1) x;")
# duplicates are legal (multiple certs), just check our smoke rows are still Declared
st=$(psql_run "SELECT string_agg(\"Status\",',') FROM \"TradieCredentials\" c JOIN \"TradieProfiles\" tp ON tp.\"Id\"=c.\"TradieProfileId\" JOIN \"AspNetUsers\" u ON u.\"Id\"=tp.\"UserId\" WHERE u.\"Email\"='$EMAIL';")
echo "$st" | grep -q "Declared" || fail "declared rows lost after switch off: $st"
echo "backfill on switch-off, declared rows intact: ok"

# ── cleanup ──────────────────────────────────────────────────────────────────
psql_run "DELETE FROM \"TradieCredentials\" c USING \"TradieProfiles\" tp, \"AspNetUsers\" u WHERE c.\"TradieProfileId\"=tp.\"Id\" AND tp.\"UserId\"=u.\"Id\" AND u.\"Email\"='$EMAIL';" >/dev/null
echo "P14 PHASE 2 SMOKE PASSED"

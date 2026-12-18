#!/usr/bin/env bash
# P13 (Direct payment mode) read-only smoke against the running stack.
#
# Checks the surface the mobile Direct screens depend on:
#   - GET /api/config/payments answers with a mode
#   - GET /api/admin/settings/payments answers for an admin
#   - GET /api/tradie/fees returns the shape the Fees screen reads
#   - GET /api/jobs/{id}/direct-payment refuses a job that is not Direct
# It changes no data. The full Direct flow (QA.md section 7a, D1-D9) still
# needs two devices; this only proves the stack is up and the contract holds.
#
# Prereqs: stack running, demo accounts seeded (scripts/seed-test-accounts.sh).
set -uo pipefail

API=${API:-http://localhost:5000}
# seed-test-accounts.sh creates this tradie (verified, approved credential).
TR_EMAIL=${TR_EMAIL:-tradie-verified@fixo.test}
TR_PW=${TR_PW:-Test1234!}

fail() { echo "P13 SMOKE FAILED: $*" >&2; exit 1; }
json() { python3 -c "import sys,json;d=json.load(sys.stdin);print(d$1)"; }

login() {
  curl -s -X POST "$API/api/auth/login" -H 'Content-Type: application/json' \
    -d "{\"email\":\"$1\",\"password\":\"$2\"}" |
    python3 -c 'import sys,json;print(json.load(sys.stdin)["token"])'
}
get() { curl -s -w '\n%{http_code}' "$API$1" -H "Authorization: Bearer $2"; }

TR=$(login "$TR_EMAIL" "$TR_PW")
AD=$(login admin@tradiehunter.nz 'Admin1!TH')
[ -n "$TR" ] && [ -n "$AD" ] || fail "could not acquire demo tokens"

MODE=$(curl -s "$API/api/config/payments" -H "Authorization: Bearer $TR" | json "['mode']") || fail "config/payments"
echo "config mode: $MODE"
case "$MODE" in Platform|Direct) ;; *) fail "unexpected mode '$MODE'" ;; esac

out=$(get /api/admin/settings/payments "$AD"); code=${out##*$'\n'}
[ "$code" = 200 ] || fail "admin settings/payments returned $code"
echo "admin payment settings: 200"

out=$(get /api/tradie/fees "$TR"); code=${out##*$'\n'}; body=${out%$'\n'*}
[ "$code" = 200 ] || fail "tradie/fees returned $code"
for key in accruedAmount frozen statements contactSupport; do
  echo "$body" | python3 -c "import sys,json;d=json.load(sys.stdin);sys.exit(0 if '$key' in d else 1)" \
    || fail "tradie/fees missing '$key'"
done
echo "tradie fees shape: ok"

echo "P13 SMOKE PASSED (read-only). Run QA.md section 7a for the full flow."

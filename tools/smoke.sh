#!/usr/bin/env bash
# Smoke-тести після розгортання. Аргументи: адреси Gateway, staff-web, fan-web.
set -euo pipefail
gateway=${1:-http://localhost:5000}; staff=${2:-http://localhost:5173}; fan=${3:-http://localhost:5174}
check() { # $1 — очікуваний код, $2 — адреса
  for _ in $(seq 1 30); do
    code=$(curl -s -o /dev/null -w '%{http_code}' "$2" || true)
    [ "$code" = "$1" ] && { echo "ok  $code $2"; return 0; }
    sleep 5
  done
  echo "FAIL ($code, очікувалось $1) $2"; return 1
}
check 200 "$gateway/health/ready"
check 200 "$gateway/.well-known/openid-configuration"
check 200 "$gateway/api/v1/ticketing/sale-events"
check 401 "$gateway/api/v1/players"
check 401 "$gateway/api/v1/analytics/dashboards/membership"
check 200 "$staff/"
check 200 "$fan/"
echo "smoke: усі перевірки пройдено"

#!/usr/bin/env bash
# Post-deploy smoke test: ./scripts/smoke.sh https://api.example.com https://shop.example.com
set -euo pipefail
API="${1:?api base url}"; WEB="${2:?web base url}"
check() { code=$(curl -s -o /dev/null -w '%{http_code}' "$1"); [ "$code" = "$2" ] && echo "ok   $1 -> $code" || { echo "FAIL $1 -> $code (expected $2)"; exit 1; }; }
check "$API/api/health/live" 200
check "$API/api/health" 200
check "$API/api/me" 401          # protected endpoints must reject anonymous calls
check "$WEB/login" 200
echo "smoke test passed"

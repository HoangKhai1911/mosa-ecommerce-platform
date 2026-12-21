#!/usr/bin/env bash
# First deployment (also fine to re-run): build, database + schema + RLS, start everything, check it answers over HTTPS.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -f .env ] || { echo "No .env yet. Run: bash scripts/make-env.sh"; exit 1; }
envval() { local v; v=$(grep -m1 "^$1=" .env | cut -d= -f2-); v="${v%\'}"; v="${v#\'}"; printf '%s' "$v"; }
DC="docker compose --env-file .env"
DOMAIN=$(envval DOMAIN)

echo "== 1/5 Building images (the first time takes 5-10 minutes) =="
$DC build

echo "== 2/5 Starting SQL Server =="
$DC up -d --wait sqlserver

echo "== 3/5 Database setup (database, login, tables, Row-Level Security, admin) =="
$DC --profile tools run --rm setup

echo "== 4/5 Starting API, web and Caddy =="
$DC up -d

echo "== 5/5 Waiting for https://$DOMAIN (the certificate can take a minute) =="
ok=0
for i in $(seq 1 40); do
  if curl -fsS -m 8 "https://$DOMAIN/api/health/live" >/dev/null 2>&1; then ok=1; break; fi
  sleep 6
done
if [ "$ok" = 1 ]; then
  bash ../../scripts/smoke.sh "https://$DOMAIN" "https://$DOMAIN"
  echo "Done: https://$DOMAIN is up."
else
  echo "https://$DOMAIN does not answer yet. Check, in this order:"
  echo "  1) DNS: nslookup $DOMAIN must show this server's IP."
  echo "  2) Ports 80 and 443 are open at the provider's firewall too."
  echo "  3) docker compose logs caddy --tail 50   (certificate errors) and   docker compose logs api --tail 50"
  exit 1
fi

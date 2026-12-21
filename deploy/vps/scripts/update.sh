#!/usr/bin/env bash
# After uploading a new version of the code (a new mosa-deploy.zip unpacked over /opt/mosa): rebuild and restart.
# The database and the photos are volumes, so they survive. setup is idempotent and also applies new Row-Level Security rules.
set -euo pipefail
cd "$(dirname "$0")/.."
envval() { local v; v=$(grep -m1 "^$1=" .env | cut -d= -f2-); v="${v%\'}"; v="${v#\'}"; printf '%s' "$v"; }
DC="docker compose --env-file .env"
DOMAIN=$(envval DOMAIN)
bash scripts/backup.sh          # a fresh backup first, always
$DC build
$DC up -d --wait sqlserver
$DC --profile tools run --rm setup
$DC up -d
docker image prune -f >/dev/null
bash ../../scripts/smoke.sh "https://$DOMAIN" "https://$DOMAIN"
echo "Updated."

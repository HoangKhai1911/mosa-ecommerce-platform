#!/usr/bin/env bash
# Runs a SQL file (for example docs/upgrade-assistant-name.sql) against the server's database as the owner (sa).
#   cd /opt/mosa/deploy/vps && bash scripts/run-sql.sh ../../docs/upgrade-assistant-name.sql
set -euo pipefail
cd "$(dirname "$0")/.."
envval() { local v; v=$(grep -m1 "^$1=" .env | cut -d= -f2-); v="${v%\'}"; v="${v#\'}"; printf '%s' "$v"; }
FILE="${1:?usage: run-sql.sh <file.sql>}"
[ -f "$FILE" ] || { echo "File not found: $FILE"; exit 1; }
DB_NAME=$(envval DB_NAME)
DC="docker compose --env-file .env"
$DC cp "$FILE" sqlserver:/tmp/run.sql
$DC exec -T sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -d "$1" -b -i /tmp/run.sql' _ "$DB_NAME"
$DC exec -T -u 0 sqlserver rm -f /tmp/run.sql
echo "Done: $FILE"

#!/usr/bin/env bash
# Database backup + photos archive into deploy/vps/backups (kept 14 days). Run by hand or from cron:
#   0 3 * * *  cd /opt/mosa/deploy/vps && bash scripts/backup.sh >> backups/backup.log 2>&1
set -euo pipefail
cd "$(dirname "$0")/.."
envval() { local v; v=$(grep -m1 "^$1=" .env | cut -d= -f2-); v="${v%\'}"; v="${v#\'}"; printf '%s' "$v"; }
DC="docker compose --env-file .env"
DB_NAME=$(envval DB_NAME)
STAMP=$(date +%Y%m%d-%H%M)
mkdir -p backups
sql() { $DC exec -T sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -b -Q "$1"' _ "$1"; }

$DC exec -T -u 0 sqlserver bash -c 'mkdir -p /var/opt/mssql/backup && chown mssql:root /var/opt/mssql/backup'
sql "BACKUP DATABASE [$DB_NAME] TO DISK = N'/var/opt/mssql/backup/mosa_$STAMP.bak' WITH INIT, CHECKSUM;"
$DC cp "sqlserver:/var/opt/mssql/backup/mosa_$STAMP.bak" "backups/mosa_$STAMP.bak"
$DC exec -T -u 0 sqlserver rm -f "/var/opt/mssql/backup/mosa_$STAMP.bak"
docker run --rm -v mosa_storage:/data:ro -v "$PWD/backups":/out alpine tar czf "/out/photos_$STAMP.tgz" -C /data .
find backups -type f \( -name '*.bak' -o -name '*.tgz' \) -mtime +14 -delete
ls -lh backups | tail -n 5
echo "Backup $STAMP done. Copy backups/ off the server now and then (scp to your laptop): a backup on the same disk is not a safety net."

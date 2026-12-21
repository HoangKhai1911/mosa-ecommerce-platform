#!/usr/bin/env bash
# Puts your laptop's demo data on the server: the SQL Server backup (.bak) and, optionally, the product photos (.zip or .tgz).
# On the laptop:  deploy\laptop\snapshot.ps1 -Save   -> mosa_golden.bak (in SQL Server's backup folder) + deploy\laptop\snapshots\mosa_golden_photos.zip
# Upload both to /opt/mosa/import with scp, then on the server:
#   cd /opt/mosa/deploy/vps && bash scripts/restore-data.sh /opt/mosa/import/mosa_golden.bak /opt/mosa/import/mosa_golden_photos.zip
set -euo pipefail
cd "$(dirname "$0")/.."
envval() { local v; v=$(grep -m1 "^$1=" .env | cut -d= -f2-); v="${v%\'}"; v="${v#\'}"; printf '%s' "$v"; }
BAK="${1:?usage: restore-data.sh <file.bak> [photos.zip|photos.tgz]}"
PHOTOS="${2:-}"
[ -f "$BAK" ] || { echo "File not found: $BAK"; exit 1; }
[ -z "$PHOTOS" ] || [ -f "$PHOTOS" ] || { echo "File not found: $PHOTOS"; exit 1; }
DC="docker compose --env-file .env"
DOMAIN=$(envval DOMAIN); DB_NAME=$(envval DB_NAME); APP_DB_USER=$(envval APP_DB_USER); APP_DB_PASSWORD=$(envval APP_DB_PASSWORD)

read -r -p "This REPLACES everything in database [$DB_NAME] on this server with the backup. Type YES to continue: " ok
[ "$ok" = YES ] || { echo "Cancelled."; exit 1; }

sql()  { $DC exec -T sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -b -Q "$1"' _ "$1"; }
sqlr() { $DC exec -T sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -b -h -1 -W -s "|" -Q "$1"' _ "$1"; }

$DC up -d --wait sqlserver
$DC stop api web >/dev/null 2>&1 || true      # nothing may use the database during the restore

$DC exec -T -u 0 sqlserver bash -c 'mkdir -p /var/opt/mssql/backup && chown mssql:root /var/opt/mssql/backup'
$DC cp "$BAK" sqlserver:/var/opt/mssql/backup/restore.bak
$DC exec -T -u 0 sqlserver chmod 644 /var/opt/mssql/backup/restore.bak

# The laptop's logical file names and Windows paths are mapped to this server's folders.
FILES=$(sqlr "SET NOCOUNT ON; RESTORE FILELISTONLY FROM DISK = N'/var/opt/mssql/backup/restore.bak';")
MOVES=""; n=0
while IFS='|' read -r logical physical type _rest; do
  [ -z "${logical:-}" ] && continue
  n=$((n+1))
  if [ "$type" = "L" ]; then target="/var/opt/mssql/data/${DB_NAME}_log${n}.ldf"; else target="/var/opt/mssql/data/${DB_NAME}_${n}.mdf"; fi
  MOVES="$MOVES, MOVE N'$logical' TO N'$target'"
done <<< "$FILES"
[ -n "$MOVES" ] || { echo "Could not read the backup file list."; exit 1; }

sql "IF DB_ID(N'$DB_NAME') IS NOT NULL ALTER DATABASE [$DB_NAME] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;"
sql "RESTORE DATABASE [$DB_NAME] FROM DISK = N'/var/opt/mssql/backup/restore.bak' WITH REPLACE, RECOVERY$MOVES;"
sql "ALTER DATABASE [$DB_NAME] SET MULTI_USER;"
$DC exec -T -u 0 sqlserver rm -f /var/opt/mssql/backup/restore.bak

# The restored database still contains the laptop's copy of the app user, tied to a login that does not exist here:
# create the login on this server and re-attach the user to it.
PW=${APP_DB_PASSWORD//\'/\'\'}
sql "IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$APP_DB_USER') CREATE LOGIN [$APP_DB_USER] WITH PASSWORD = N'$PW', CHECK_POLICY = OFF;"
sql "USE [$DB_NAME]; IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$APP_DB_USER') ALTER USER [$APP_DB_USER] WITH LOGIN = [$APP_DB_USER];"

# Grants, Row-Level Security and any missing reference data (idempotent).
$DC --profile tools run --rm setup

if [ -n "$PHOTOS" ]; then
  echo "Copying product photos..."
  TMP=$(mktemp -d)
  case "$PHOTOS" in
    *.zip) python3 -I - "$PHOTOS" "$TMP" <<'PY'
import sys, zipfile, os
zf, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(zf) as z:
    for info in z.infolist():
        name = info.filename.replace('\\', '/').lstrip('/')
        if not name or '..' in name.split('/'):
            continue
        dest = os.path.join(out, name)
        if info.is_dir() or name.endswith('/'):
            os.makedirs(dest, exist_ok=True)
        else:
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            with z.open(info) as src, open(dest, 'wb') as dst:
                dst.write(src.read())
PY
      ;;
    *.tgz|*.tar.gz) tar xzf "$PHOTOS" -C "$TMP" ;;
    *) echo "Photos file must be .zip or .tgz"; rm -rf "$TMP"; exit 1 ;;
  esac
  docker run --rm -v mosa_storage:/data -v "$TMP":/in:ro alpine sh -c 'cp -a /in/. /data/ && chown -R 1654:1654 /data'
  rm -rf "$TMP"
fi

$DC up -d
echo "Restore finished. Open https://$DOMAIN and check a store page with photos. Old test accounts from the laptop still exist: see the security checklist in docs/HUONG-DAN-TRIEN-KHAI.md."

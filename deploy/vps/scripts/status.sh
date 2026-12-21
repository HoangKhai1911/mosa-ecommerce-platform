#!/usr/bin/env bash
# A quick look: containers, disk, memory, last log lines.
cd "$(dirname "$0")/.."
docker compose --env-file .env ps
echo; df -h / | tail -n 1; free -m | head -n 2
echo; docker compose --env-file .env logs --tail 15 api

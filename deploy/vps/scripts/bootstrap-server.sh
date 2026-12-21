#!/usr/bin/env bash
# Run ONCE on a fresh Ubuntu 22.04/24.04 server, as root:   sudo bash bootstrap-server.sh
# Installs Docker, adds swap if the server has none, opens only SSH + web ports, turns on automatic security updates.
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "Run as root:  sudo bash bootstrap-server.sh"; exit 1; }

export DEBIAN_FRONTEND=noninteractive
apt-get update -y
apt-get install -y ca-certificates curl ufw unzip unattended-upgrades python3

if ! command -v docker >/dev/null 2>&1; then
  curl -fsSL https://get.docker.com | sh
fi
systemctl enable --now docker

# SQL Server wants memory: a 2 GB swap file is a safety net on a 4 GB server.
if [ -z "$(swapon --show --noheadings)" ]; then
  fallocate -l 2G /swapfile
  chmod 600 /swapfile
  mkswap /swapfile >/dev/null
  swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
  echo "Created a 2 GB swap file."
fi

# Firewall: SSH and the web only. The database port is never published by docker-compose.yml.
ufw allow OpenSSH >/dev/null
ufw allow 80/tcp >/dev/null
ufw allow 443/tcp >/dev/null
ufw allow 443/udp >/dev/null
ufw --force enable

mkdir -p /opt/mosa/import
echo
echo "Server is ready. Docker: $(docker --version)"
echo "Next: upload mosa-deploy.zip to /opt/mosa, unzip it, then run deploy/vps/scripts/make-env.sh (see docs/HUONG-DAN-TRIEN-KHAI.md)."

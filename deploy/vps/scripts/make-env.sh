#!/usr/bin/env bash
# Creates deploy/vps/.env: asks a few questions and generates every secret. Run it on the server, in a terminal you control:
#   cd /opt/mosa/deploy/vps && bash scripts/make-env.sh
# The passwords you type are not shown and not written anywhere except .env (permissions 600).
set -euo pipefail
cd "$(dirname "$0")/.."
[ -f .env ] && { echo ".env already exists. Delete or rename it first if you really want a new one (the old secrets would be lost)."; exit 1; }
cp .env.example .env

rand_alnum() { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "$1"; }
set_kv() { python3 - "$1" "$2" <<'PY'
import sys
k, v = sys.argv[1], sys.argv[2]
lines = open('.env', encoding='utf-8').read().split('\n')
for i, l in enumerate(lines):
    if l.startswith(k + '='):
        lines[i] = k + '=' + v
        break
else:
    lines.append(k + '=' + v)
open('.env', 'w', encoding='utf-8').write('\n'.join(lines))
PY
}
ask() { local p="$1" d="${2:-}" v; read -r -p "$p${d:+ [$d]}: " v; echo "${v:-$d}"; }
no_quote() { case "$1" in *"'"*|*$'\n'*) echo "Please avoid the ' character and line breaks."; rm -f .env; exit 1;; esac; }
ask_secret() { local p="$1" a b; while true; do read -r -s -p "$p: " a; echo >&2; [ -z "$a" ] && { echo "$a"; return; }; read -r -s -p "Again: " b; echo >&2; [ "$a" = "$b" ] && { echo "$a"; return; }; echo "Not the same, try again." >&2; done; }

DOMAIN=$(ask "Domain (no https://, no www)" "mosa-shop.id.vn")
ACME=$(ask "Your email for Let's Encrypt notices")
ADMIN_EMAIL=$(ask "Platform admin email" "$ACME")
echo "Platform admin password (at least 12 characters; an existing admin in a restored database keeps its old password):"
ADMIN_PASSWORD=$(ask_secret "Password")
no_quote "$ADMIN_PASSWORD"
[ "${#ADMIN_PASSWORD}" -ge 12 ] || { echo "The admin password needs at least 12 characters."; rm -f .env; exit 1; }
echo "Gemini API key for the AI assistant (Google AI Studio). Press Enter to skip and add it later."
AI_KEY=$(ask_secret "API key")
no_quote "$AI_KEY"

set_kv DOMAIN "$DOMAIN"
set_kv ACME_EMAIL "$ACME"
set_kv ADMIN_EMAIL "$ADMIN_EMAIL"
set_kv ADMIN_PASSWORD "'$ADMIN_PASSWORD'"
set_kv AI_API_KEY "'$AI_KEY'"
set_kv SA_PASSWORD "Mosa1$(rand_alnum 20)"
set_kv APP_DB_PASSWORD "Mosa1$(rand_alnum 20)"
set_kv JWT_SECRET "$(openssl rand -base64 48 | tr -d '\n')"
set_kv SECRETS_KEY "$(openssl rand -base64 32 | tr -d '\n')"

read -r -p "Set up email now (Gmail with an app password)? [y/N] " yn
if [[ "$yn" =~ ^[Yy]$ ]]; then
  MAIL_USER=$(ask "Gmail address")
  MAIL_PASSWORD=$(ask_secret "Gmail app password (16 characters)")
  set_kv MAIL_HOST smtp.gmail.com
  set_kv MAIL_PORT 587
  set_kv MAIL_USER "$MAIL_USER"
  no_quote "$MAIL_PASSWORD"
  set_kv MAIL_PASSWORD "'$MAIL_PASSWORD'"
  set_kv MAIL_FROM "$MAIL_USER"
fi

chmod 600 .env
echo
echo ".env written (permissions 600). Keep a private copy of SECRETS_KEY somewhere safe (not in git, not in chat)."
echo "Next: bash scripts/deploy.sh"

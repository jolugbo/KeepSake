#!/usr/bin/env bash
# Prepares a fresh Ubuntu 24.04 server for DearMemory. Safe to run again: it keeps the settings,
# database and uploaded files that are already there.
# Usage: sudo bash deploy/setup.sh dearmemoryng.com
set -euo pipefail

domain="${1:-}"
[[ $EUID -eq 0 ]] || { echo "Run this with sudo."; exit 1; }
[[ "$domain" =~ ^[a-z0-9-]+(\.[a-z0-9-]+)+$ ]] || { echo "Usage: sudo bash deploy/setup.sh dearmemoryng.com"; exit 1; }
here="$(cd "$(dirname "$0")" && pwd)"

echo "== Installing software"
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -y -q aspnetcore-runtime-10.0 postgresql caddy rclone openssl curl sudo openssh-server unattended-upgrades

if [[ ! -e /swapfile ]] && [[ -z "$(swapon --show)" ]]; then
  echo "== Adding 2 GB of swap"
  fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile >/dev/null
  if swapon /swapfile; then echo "/swapfile none swap sw 0 0" >> /etc/fstab; else rm /swapfile; echo "Swap is not available here."; fi
fi

echo "== Creating the service account and folders"
id keepsake &>/dev/null || useradd --system --home-dir /var/lib/keepsake --shell /usr/sbin/nologin keepsake
id deploy &>/dev/null || useradd --create-home --shell /bin/bash deploy
install -d -m 750 -o keepsake -g keepsake /var/lib/keepsake
install -d -m 750 -o keepsake -g keepsake /var/lib/keepsake/{event-photos,photos,proofs,logs}
install -d -m 755 /opt/keepsake
install -d -m 700 /etc/keepsake
install -d -m 700 /var/backups/keepsake

settings=/etc/keepsake/keepsake.env
if [[ ! -e $settings ]]; then
  echo "== Creating the database and the settings file"
  db_password="$(openssl rand -hex 24)"
  runuser -u postgres -- psql -v ON_ERROR_STOP=1 -q <<SQL
CREATE ROLE keepsake LOGIN PASSWORD '$db_password';
CREATE DATABASE keepsake OWNER keepsake;
SQL
  jwt_key="$(openssl rand -hex 48)"
  (umask 077; sed -e "s|@DOMAIN@|$domain|g" -e "s|@DB_PASSWORD@|$db_password|" -e "s|@JWT_KEY@|$jwt_key|" "$here/server/keepsake.env" > "$settings.new")
  mv "$settings.new" "$settings"
fi
[[ -e /etc/keepsake/backup.env ]] || install -m 600 "$here/server/backup.env" /etc/keepsake/backup.env

echo "== Installing the service, web server and commands"
install -m 755 "$here/server/keepsake-release" "$here/server/keepsake-backup" "$here/server/keepsake-restore" /usr/local/sbin/
install -m 644 "$here"/server/*.service "$here"/server/*.timer /etc/systemd/system/
sed "s|@DOMAIN@|$domain|g" "$here/server/Caddyfile" > /etc/caddy/Caddyfile
systemctl daemon-reload
systemctl enable -q keepsake-api.service
systemctl enable -q --now keepsake-backup.timer
systemctl enable -q caddy
systemctl restart caddy

# GitHub gets a key that can only send a release: no shell, no other command.
if [[ ! -e /home/deploy/.ssh/authorized_keys ]]; then
  ssh-keygen -q -t ed25519 -N "" -C "github-release" -f /root/keepsake-release-key
  install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
  echo "restrict,command=\"sudo /usr/local/sbin/keepsake-release\" $(cat /root/keepsake-release-key.pub)" > /home/deploy/.ssh/authorized_keys
  chown deploy:deploy /home/deploy/.ssh/authorized_keys
  chmod 600 /home/deploy/.ssh/authorized_keys
fi
echo 'deploy ALL=(root) NOPASSWD: /usr/local/sbin/keepsake-release ""' > /etc/sudoers.d/keepsake-release
chmod 440 /etc/sudoers.d/keepsake-release
visudo -cq -f /etc/sudoers.d/keepsake-release

cat <<DONE

The server is ready. Next (details in deploy/README.md):
  1. Fill in the empty settings:   sudo nano $settings
  2. Fill in the backup storage:   sudo nano /etc/keepsake/backup.env
  3. Save the release key and the server's identity as GitHub secrets.
DONE

#!/usr/bin/env bash
# SahaNet ajanini systemd servisi olarak kurar. root olarak calistirin.
# Kullanim: sudo ./install.sh <publish-klasoru> <agent.json> [sertifika-klasoru]
set -euo pipefail

if [[ $EUID -ne 0 ]]; then
  echo "Bu betik root olarak calistirilmali (sudo)." >&2
  exit 1
fi
if [[ $# -lt 2 ]]; then
  echo "Kullanim: sudo $0 <publish-klasoru> <agent.json> [sertifika-klasoru]" >&2
  exit 1
fi

PUBLISH_DIR="$1"
CONFIG_FILE="$2"
CERT_DIR="${3:-}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

[[ -f "$PUBLISH_DIR/SahaNet.Agent" ]] || { echo "SahaNet.Agent bulunamadi: $PUBLISH_DIR (once dotnet publish calistirin)." >&2; exit 1; }
[[ -f "$CONFIG_FILE" ]] || { echo "Yapilandirma dosyasi bulunamadi: $CONFIG_FILE" >&2; exit 1; }

id -u sahanet >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin sahanet

install -d -m 0755 /opt/sahanet-agent
cp -r "$PUBLISH_DIR"/. /opt/sahanet-agent/
chmod 0755 /opt/sahanet-agent/SahaNet.Agent

install -d -m 0750 -o root -g sahanet /etc/sahanet /etc/sahanet/certs
if [[ ! -f /etc/sahanet/agent.json ]]; then
  install -m 0640 -o root -g sahanet "$CONFIG_FILE" /etc/sahanet/agent.json
  echo "Yapilandirma kopyalandi: /etc/sahanet/agent.json"
else
  echo "Yapilandirma zaten var, dokunulmadi: /etc/sahanet/agent.json"
fi
if [[ -n "$CERT_DIR" ]]; then
  for f in "$CERT_DIR"/*; do
    [[ -f "$f" ]] && install -m 0640 -o root -g sahanet "$f" /etc/sahanet/certs/
  done
  echo "Sertifikalar kopyalandi: /etc/sahanet/certs"
fi

install -m 0644 "$SCRIPT_DIR/sahanet-agent.service" /etc/systemd/system/sahanet-agent.service
systemctl daemon-reload
systemctl enable --now sahanet-agent
systemctl --no-pager status sahanet-agent || true
echo "Gunlukler: journalctl -u sahanet-agent -f"

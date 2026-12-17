#!/bin/sh
# SahaNet ağ düğümü giriş betiği. Rol: ROLE=router|switch|device
# Her rolde son adım snmpd'yi ön planda (ana süreç olarak) çalıştırmaktır.
set -eu
. /usr/local/lib/sahanet/ortak.sh

rm -rf "$DURUM_DIZINI"
mkdir -p "$DURUM_DIZINI"

ip_yonlendirme_ac() {
  if [ "$(cat /proc/sys/net/ipv4/ip_forward)" != "1" ]; then
    echo 1 > /proc/sys/net/ipv4/ip_forward 2>/dev/null || echo "UYARI: ip_forward açılamadı (compose sysctls ile verilmeli)" >&2
  fi
}

# WAN bozma zincirini bir kancaya bağlar; kanca zaten varsa tekrar eklemez
kanca() {
  iptables -C "$@" -j SAHANET_WAN 2>/dev/null || iptables -I "$@" -j SAHANET_WAN
}

rol_router() {
  WAN_PREFIX=${WAN_PREFIX:-172.30.0.}
  WAN_IF=$(arayuz_bekle "$WAN_PREFIX") || hata "WAN arayüzü bulunamadı (önek: $WAN_PREFIX)"
  ip_yonlendirme_ac

  # WAN çıkışında NAT
  iptables -t nat -C POSTROUTING -o "$WAN_IF" -j MASQUERADE 2>/dev/null ||
    iptables -t nat -A POSTROUTING -o "$WAN_IF" -j MASQUERADE

  # WAN bozma zinciri; INPUT/OUTPUT/FORWARD'a WAN arayüzü için bağlanır
  iptables -N SAHANET_WAN 2>/dev/null || iptables -F SAHANET_WAN
  kanca INPUT -i "$WAN_IF"
  kanca OUTPUT -o "$WAN_IF"
  kanca FORWARD -i "$WAN_IF"
  kanca FORWARD -o "$WAN_IF"

  # netem var mı? (WSL çekirdeğinde yok; Linux sunucularda genelde var)
  NETEM=0
  if tc qdisc replace dev "$WAN_IF" root netem delay 1ms 2>/dev/null; then
    NETEM=1
    tc qdisc del dev "$WAN_IF" root 2>/dev/null || true
  fi

  cat > "$DURUM_DIZINI/wan.env" <<EOF
WAN_IF=$WAN_IF
NETEM=$NETEM
LINK_PROFILE=${LINK_PROFILE:-}
EOF

  echo "router: WAN arayüzü $WAN_IF ($(arayuz_ip "$WAN_IF")), netem: $NETEM"
  wanctl normal
}

rol_switch() {
  FIELD_PREFIX=${FIELD_PREFIX:-}
  [ -n "$FIELD_PREFIX" ] || hata "switch rolü için FIELD_PREFIX gerekli (örnek 10.1.1.)"
  FIELD_IF=$(arayuz_bekle "$FIELD_PREFIX") || hata "saha arayüzü bulunamadı (önek: $FIELD_PREFIX)"
  ip_yonlendirme_ac
  echo "FIELD_IF=$FIELD_IF" > "$DURUM_DIZINI/switch.env"
  echo "switch: saha arayüzü $FIELD_IF ($(arayuz_ip "$FIELD_IF"))"
}

rol_device() {
  if [ -n "${LAN_ROUTE:-}" ]; then
    # shellcheck disable=SC2086
    ip route replace $LAN_ROUTE
    echo "device: rota eklendi: $LAN_ROUTE"
  fi
  for port in $(echo "${TCP_PORTS:-}" | tr ',' ' '); do
    svcctl start "$port"
  done
}

case "${ROLE:-}" in
  router) rol_router ;;
  switch) rol_switch ;;
  device) rol_device ;;
  *) hata "ROLE router, switch veya device olmalı (gelen: '${ROLE:-}')" ;;
esac

SNMP_COMMUNITY=${SNMP_COMMUNITY:-sahanet-ro}
SNMP_NAME=${SNMP_NAME:-$(hostname)}
{
  echo "agentAddress udp:161"
  echo "rocommunity $SNMP_COMMUNITY"
  echo "sysName $SNMP_NAME"
  [ -z "${SNMP_LOCATION:-}" ] || echo "sysLocation $SNMP_LOCATION"
  echo "sysContact SahaNet demo laboratuvarı"
} > /etc/snmp/snmpd.conf

echo "snmpd başlatılıyor (sysName: $SNMP_NAME)"
exec snmpd -f -Lo -C -c /etc/snmp/snmpd.conf

#!/bin/sh
# SahaNet ajan imajının ENTRYPOINT'i: ağ ayarını yapar, sonra ajanı çalıştırır.
#   NET_DEFAULT_GW : varsayılan rotayı bu adrese çevirir (örnek 10.1.0.1)
#   NET_ROUTES     : ek rotalar, ";" ile ayrılır (örnek "10.1.1.0/24 via 10.1.0.2")
#   NET_DNS        : /etc/resolv.conf bu sunuculara çevrilir (virgül veya boşlukla ayrılır)
# Her adım tekrar çalıştırılabilir (konteyner yeniden başlayınca aynı sonuç).
# Not: rota değiştirmek için root ve NET_ADMIN gerekir.
set -eu

if [ -n "${NET_DEFAULT_GW:-}" ]; then
  ip route replace default via "$NET_DEFAULT_GW"
  echo "[ağ] varsayılan rota: $NET_DEFAULT_GW"
fi

if [ -n "${NET_ROUTES:-}" ]; then
  echo "$NET_ROUTES" | tr ';' '\n' | while read -r rota; do
    [ -n "$rota" ] || continue
    # shellcheck disable=SC2086
    ip route replace $rota
    echo "[ağ] rota: $rota"
  done
fi

if [ -n "${NET_DNS:-}" ]; then
  : > /etc/resolv.conf
  for sunucu in $(echo "$NET_DNS" | tr ',' ' '); do
    echo "nameserver $sunucu" >> /etc/resolv.conf
  done
  # Varsayılan 5 sn bekleme, ajanın 1,5 sn'lik DNS ölçümünden uzun: hat dönerken ilk kaybolan
  # sorgu tekrar denenmeden ölçüm "DNS hatası" sayılıyordu. 1 sn ile iki deneme ölçüm süresine sığar.
  echo "options timeout:1 attempts:2" >> /etc/resolv.conf
  echo "[ağ] DNS: $NET_DNS"
fi

exec "$@"

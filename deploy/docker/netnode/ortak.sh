#!/bin/sh
# Ortak yardımcılar: entrypoint.sh, wanctl, portctl ve svcctl tarafından kullanılır.

DURUM_DIZINI=/run/sahanet

hata() {
  echo "HATA: $*" >&2
  exit 1
}

# IP önekine (örnek "172.30.0.") sahip IPv4 adresinin arayüzünü yazar.
# Docker'da eth0/eth1 sırası sabit değildir, bu yüzden ada değil IP'ye bakılır.
arayuz_bul() {
  ip -o -4 addr show | awk -v onek="$1" '
    { split($4, a, "/"); if (index(a[1], onek) == 1) { n = $2; sub(/@.*/, "", n); print n; exit } }'
}

# Arayüzün IP'sini yazar (örnek 172.30.0.101)
arayuz_ip() {
  ip -o -4 addr show dev "$1" | awk '{ split($4, a, "/"); print a[1]; exit }'
}

# Arayüz görünene kadar bekler (en fazla 15 sn)
arayuz_bekle() {
  _sayac=0
  while [ "$_sayac" -lt 30 ]; do
    _ad=$(arayuz_bul "$1")
    if [ -n "$_ad" ]; then
      echo "$_ad"
      return 0
    fi
    _sayac=$((_sayac + 1))
    sleep 0.5
  done
  return 1
}

# Hat profilinin netem taban gecikmesi (gecikme ve jitter); bilinmeyen profilde boş
profil_gecikme() {
  case "$1" in
    fiber) echo "4ms 1ms" ;;
    cellular) echo "45ms 15ms" ;;
    satellite) echo "560ms 40ms" ;;
    *) echo "" ;;
  esac
}

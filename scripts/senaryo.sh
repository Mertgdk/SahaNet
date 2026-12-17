#!/usr/bin/env bash
# SahaNet demo senaryo çalıştırıcısı (docs/TASARIM.md bölüm 12)
# Kullanım: scripts/senaryo.sh <senaryo> [saha=batman]
set -u
export MSYS_NO_PATHCONV=1   # Git Bash'in yol dönüşümü docker argümanlarını bozmasın

# Hangi klasörden çağrılırsa çağrılsın depo kökünde çalış (docker compose compose.yaml'ı oradan bulur)
cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit 1

SENARYO="${1:-}"
SAHA="${2:-batman}"

kullanim() {
  cat <<'EOF'
Kullanım: scripts/senaryo.sh <senaryo> [saha]

Sahalar: batman (varsayılan), adiyaman, karadeniz

Senaryolar                         Beklenen teşhis
  normal                           Normal (hat taban değerine döner, tüm bozmalar kalkar)
  bozuk-hat                        WanDegraded (WAN'da %40 kayıp)
  hat-kopar | hat-onar             SiteSilent, sonra WanOutage doğrulaması
  cihaz-kapat | cihaz-ac           DeviceDown (PLC)
  servis-durdur | servis-baslat    ServiceDown (PLC 502)
  port-kapat | port-ac             InterfaceDown (switch), PLC ve kamera etkilenen
  switch-kapat | switch-ac         DeviceDown (switch arızası, 2 cihaz etkilendi)
  router-kapat | router-ac         SiteSilent, sonra SiteRouterOutage doğrulaması
  dns-bozuk | dns-onar             DnsFailure (merkez DNS, saha bağımsız)
  enerji-kes | enerji-ver          SiteSilent, sonra PowerOrAgentOutage doğrulaması
  yabanci-cihaz | yabanci-kaldir   UnknownHost (LAN'a tanımsız cihaz)
  durum                            Her sahanın WAN yöntemini ve durumunu yazar
EOF
}

hata() {
  echo "HATA: $*" >&2
  exit 1
}

# Compose'un bildiği servis adlarından, konteyneri var olanlar / çalışanlar
mevcutlar() { docker compose ps -a --format '{{.Service}}' | tr -d '\r'; }
calisanlar() { docker compose ps --status running --format '{{.Service}}' | tr -d '\r'; }

calisiyor_mu() { calisanlar | grep -qx "$1"; }

# Konteyner içinde komut çalıştırır: komut <servis> <komut...>
komut() {
  local servis="$1"
  shift
  calisiyor_mu "$servis" || hata "$servis çalışmıyor (laboratuvar ayakta mı? docker compose up -d)"
  docker compose exec -T "$servis" "$@" || hata "$servis içinde '$*' başarısız oldu"
}

# Servisleri durdurur; zaten durmuş ya da hiç yaratılmamış olanlar atlanır
durdur() {
  local calisan=() s
  for s in "$@"; do calisiyor_mu "$s" && calisan+=("$s"); done
  [ "${#calisan[@]}" -gt 0 ] || { echo "(durdurulacak çalışan konteyner yok)"; return 0; }
  docker compose stop -t 2 "${calisan[@]}" || hata "durdurma başarısız"
}

# Servisleri başlatır; hiç yaratılmamış olanlar (ör. ajan) atlanır
baslat() {
  local var=() s
  for s in "$@"; do mevcutlar | grep -qx "$s" && var+=("$s"); done
  [ "${#var[@]}" -gt 0 ] || hata "başlatılacak konteyner yok (laboratuvar ayakta mı? docker compose up -d)"
  docker compose start "${var[@]}" || hata "başlatma başarısız"
}

saha_no() {
  case "$1" in
    batman) echo 1 ;;
    adiyaman) echo 2 ;;
    karadeniz) echo 3 ;;
    *) return 1 ;;
  esac
}

teshis() { echo "Beklenen teşhis: $*"; }

case "$SENARYO" in
  "" | yardim | -h | --help)
    kullanim
    exit 0
    ;;
esac

if [ "$SENARYO" = "durum" ]; then
  for s in batman adiyaman karadeniz; do
    if calisiyor_mu "$s-router"; then
      printf '%-10s ' "$s"
      komut "$s-router" wanctl status
    else
      echo "$s: router çalışmıyor"
    fi
  done
  exit 0
fi

N=$(saha_no "$SAHA") || hata "bilinmeyen saha: $SAHA (batman, adiyaman, karadeniz)"
ROUTER="$SAHA-router"
SWITCH="$SAHA-switch"
PLC="$SAHA-plc"
KAMERA="$SAHA-kamera"
AJAN="$SAHA-ajan"
YABANCI="sahanet-yabanci-$SAHA"

case "$SENARYO" in
  normal)
    echo ">> $SAHA: saha sıfırlanıyor"
    baslat dns "$ROUTER" "$SWITCH" "$PLC" "$KAMERA" "$AJAN"
    sleep 2
    komut "$ROUTER" wanctl normal
    komut "$SWITCH" portctl up
    komut "$PLC" svcctl start 502
    komut "$KAMERA" svcctl start 554
    teshis "Normal"
    ;;
  bozuk-hat)
    echo ">> $SAHA: WAN hattı bozuluyor"
    komut "$ROUTER" wanctl degrade
    teshis "WanDegraded"
    ;;
  hat-kopar)
    echo ">> $SAHA: WAN hattı kesiliyor"
    komut "$ROUTER" wanctl cut
    teshis "SiteSilent, hat dönünce WanOutage doğrulaması"
    ;;
  hat-onar)
    echo ">> $SAHA: WAN hattı onarılıyor"
    komut "$ROUTER" wanctl normal
    teshis "Normal (kesinti sonrası WanOutage doğrulaması)"
    ;;
  cihaz-kapat)
    echo ">> $SAHA: PLC konteyneri durduruluyor"
    durdur "$PLC"
    teshis "DeviceDown (PLC)"
    ;;
  cihaz-ac)
    echo ">> $SAHA: PLC konteyneri başlatılıyor"
    baslat "$PLC"
    ;;
  servis-durdur)
    echo ">> $SAHA: PLC'de 502 dinleyicisi durduruluyor"
    komut "$PLC" svcctl stop 502
    teshis "ServiceDown (PLC 502)"
    ;;
  servis-baslat)
    echo ">> $SAHA: PLC'de 502 dinleyicisi başlatılıyor"
    komut "$PLC" svcctl start 502
    ;;
  port-kapat)
    echo ">> $SAHA: switch saha ağı portu kapatılıyor"
    komut "$SWITCH" portctl down
    teshis "InterfaceDown (switch), PLC ve kamera etkilenen"
    ;;
  port-ac)
    echo ">> $SAHA: switch saha ağı portu açılıyor"
    komut "$SWITCH" portctl up
    ;;
  switch-kapat)
    echo ">> $SAHA: switch konteyneri durduruluyor"
    durdur "$SWITCH"
    teshis "DeviceDown (switch arızası, 2 cihaz etkilendi)"
    ;;
  switch-ac)
    echo ">> $SAHA: switch konteyneri başlatılıyor"
    baslat "$SWITCH"
    ;;
  router-kapat)
    echo ">> $SAHA: router konteyneri durduruluyor"
    durdur "$ROUTER"
    teshis "SiteSilent, hat dönünce SiteRouterOutage doğrulaması"
    ;;
  router-ac)
    echo ">> $SAHA: router konteyneri başlatılıyor"
    baslat "$ROUTER"
    ;;
  dns-bozuk)
    echo ">> merkez DNS durduruluyor (tüm sahaları etkiler)"
    durdur dns
    teshis "DnsFailure"
    ;;
  dns-onar)
    echo ">> merkez DNS başlatılıyor"
    baslat dns
    ;;
  enerji-kes)
    echo ">> $SAHA: sahanın tüm konteynerleri durduruluyor"
    durdur "$AJAN" "$PLC" "$KAMERA" "$SWITCH" "$ROUTER"
    teshis "SiteSilent, hat dönünce PowerOrAgentOutage doğrulaması"
    ;;
  enerji-ver)
    echo ">> $SAHA: sahanın tüm konteynerleri başlatılıyor"
    baslat "$ROUTER" "$SWITCH" "$PLC" "$KAMERA" "$AJAN"
    ;;
  yabanci-cihaz)
    echo ">> $SAHA: LAN'a tanımsız cihaz ekleniyor (10.$N.0.77)"
    if docker inspect "$YABANCI" >/dev/null 2>&1; then
      echo "$YABANCI zaten çalışıyor"
      exit 0
    fi
    docker network inspect "sahanet_$SAHA-lan" >/dev/null 2>&1 || hata "sahanet_$SAHA-lan ağı yok (laboratuvar ayakta mı?)"
    docker run -d --name "$YABANCI" --hostname "yabanci-$SAHA" --init --cap-add NET_ADMIN \
      --network "sahanet_$SAHA-lan" --ip "10.$N.0.77" \
      -e ROLE=device -e SNMP_NAME=yabanci-cihaz sahanet/netnode:dev >/dev/null || hata "yabancı cihaz başlatılamadı"
    echo "$YABANCI çalışıyor"
    teshis "UnknownHost"
    ;;
  yabanci-kaldir)
    echo ">> $SAHA: tanımsız cihaz kaldırılıyor"
    docker inspect "$YABANCI" >/dev/null 2>&1 || hata "$YABANCI yok"
    docker rm -f "$YABANCI" >/dev/null
    echo "$YABANCI kaldırıldı"
    ;;
  *)
    echo "Bilinmeyen senaryo: $SENARYO" >&2
    kullanim >&2
    exit 1
    ;;
esac

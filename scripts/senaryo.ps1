# SahaNet demo senaryo çalıştırıcısı (docs/TASARIM.md bölüm 12)
# Kullanım: scripts\senaryo.ps1 <senaryo> [saha]   (Windows PowerShell 5.1 ve sonrası)
param(
    [Parameter(Position = 0)][string]$Senaryo = "",
    [Parameter(Position = 1)][string]$Saha = "batman"
)

# docker çıktısındaki Türkçe karakterler doğru görünsün
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

# Hangi klasörden çağrılırsa çağrılsın depo kökünde çalış (docker compose compose.yaml'ı oradan bulur)
Push-Location (Split-Path -Parent $PSScriptRoot)

function Cik([int]$Kod) {
    Pop-Location
    exit $Kod
}

function Hata([string]$Mesaj) {
    Write-Host "HATA: $Mesaj" -ForegroundColor Red
    Cik 1
}

function Kullanim {
    Write-Host @'
Kullanım: scripts\senaryo.ps1 <senaryo> [saha]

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
'@
}

function Dc { & docker compose @args }

# Compose'un bildiği servis adlarından, konteyneri var olanlar / çalışanlar
function Mevcutlar { @(Dc ps -a --format '{{.Service}}') | ForEach-Object { $_.Trim() } }
function Calisanlar { @(Dc ps --status running --format '{{.Service}}') | ForEach-Object { $_.Trim() } }
function Calisiyor([string]$Servis) { (Calisanlar) -contains $Servis }

# Konteyner içinde komut çalıştırır: Komut <servis> <komut...>
function Komut([string]$Servis, [string[]]$Arg) {
    if (-not (Calisiyor $Servis)) { Hata "$Servis çalışmıyor (laboratuvar ayakta mı? docker compose up -d)" }
    Dc exec -T $Servis @Arg
    if ($LASTEXITCODE -ne 0) { Hata "$Servis içinde '$Arg' başarısız oldu" }
}

# Servisleri durdurur; zaten durmuş ya da hiç yaratılmamış olanlar atlanır
function Durdur([string[]]$Servisler) {
    $calisan = @($Servisler | Where-Object { Calisiyor $_ })
    if ($calisan.Count -eq 0) { Write-Host "(durdurulacak çalışan konteyner yok)"; return }
    Dc stop -t 2 @calisan
    if ($LASTEXITCODE -ne 0) { Hata "durdurma başarısız" }
}

# Servisleri başlatır; hiç yaratılmamış olanlar (ör. ajan) atlanır
function Baslat([string[]]$Servisler) {
    $mevcut = @(Mevcutlar)
    $var = @($Servisler | Where-Object { $mevcut -contains $_ })
    if ($var.Count -eq 0) { Hata "başlatılacak konteyner yok (laboratuvar ayakta mı? docker compose up -d)" }
    Dc start @var
    if ($LASTEXITCODE -ne 0) { Hata "başlatma başarısız" }
}

function Teshis([string]$Metin) { Write-Host "Beklenen teşhis: $Metin" }

if ($Senaryo -eq "" -or $Senaryo -eq "yardim") {
    Kullanim
    Cik 0
}

if ($Senaryo -eq "durum") {
    foreach ($s in @("batman", "adiyaman", "karadeniz")) {
        if (Calisiyor "$s-router") {
            Write-Host -NoNewline ("{0,-10} " -f $s)
            Komut "$s-router" "wanctl", "status"
        } else {
            Write-Host "${s}: router çalışmıyor"
        }
    }
    Cik 0
}

$SahaNo = @{ batman = 1; adiyaman = 2; karadeniz = 3 }
if (-not $SahaNo.ContainsKey($Saha)) { Hata "bilinmeyen saha: $Saha (batman, adiyaman, karadeniz)" }
$N = $SahaNo[$Saha]
$Router = "$Saha-router"
$SwitchAd = "$Saha-switch"
$Plc = "$Saha-plc"
$Kamera = "$Saha-kamera"
$Ajan = "$Saha-ajan"
$Yabanci = "sahanet-yabanci-$Saha"

switch ($Senaryo) {
    "normal" {
        Write-Host ">> ${Saha}: saha sıfırlanıyor"
        Baslat @("dns", $Router, $SwitchAd, $Plc, $Kamera, $Ajan)
        Start-Sleep -Seconds 2
        Komut $Router "wanctl", "normal"
        Komut $SwitchAd "portctl", "up"
        Komut $Plc "svcctl", "start", "502"
        Komut $Kamera "svcctl", "start", "554"
        Teshis "Normal"
    }
    "bozuk-hat" {
        Write-Host ">> ${Saha}: WAN hattı bozuluyor"
        Komut $Router "wanctl", "degrade"
        Teshis "WanDegraded"
    }
    "hat-kopar" {
        Write-Host ">> ${Saha}: WAN hattı kesiliyor"
        Komut $Router "wanctl", "cut"
        Teshis "SiteSilent, hat dönünce WanOutage doğrulaması"
    }
    "hat-onar" {
        Write-Host ">> ${Saha}: WAN hattı onarılıyor"
        Komut $Router "wanctl", "normal"
        Teshis "Normal (kesinti sonrası WanOutage doğrulaması)"
    }
    "cihaz-kapat" {
        Write-Host ">> ${Saha}: PLC konteyneri durduruluyor"
        Durdur @($Plc)
        Teshis "DeviceDown (PLC)"
    }
    "cihaz-ac" {
        Write-Host ">> ${Saha}: PLC konteyneri başlatılıyor"
        Baslat @($Plc)
    }
    "servis-durdur" {
        Write-Host ">> ${Saha}: PLC'de 502 dinleyicisi durduruluyor"
        Komut $Plc "svcctl", "stop", "502"
        Teshis "ServiceDown (PLC 502)"
    }
    "servis-baslat" {
        Write-Host ">> ${Saha}: PLC'de 502 dinleyicisi başlatılıyor"
        Komut $Plc "svcctl", "start", "502"
    }
    "port-kapat" {
        Write-Host ">> ${Saha}: switch saha ağı portu kapatılıyor"
        Komut $SwitchAd "portctl", "down"
        Teshis "InterfaceDown (switch), PLC ve kamera etkilenen"
    }
    "port-ac" {
        Write-Host ">> ${Saha}: switch saha ağı portu açılıyor"
        Komut $SwitchAd "portctl", "up"
    }
    "switch-kapat" {
        Write-Host ">> ${Saha}: switch konteyneri durduruluyor"
        Durdur @($SwitchAd)
        Teshis "DeviceDown (switch arızası, 2 cihaz etkilendi)"
    }
    "switch-ac" {
        Write-Host ">> ${Saha}: switch konteyneri başlatılıyor"
        Baslat @($SwitchAd)
    }
    "router-kapat" {
        Write-Host ">> ${Saha}: router konteyneri durduruluyor"
        Durdur @($Router)
        Teshis "SiteSilent, hat dönünce SiteRouterOutage doğrulaması"
    }
    "router-ac" {
        Write-Host ">> ${Saha}: router konteyneri başlatılıyor"
        Baslat @($Router)
    }
    "dns-bozuk" {
        Write-Host ">> merkez DNS durduruluyor (tüm sahaları etkiler)"
        Durdur @("dns")
        Teshis "DnsFailure"
    }
    "dns-onar" {
        Write-Host ">> merkez DNS başlatılıyor"
        Baslat @("dns")
    }
    "enerji-kes" {
        Write-Host ">> ${Saha}: sahanın tüm konteynerleri durduruluyor"
        Durdur @($Ajan, $Plc, $Kamera, $SwitchAd, $Router)
        Teshis "SiteSilent, hat dönünce PowerOrAgentOutage doğrulaması"
    }
    "enerji-ver" {
        Write-Host ">> ${Saha}: sahanın tüm konteynerleri başlatılıyor"
        Baslat @($Router, $SwitchAd, $Plc, $Kamera, $Ajan)
    }
    "yabanci-cihaz" {
        Write-Host ">> ${Saha}: LAN'a tanımsız cihaz ekleniyor (10.${N}.0.77)"
        docker inspect $Yabanci 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { Write-Host "$Yabanci zaten çalışıyor"; Cik 0 }
        docker network inspect "sahanet_${Saha}-lan" 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { Hata "sahanet_${Saha}-lan ağı yok (laboratuvar ayakta mı?)" }
        docker run -d --name $Yabanci --hostname "yabanci-$Saha" --init --cap-add NET_ADMIN `
            --network "sahanet_${Saha}-lan" --ip "10.${N}.0.77" `
            -e ROLE=device -e SNMP_NAME=yabanci-cihaz sahanet/netnode:dev | Out-Null
        if ($LASTEXITCODE -ne 0) { Hata "yabancı cihaz başlatılamadı" }
        Write-Host "$Yabanci çalışıyor"
        Teshis "UnknownHost"
    }
    "yabanci-kaldir" {
        Write-Host ">> ${Saha}: tanımsız cihaz kaldırılıyor"
        docker inspect $Yabanci 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { Hata "$Yabanci yok" }
        docker rm -f $Yabanci | Out-Null
        Write-Host "$Yabanci kaldırıldı"
    }
    default {
        Write-Host "Bilinmeyen senaryo: $Senaryo" -ForegroundColor Red
        Kullanim
        Cik 1
    }
}

Cik 0

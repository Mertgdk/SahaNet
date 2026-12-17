# SahaNet

Kararsız uydu, 4G ve kiralık hatla bağlı saha ağlarında bir kesintinin kök nedenini (hat mı, switch mi, port mu, servis mi, elektrik mi) otomatik bulup doğru ekibe bildiren izleme sistemi.

![CI](https://github.com/Mertgdk/SahaNet/actions/workflows/ci.yml/badge.svg)

## Problem

Petrol ve doğalgaz kuyu sahaları, deniz platformları ve şantiyeler merkeze VSAT, 4G ya da kiralık hatla bağlanır. Bir saha "düştüğünde" merkezdeki BT ekibi çoğu zaman hatta mı, sahadaki cihazda mı, tek bir serviste mi, yoksa elektrikte mi sorun olduğunu bilemez. Yanlış teşhis; boşa giden saha ziyareti, yanlış ekibe açılan kayıt ve uzayan kesinti demektir.

## Ne yapıyor

- Sahada çalışan ajan (.NET Worker Service) ağ geçidini, WAN hedeflerini, DNS'i ve cihazları (ping, TCP port, SNMP) ölçer. Aynı kod Windows'ta Windows Service, Linux'ta systemd servisi olarak çalışır.
- Periyodik ağ keşfi yapar (ping taraması, ARP, switch'in SNMP ARP tablosu) ve tanımsız bir cihaz LAN'a girerse bildirir.
- Periyodik traceroute yapar; WAN bozulduğunda hemen bir kez daha çalıştırır.
- Merkeze mTLS ile bağlanır. Bağlantı yokken ölçmeye devam eder, ölçümleri yerel SQLite'ta biriktirir, hat dönünce sırayla gönderir.
- Merkez sunucu (ASP.NET Core + PostgreSQL) ölçümleri kök neden kurallarından geçirir, olay açar ve kapatır, sorumlu ekibe e-posta ya da Telegram ile bildirir.
- React paneli harita, saha durumu, kök neden cümlesi, topoloji zinciri, gecikme ve kayıp grafikleri ve olay listesini canlı (SignalR) gösterir.
- Bir switch düştüğünde arkasındaki her cihaz için ayrı alarm üretmez; tek kök neden bildirir.
- Hat türüne göre eşik kullanır: uyduda 600 ms normaldir, fiberde arızadır.

## Kök neden nasıl bulunuyor

| Durum | Teşhis | Sorumlu ekip |
| --- | --- | --- |
| Router (yerel ağ geçidi) yanıt vermiyor | `LanGatewayDown`: saha router arızası | Saha Teknik |
| WAN hedeflerinin hiçbirine ulaşılamıyor, yerel ağ sağlam | `WanDown`: WAN hattı kopuk | Ağ ve Telekom |
| WAN'da kayıp, gecikme ya da jitter eşiği aşıldı | `WanDegraded`: WAN hattı kalitesiz | Ağ ve Telekom |
| WAN var, ad çözülemiyor | `DnsFailure` | Merkez Sistem |
| Switch ve arkasındaki cihazlar yanıt vermiyor | `DeviceDown`: "Switch arızası (2 cihaz etkilendi)"; alt cihazlar için ayrı alarm yok | Saha Teknik |
| Üst cihaz ayakta, SNMP'de ilgili port kapalı | `InterfaceDown`: "Port kapalı"; shutdown ile kablo/karşı uç kaybı ayrılır | Saha Teknik |
| Cihaz ping'e yanıt veriyor, TCP portu kapalı | `ServiceDown`: cihaz ayakta, servis durmuş | SCADA/Uygulama |
| Ping engelli ama SNMP ya da port cevap veriyor | Cihaz ayakta sayılır (yanlış alarm yok) | - |
| SNMP tanımlı ama cevap yok, ping var | `SnmpNoResponse` | Ağ ve Telekom |
| Ajandan veri gelmiyor | `SiteSilent`: merkez sahanın dış ucuna (router WAN adresi) kendisi ping atar; uç ayaktaysa "ajan/LAN sorunu", değilse "saha erişilemiyor" | Ağ ve Telekom |
| LAN'da tanımsız cihaz | `UnknownHost` | Ağ ve Telekom |

**Kesinti sonrası doğrulama.** Bağlantı yokken "hat mı koptu, elektrik mi gitti" sorusunun gerçek zamanlı cevabı yoktur ve SahaNet bunu uydurmaz: sessizlik anında "kesinleşmesi için bağlantının dönmesi bekleniyor" der. Ajan kesinti boyunca ölçmeye devam ettiği için hat dönünce biriken ölçümler merkeze gelir ve merkez nedeni geriye dönük doğrular. Boşluktaki ölçüm kapsaması yarıdan azsa "enerji kesintisi ya da ajan kapalıydı", yeterliyse ölçümlerin çoğunluk bulgusuna bakılır: yerel ağ sağlam ve WAN yoksa "WAN hattı kesintisi (doğrulandı)", router da yoksa "saha router arızası". Olay bu doğrulanmış neden ve sorumlu ekiple kapatılır. Ayrıntı: [docs/TASARIM.md](docs/TASARIM.md) bölüm 6 ve 7.

## Ekran görüntüleri

![Genel bakış](docs/img/genel-bakis.png)

Genel bakış: haritada saha durumları, kök neden cümleleri ve açık olaylar.

![Hat kopuk](docs/img/hat-kopuk.png)

Hat kopunca: sahaya ulaşılamıyor, kesinleşmesi için bağlantının dönmesi bekleniyor.

![Port kapalı](docs/img/port-kapali.png)

Switch portu kapanınca: tek bir "Port kapalı" bulgusu, PLC ve kamera "etkilenen" olarak işaretli (ayrı alarm yok).

![Doğrulandı](docs/img/dogrulandi.png)

Hat dönünce: biriken ölçümlerle kesintinin nedeni geriye dönük "doğrulandı" olarak yazılır.

## Mimari

```mermaid
flowchart LR
  subgraph SAHA["Saha (her biri ayrı ağ)"]
    A[SahaNet Ajan<br/>Windows Service / systemd]
    R[Saha Router<br/>NAT + WAN]
    SW[Switch<br/>SNMP]
    D1[PLC :502]
    D2[Kamera :554]
    BUF[(SQLite<br/>tampon)]
    A --- R
    A --- SW
    SW --- D1
    SW --- D2
    A --- BUF
  end
  R == "WAN (uydu / 4G / fiber)<br/>mTLS :8443" ==> S
  subgraph MERKEZ["Merkez"]
    S[SahaNet Sunucu<br/>ASP.NET Core]
    DB[(PostgreSQL)]
    DNS[DNS]
    M[SMTP / Telegram]
    P[Panel<br/>React + SignalR]
    S --- DB
    S --> M
    S -- "HTTP :8080 + SignalR" --> P
  end
```

Veri akışı: ölçüm, yerel tampona yazılır; yükleyici en eskiden başlayarak toplu gönderir; sunucu kaydeder (tekrar gelenleri eler); teşhis; olay motoru; bildirim ve panel. Tam tasarım: [docs/TASARIM.md](docs/TASARIM.md).

## Hızlı başlangıç

Gereksinim: Docker Desktop (Windows, macOS) ya da Docker Engine + Compose (Linux).

```bash
docker compose up -d --build
```

İlk derleme birkaç dakika sürer. Bitince:

- Panel: http://localhost:8088
- Mailpit (giden bildirim e-postaları): http://localhost:8025

Demo laboratuvarı 3 sahayı (Batman 4G, Adıyaman fiber, Karadeniz uydu) ayrı Docker ağlarında kurar; trafik gerçekten router ve switch konteynerlerinden geçer. Kapatmak için `docker compose down -v`.

## Senaryoları dene

Windows PowerShell: `.\scripts\senaryo.ps1 <senaryo> [saha]`. Linux, macOS, WSL: `./scripts/senaryo.sh <senaryo> [saha]`. Saha: `batman` (varsayılan), `adiyaman`, `karadeniz`. Demo zamanlaması: ajan 5 sn'de bir ölçer, sunucu 20 sn sessizlikte olay açar; yani sonuç genellikle 20-30 sn içinde panelde görünür.

```powershell
.\scripts\senaryo.ps1 hat-kopar batman
```

```bash
./scripts/senaryo.sh hat-kopar batman
```

| Senaryo | Ne yapar | Beklenen sonuç |
| --- | --- | --- |
| `normal` | Hat profilini taban değerlere döndürür, bozmaları kaldırır | Normal |
| `bozuk-hat` | WAN'da %40 kayıp (netem varsa 900 ms ± 300 ms) | `WanDegraded` |
| `hat-kopar` / `hat-onar` | WAN'ı iki yönde keser / açar | `SiteSilent`, hat dönünce `WanOutage` doğrulaması |
| `cihaz-kapat` / `cihaz-ac` | PLC konteynerini durdurur / başlatır | `DeviceDown` (PLC) |
| `servis-durdur` / `servis-baslat` | PLC'de 502 dinleyicisini durdurur / başlatır | `ServiceDown` |
| `port-kapat` / `port-ac` | Switch'in saha ağı arayüzünü kapatır / açar | `InterfaceDown` (switch), PLC ve kamera etkilenen |
| `switch-kapat` / `switch-ac` | Switch konteynerini durdurur / başlatır | `DeviceDown` (switch arızası, 2 cihaz etkilendi) |
| `router-kapat` / `router-ac` | Router konteynerini durdurur / başlatır | `SiteSilent`, sonra `SiteRouterOutage` doğrulaması |
| `dns-bozuk` / `dns-onar` | Merkez DNS'i durdurur / başlatır | `DnsFailure` |
| `enerji-kes` / `enerji-ver` | Sahanın tüm konteynerlerini durdurur / başlatır | `SiteSilent`, sonra `PowerOrAgentOutage` doğrulaması |
| `yabanci-cihaz` / `yabanci-kaldir` | LAN'a tanımsız bir konteyner ekler / kaldırır | `UnknownHost` |

Doğrulama (kesinti sonrası neden) için "onar / aç / ver" komutunu çalıştırın; hat döndükten sonra olay doğrulanmış nedenle kapanır.

**Gecikme benzetimi için `tc netem` gerekir.** Linux çekirdeklerinde genelde vardır; macOS Docker Desktop'ta ve WSL çekirdeği 6.6 ve üzerinde (`wsl --update`) çalışır. Eski WSL çekirdeklerinde netem yoktur: paket kaybı ve hat kesintisi yine `iptables` ile çalışır, yalnız gecikme senaryoları uyarı verir. Betik hangi yöntemin kullanıldığını yazar.

## Windows'ta servis olarak çalıştırma

Ajan, `Microsoft.Extensions.Hosting.WindowsServices` ile Windows Service olarak çalışır. Kurulum betiği dosyaları kopyalar, hizmeti otomatik başlatmaya ayarlar, çökerse 5/10/30 sn sonra yeniden başlatma kuralı ve Olay Günlüğü kaynağı ekler. Ölçümler `C:\ProgramData\SahaNet\buffer.db` içinde birikir.

```powershell
dotnet publish src/SahaNet.Agent -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/agent-win-x64
.\deploy\windows\install-service.ps1 -PublishDir .\artifacts\agent-win-x64 -ConfigFile .\demo\config\ankara-ofis.windows.json -CertDir C:\yol\sertifikalar
```

Ayrıntı: [deploy/windows/README.md](deploy/windows/README.md).

## Linux'ta systemd ile

Ajan, `Type=notify` bir systemd servisi olarak çalışır; `sahanet` sistem kullanıcısı ile, yalnız ham ICMP için gereken `CAP_NET_RAW` yetkisiyle, `Restart=always` ile.

```bash
dotnet publish src/SahaNet.Agent -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o artifacts/agent-linux-x64
sudo deploy/linux/install.sh artifacts/agent-linux-x64 /yol/agent.json /yol/sertifikalar
journalctl -u sahanet-agent -f
```

Ayrıntı: [deploy/linux/README.md](deploy/linux/README.md).

## Güvenlik

- **mTLS**: Ajan portu (:8443) istemci sertifikası olmadan TLS el sıkışmasını tamamlamaz. Sunucu istemci sertifikasını yalnız kendi kök CA'sına göre doğrular ve istemci kimlik doğrulama EKU'sunu ister.
- **CA sabitleme**: Ajan da sunucu sertifikasını yalnız aynı kök CA'ya göre doğrular; işletim sisteminin güven deposu kullanılmaz.
- **CN = saha kimliği**: Sertifikanın CN'i saha kimliğidir; başka sahanın adına veri gönderilirse sunucu 403 döner.
- Panel API'si ajan portundan, ajan ucu panel portundan erişilemez (ayrım bağlantının yerel portuna göre).
- SNMP salt okunur v2c; community `public` değil (demoda `sahanet-ro`).
- Sertifikalar ECDSA P-256; CA 5 yıl, uç sertifikalar 1 yıl. Demo PKI'ı `tools/SahaNet.CertGen` üretir; `demo/certs/` git'e girmez.

Bilinen sınırlar (demo kapsamı): panelde kimlik doğrulama yok, sertifika iptal listesi (CRL/OCSP) yok, SNMPv3 yok, gizli bilgiler kasada değil (demo parolaları yapılandırma dosyalarında), demo PFX dosyaları parolasız.

## Testler

| Proje | Test sayısı | Kapsam |
| --- | --- | --- |
| `tests/SahaNet.Core.Tests` | 120 | Kök neden kuralları, bastırma, eşikler, kesinti doğrulama, JSON |
| `tests/SahaNet.Agent.Tests` | 52 | Ping istatistiği, CIDR, ARP ayrıştırma (Windows Türkçe/İngilizce dahil), SQLite tampon, yükleyici, yapılandırma |
| `tests/SahaNet.Server.Tests` | 47 | Olay motoru, kabul ve tekrar eleme, sessizlik izleyici, bildirim, gerçek Kestrel üzerinde mTLS |
| `tests/SahaNet.E2E.Tests` | 15 | Docker demosuna karşı uçtan uca senaryolar |

```bash
dotnet test SahaNet.slnx
```

E2E testleri varsayılan olarak atlanır. Demo ayaktayken:

```bash
SAHANET_E2E=1 dotnet test tests/SahaNet.E2E.Tests     # PowerShell: $env:SAHANET_E2E = "1"
```

E2E testleri senaryo betiğini `bash` ile çağırır (Windows'ta Git Bash; başka bir yol için `SAHANET_BASH`). CI (`.github/workflows/ci.yml`) Ubuntu ve Windows'ta birim testlerini, paneli (derleme + lint) ve Docker demosuna karşı E2E testlerini çalıştırır.

## Proje yapısı

```
SahaNet/
  src/
    SahaNet.Core/       sözleşmeler (DTO), kök neden kuralları, kesinti doğrulama, ekip/öneri tablosu
    SahaNet.Agent/      ajan: problar, keşif, SQLite tampon, mTLS yükleyici
    SahaNet.Server/     ASP.NET Core: ajan API'si, panel API'si, SignalR, olay motoru, bildirim
  tools/SahaNet.CertGen/  demo PKI (kök CA, sunucu ve saha sertifikaları)
  panel/                Vite + React + TypeScript paneli
  tests/                xUnit: Core, Agent, Server, E2E
  deploy/
    docker/             imajlar (sunucu, ajan, certgen, ağ düğümü, DNS)
    windows/            Windows Service kurulum betikleri
    linux/              systemd unit ve kurulum betiği
  demo/config/          demo ajan yapılandırmaları
  scripts/              senaryo.ps1, senaryo.sh
  docs/                 TASARIM.md, ANLATIM.md
  compose.yaml          demo ağ laboratuvarı
```

## Teknolojiler

.NET 10 (Worker Service, ASP.NET Core, SignalR, EF Core), PostgreSQL 17, SQLite, SharpSnmpLib (SNMP), MailKit (SMTP), React 19 + TypeScript + Vite + Leaflet + Recharts, Docker Compose, xUnit, GitHub Actions.

## Sınırlamalar ve sonraki adımlar

- Gerçek zamanlı "hat mı enerji mi" ayrımı yapılamaz; doğrulama bağlantı dönünce yapılır.
- ARP yalnız aynı L2 ağını görür; L3 arkasındaki cihazların MAC adresi switch'in SNMP ARP tablosundan okunur.
- SNMP v2c kullanılıyor; SNMPv3 eklenmedi.
- Windows'ta DNS istemci önbelleği kısa DNS kesintilerini gizleyebilir.
- Panelde kimlik doğrulama yok (üretimde ters vekil + TLS + kimlik doğrulama arkasında çalışmalı).
- Sertifika iptal listesi (CRL/OCSP) yok.
- Sonraki adımlar: SNMPv3, panel kimliği, CRL, çok sayıda saha için zaman serisi depolama ve ileti kuyruğu.

## Lisans

MIT. Bkz. [LICENSE](LICENSE).

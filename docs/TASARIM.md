# SahaNet Tasarım Belgesi

Bu belge sistemin nasıl çalıştığını ve neden böyle tasarlandığını anlatır. Kodla birlikte güncel tutulur; sözleşmeler (bölüm 5) ve kök neden kuralları (bölüm 6) bağlayıcıdır.

## 1. Problem

Petrol ve doğalgaz kuyu sahaları, deniz platformları ve şantiyeler merkeze uydu (VSAT), 4G/LTE ya da kiralık hatla bağlanır. Bu hatlar kararsızdır. Bir saha "düştüğünde" merkezdeki BT ekibi şunları ayırt edemez:

- Hat mı koptu (operatörü aramak gerekir)?
- Sahadaki router ya da switch mi arızalandı (teknisyen göndermek gerekir)?
- Sadece tek bir cihaz ya da üzerindeki servis mi durdu?
- Sahada elektrik mi kesildi?

Yanlış teşhis boşa giden saha ziyareti, yanlış ekibe açılan arıza kaydı ve uzayan kesinti demektir.

## 2. Çözüm özeti

SahaNet üç parçadan oluşur:

1. **Ajan** (sahada çalışır, .NET Worker Service): Aynı kod Windows'ta Windows Service, Linux'ta systemd servisi olarak çalışır. Her döngüde ağ geçidini, WAN hedeflerini, DNS'i, cihazları (ping, TCP port, SNMP) ölçer; periyodik olarak ağ keşfi (ping taraması + ARP + switch'in SNMP ARP tablosu) ve traceroute yapar.
2. **Merkez sunucu** (ASP.NET Core + PostgreSQL): Ajanlardan karşılıklı sertifika doğrulamalı (mTLS) bağlantıyla ölçümleri alır, kök neden analizini yapar, olay (incident) açar/kapatır, doğru ekibe e-posta/Telegram ile bildirir, panele SignalR ile canlı veri iter.
3. **Panel** (React): Harita, saha durumları, kök neden cümlesi, topoloji zinciri, gecikme/kayıp grafikleri, olay listesi.

Projenin farkı **kök neden analizi** ve **kesinti sonrası doğrulama**dır:

- Ajan bağlıyken teşhisi sahadan gelen ham ölçümlerle yapar: "WAN hattı kopuk", "Switch arızası (2 cihaz etkilendi)", "Port kapatılmış", "Cihaz ayakta ama servis durmuş", "DNS hatası".
- Ajan sustuğunda merkez, sahanın dış ucuna (router'ın WAN adresi) kendisi ping atar: uç ayaktaysa "ajan/LAN sorunu", değilse "saha erişilemiyor".
- Ajan bağlantı yokken ölçmeye devam eder ve ölçümleri yerel SQLite'ta biriktirir. Hat geri gelince biriken ölçümler gönderilir ve merkez kesintinin **gerçek nedenini geriye dönük doğrular**: kesinti boyunca ölçüm varsa ve yerel ağ sağlamsa "WAN hattı kesintisi", ölçüm yoksa "enerji kesintisi ya da ajan kapalıydı", router'a da ulaşılamıyorsa "saha router arızası".

Sessizlik anında (bağlantı yokken) "hat mı koptu, elektrik mi gitti" sorusunun gerçek zamanlı cevabı yoktur; SahaNet bunu dürüstçe "kesinleşmesi için bağlantının dönmesi bekleniyor" diye gösterir ve bağlantı dönünce kesinleştirir.

## 3. Mimari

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

Veri akışı: ölçüm → yerel tampona yazılır → yükleyici en eskiden başlayarak toplu gönderir → sunucu kaydeder (tekrar gelenleri eler) → teşhis → olay motoru → bildirim + panel.

## 4. Bileşenler ve klasörler

| Klasör | Proje | Görev |
| --- | --- | --- |
| `src/SahaNet.Core` | Sınıf kütüphanesi | Ajan-sunucu sözleşmeleri (DTO), JSON ayarları, eşikler, **kök neden kuralları** (`SiteDiagnoser`), **kesinti doğrulama** (`OutageClassifier`), ekip ve öneri tablosu (`Playbook`). G/Ç yok, saf fonksiyonlar. |
| `src/SahaNet.Agent` | Worker Service | Ölçüm döngüsü, problar, keşif, SQLite tampon, mTLS yükleyici, Windows/Linux servis entegrasyonu. |
| `src/SahaNet.Server` | ASP.NET Core | Ajan API'si (mTLS, :8443), panel API'si + SignalR (:8080), EF Core + PostgreSQL, olay motoru, sessizlik izleyici, bildirimler, panelin statik dosyaları. |
| `tools/SahaNet.CertGen` | Konsol | Demo PKI: kök CA, sunucu sertifikası, her saha için istemci sertifikası (ECDSA P-256). |
| `panel/` | Vite + React + TypeScript | Web paneli. Derlenmiş hali sunucunun `wwwroot` klasörüne kopyalanır. |
| `deploy/docker/` | Dockerfile'lar | Sunucu, ajan, CertGen, ağ düğümü (router/switch/cihaz), DNS imajları. |
| `deploy/windows/`, `deploy/linux/` | Kurulum betikleri | Windows Service kurulumu (PowerShell), systemd unit dosyası ve kurulum betiği. |
| `demo/` | Yapılandırma | Demo ajan ve sunucu yapılandırmaları; sertifikalar `demo/certs/` altında üretilir (git'e girmez). |
| `scripts/` | Betikler | Senaryo çalıştırıcı (`senaryo.ps1`, `senaryo.sh`). |
| `tests/` | xUnit | `SahaNet.Core.Tests`, `SahaNet.Agent.Tests`, `SahaNet.Server.Tests`, `SahaNet.E2E.Tests` (Docker demosuna karşı uçtan uca, `SAHANET_E2E=1` ile çalışır). |

Hedef çatı: .NET 10 (LTS). Kök `compose.yaml` demo ortamını tek komutla kurar.

## 5. Sözleşmeler (SahaNet.Core)

JSON: `System.Text.Json`, camelCase, enum'lar metin (`JsonStringEnumConverter`), null alanlar yazılmaz. Tek kaynak: `SahaNetJson.Options`. Zamanlar `DateTimeOffset` UTC.

```csharp
namespace SahaNet.Core.Contracts;

public enum LinkType { Fiber, Cellular, Satellite }
public enum DeviceKind { Router, Switch, Plc, Camera, Server, Other }
public enum Severity { Info, Warning, Critical }
public enum SiteHealth { Ok, Degraded, Critical, Silent, Unknown }
public enum FindingCode {
  LanGatewayDown, WanDown, WanDegraded, DnsFailure, CenterServiceDown,
  DeviceDown, InterfaceDown, ServiceDown, SnmpNoResponse, SiteSilent, UnknownHost
}
public enum OutageCause { WanOutage, SiteRouterOutage, PowerOrAgentOutage, CenterSideIssue, Undetermined }

public sealed record AgentInfo(string Version, string Os, string Hostname, Guid BootId, DateTimeOffset StartedAt);
public sealed record SnapshotBatch(string SiteId, AgentInfo Agent, IReadOnlyList<Snapshot> Snapshots);

public sealed record Snapshot(
  string SiteId, Guid BootId, long Seq, DateTimeOffset MeasuredAt, int IntervalSeconds, LinkType LinkType,
  PingResult LanGateway,
  IReadOnlyList<PingResult> Wan,
  IReadOnlyList<DnsResult> Dns,
  IReadOnlyList<DeviceResult> Devices,
  UploadStatus Upload,
  DiscoveryResult? Discovery,      // yalnız keşif yapılan döngüde dolu
  TracerouteResult? Traceroute);   // yalnız traceroute yapılan döngüde dolu

public sealed record PingResult(string Target, int Sent, int Received,
  double? RttAvgMs, double? RttMinMs, double? RttMaxMs, double? JitterMs)
{
  public double LossPct => Sent == 0 ? 100 : Math.Round(100.0 * (Sent - Received) / Sent, 1);
  public bool Reachable => Received > 0;
}
public sealed record TcpResult(int Port, bool Open, double? ConnectMs, string? Error);
public sealed record DnsResult(string Name, bool Ok, double? DurationMs, IReadOnlyList<string> Addresses, string? Error);
public sealed record SnmpInterface(int Index, string Name, int Type, bool AdminUp, bool OperUp,
  long? InOctets, long? OutOctets, double? InBps, double? OutBps);
public sealed record SnmpResult(bool Ok, string? SysName, string? SysDescr, long? UptimeSeconds,
  IReadOnlyList<SnmpInterface> Interfaces, string? Error);
public sealed record DeviceResult(string DeviceId, string Name, DeviceKind Kind, string Ip, string? ParentId,
  PingResult Ping, IReadOnlyList<TcpResult> Tcp, SnmpResult? Snmp);
public sealed record UploadStatus(int ConsecutiveFailures, DateTimeOffset? LastSuccessAt, string? LastError);
public sealed record DiscoveredHost(string Ip, string? Mac, string Source, string? KnownDeviceId); // Source: "arp" | "snmp-arp" | "ping"
public sealed record DiscoveryResult(DateTimeOffset At, IReadOnlyList<DiscoveredHost> Hosts);
public sealed record TracerouteHop(int Ttl, string? Address, double? RttMs);
public sealed record TracerouteResult(string Target, DateTimeOffset At, bool Reached, IReadOnlyList<TracerouteHop> Hops);

public sealed record Finding(FindingCode Code, Severity Severity, string? TargetId,
  string Title, string Detail, IReadOnlyList<string> AffectedIds, string Team);
public sealed record Diagnosis(SiteHealth Health, IReadOnlyList<Finding> Findings)
{
  public string Headline => Findings.Count == 0 ? "Normal" : Findings[0].Title;
}
public sealed record OutageVerdict(OutageCause Cause, double Coverage, bool AgentRestarted, string Title, string Explanation);
```

Cihaz topolojisi (ad, tür, üst cihaz) ajan yapılandırmasından gelir ve her ölçümde taşınır; sunucuda ayrı bir cihaz kaydı tutulmaz. Saha yapılandırmasının tek doğru kaynağı ajandır, eşiklerin ve konumun tek doğru kaynağı sunucudur.

### Eşikler (`LinkThresholds.For(LinkType)`)

| Hat | Gecikme uyarı | Kayıp uyarı | Jitter uyarı |
| --- | --- | --- | --- |
| Fiber | 100 ms | %2 | 30 ms |
| Cellular (4G) | 300 ms | %5 | 80 ms |
| Satellite (VSAT) | 1000 ms | %5 | 200 ms |

Uydu hattında 600 ms gecikme normaldir, fiberde arızadır. Eşik hat türüne göre seçilir; sunucu yapılandırması saha bazında ezebilir.

### Ekipler ve öneriler (`Playbook`)

| Kod | Ekip | Önerilen aksiyon |
| --- | --- | --- |
| LanGatewayDown | saha | Saha router'ının enerjisini ve bağlantısını kontrol edin; gerekirse yerinde müdahale planlayın. |
| WanDown | ag | Hat sağlayıcısına (ISS/uydu) arıza kaydı açın; saha LAN'ı sağlam, yerinde müdahale gerekmeyebilir. |
| WanDegraded | ag | Kayıp ve gecikme değerlerini sağlayıcıyla paylaşın; traceroute çıktısında sorunun başladığı atlamaya bakın. |
| DnsFailure | sistem | Merkez DNS sunucusunu ve sahanın DNS ayarlarını kontrol edin; IP erişimi çalışıyor. |
| CenterServiceDown | sistem | Merkez SahaNet servisini ve güvenlik duvarı kurallarını kontrol edin; saha hattı sağlam. |
| DeviceDown | saha | Cihazın enerjisini ve kablosunu yerinde kontrol edin. |
| InterfaceDown | saha | Switch portunun yapılandırmasını (shutdown) ve kablosunu kontrol edin. |
| ServiceDown | uygulama | Cihaz ayakta; uygulamayı/servisi yeniden başlatın ve günlüklerine bakın. |
| SnmpNoResponse | ag | SNMP servisini, community ve erişim listesi ayarlarını kontrol edin. |
| SiteSilent | ag | Sahayla telefon/telsizle iletişime geçin; bağlantı dönünce kök neden otomatik doğrulanacak. |
| UnknownHost | ag | Tanımsız cihazın kime ait olduğunu doğrulayın; yetkisizse portu kapatın. |

Ekip adları: `ag` = Ağ ve Telekom Ekibi, `saha` = Saha Teknik Ekibi, `sistem` = Merkez Sistem Ekibi, `uygulama` = SCADA/Uygulama Ekibi.

## 6. Kök neden kuralları (`SiteDiagnoser.Diagnose(snapshot, thresholds)`)

Girdi tek bir ölçüm, çıktı `Diagnosis`. Kurallar sırayla uygulanır; "sonuç olan" bulgular bastırılır (bir switch düştüğünde arkasındaki her cihaz için ayrı alarm üretilmez).

Tanım: bir cihaz **yanıt veriyor** = ping'e en az bir yanıt **veya** SNMP başarılı **veya** en az bir TCP portu açık. ICMP'yi engelleyen ama SNMP'ye cevap veren cihaz ayakta sayılır.

1. **Yerel ağ geçidi**: `LanGateway` hiç yanıt vermiyorsa → `LanGatewayDown` (Critical, ekip saha). Başlık: "Saha router'ı (yerel ağ geçidi) yanıt vermiyor". Bu durumda WAN, DNS ve merkez kuralları değerlendirilmez (hepsi router'a bağlı). Cihaz kuralları yine çalışır; ama IP'si `LanGateway.Target` ile aynı olan cihaz için ayrıca `DeviceDown` üretilmez.
2. **WAN**: `Wan` listesindeki hedeflerin hiçbiri yanıt vermiyorsa → `WanDown` (Critical, ag). Başlık "WAN hattı kopuk". Ayrıntı yerel ağın sağlam olduğunu ve router gecikmesini söyler. DNS ve merkez kuralları atlanır.
3. **WAN kalitesi**: En düşük kayıplı WAN hedefi alınır. Kayıp, gecikme ya da jitter eşiği aşıyorsa → `WanDegraded` (Warning, ag). Başlık "WAN hattı kalitesiz"; ayrıntı aşılan her ölçüyü eşiğiyle yazar ("%40 paket kaybı (eşik %5), 820 ms gecikme (eşik 300 ms)").
4. **DNS**: WAN erişilebilir ve en az bir ad çözülemiyorsa → `DnsFailure` (Warning, sistem). Başlık "DNS çözümleme hatası"; ayrıntı "IP erişimi var, sorun DNS'te".
5. **Merkez**: WAN erişilebilir ve `Upload.ConsecutiveFailures >= 3` ise → `CenterServiceDown` (Warning, sistem). Bu bulgu sunucuya ancak bağlantı düzelince ulaşır; ajanın yerel günlüğü için de önemlidir.
6. **Cihazlar** (yanıt vermeyen her cihaz için, üst cihaz zinciri `ParentId` ile yukarı yürünür):
   - Üst cihaz da yanıt vermiyorsa: bu cihaz üst cihazdan **etkilenmiştir**, ayrı bulgu üretilmez; en üstteki yanıt vermeyen cihazın `AffectedIds` listesine girer.
   - Üst cihaz yanıt veriyor ve SNMP arayüzlerinden ethernet türünde (`Type == 6`) en az biri `OperUp == false` ise: kök neden üst cihazın portudur → üst cihaz için tek bir `InterfaceDown` (Critical, saha). Başlık "Port kapalı: {üst cihaz} {arayüz}". Ayrıntı yönetimsel kapatma (`AdminUp == false`, "shutdown") ile bağlantı kaybını (kablo/karşı uç) ayırır ve etkilenen cihazları sayar.
   - Aksi halde cihazın kendisi kök nedendir → `DeviceDown`. Router ve Switch için Critical, diğerleri için Warning. Altında etkilenen cihaz varsa başlık "Switch arızası: {ad}" ve ayrıntı "{n} cihaz da erişilemiyor: ...". Yoksa başlık "Cihaz yanıt vermiyor: {ad}".
   - Kullanılmayan kapalı portlar alarm değildir: `InterfaceDown` yalnız yanıt vermeyen bir alt cihazı açıklıyorsa üretilir.
7. **Servis**: Cihaz ping'e yanıt veriyor ama tanımlı TCP portlarından biri kapalıysa → `ServiceDown` (Warning, uygulama). Başlık "Servis yanıt vermiyor: {ad}:{port}", ayrıntı "Cihaz ayakta (ping {rtt} ms) fakat {port} portu bağlantı kabul etmiyor".
8. **SNMP**: Cihaz ping'e yanıt veriyor, SNMP tanımlı ama başarısızsa → `SnmpNoResponse` (Info, ag).

Sağlık: en az bir Critical → `Critical`; en az bir Warning → `Degraded`; aksi halde `Ok`. Bulgular önem derecesine göre (Critical önce) sıralanır; `Headline` ilk bulgunun başlığıdır.

`SiteSilent` ve `UnknownHost` bu fonksiyonda üretilmez; sunucu üretir (bölüm 8).

## 7. Kesinti sonrası doğrulama (`OutageClassifier.Classify`)

Girdi: boşluk başlangıcı (sessizlikten önceki son ölçüm zamanı), boşluk sonu (bağlantı dönünce gelen ilk taze ölçüm zamanı), boşluk içindeki ölçümler, ölçüm aralığı, ajanın yeniden başlayıp başlamadığı (`BootId` değişti mi). Her ölçüm için `SiteDiagnoser` çalıştırılır.

- `beklenen = (bitiş - başlangıç) / aralık`, `kapsama = boşluktaki ölçüm sayısı / beklenen` (0..1 arası kırpılır).
- `kapsama < 0.5` → `PowerOrAgentOutage`: "Saha enerji kesintisi ya da ajan kapalıydı". Ajan yeniden başladıysa açıklamaya eklenir. Kapsama değeri açıklamada yüzde olarak yazılır.
- Aksi halde boşluktaki ölçümlerin çoğunluk bulgusuna bakılır:
  - `LanGatewayDown` çoğunluktaysa → `SiteRouterOutage`: "Saha router arızası".
  - `WanDown` çoğunluktaysa → `WanOutage`: "WAN hattı kesintisi (doğrulandı)"; açıklama: "Kesinti boyunca ajan ölçmeye devam etti, yerel ağ sağlamdı, merkez hedeflerine ulaşılamadı."
  - `CenterServiceDown` çoğunluktaysa → `CenterSideIssue`: "Merkez taraflı sorun".
  - Hiçbiri → `Undetermined`.

## 8. Sunucu: kabul, olay motoru, sessizlik, bildirim

**Kabul (`POST /api/agent/v1/snapshots`, yalnız :8443)**

1. İstemci sertifikasının CN'i saha kimliğidir. Gövdedeki `SiteId` ve her ölçümün `SiteId`'si CN ile aynı değilse 403.
2. `(SiteId, BootId, Seq)` benzersizdir; tekrar gelen ölçüm sessizce atlanır (ajan zaman aşımından sonra aynı paketi yeniden gönderebilir). Yanıt: `{ accepted, duplicates, serverTime }`.
3. `receivedAt - measuredAt > 2 × aralık` ise ölçüm **gecikmeli** (`IsLate`) işaretlenir; panelde "kesinti sırasında biriktirildi" diye ayrı renkte gösterilir.
4. Saha kaydı güncellenir: son görülme, son ölçüm, ajan sürümü/OS, uzak IP (NAT'lı router'ın WAN adresi; sessizlikte buna ping atılır, yapılandırmadaki `EdgeIp` ezer).
5. Sahada açık `SiteSilent` olayı varsa ve partide taze ölçüm varsa: boşluktaki ölçümler veritabanından alınır, `OutageClassifier` çalışır, olay kapatılır ve doğrulanan kök neden yazılır, bildirim gider.
6. Taze ölçümler (`now - measuredAt <= FreshnessSeconds`) olay motoruna verilir. Eski ölçümler yalnız saklanır ve doğrulamada kullanılır; geçmişteki bir olay için şimdi alarm gönderilmez.
7. Keşif sonucu varsa `discovered_hosts` güncellenir; ilk kez görülen ve yapılandırmada olmayan bir cihaz için `UnknownHost` (Info) olayı açılır, bir sonraki keşifte görünmezse kapanır.
8. Panele `siteUpdated` ve değişen olaylar için `incidentChanged` itilir.

**Olay motoru (histerezis ve tekilleştirme)**

- Anahtar: `(SiteId, Code, TargetId)`. Aynı anahtar için en fazla bir açık olay.
- Bir bulgu art arda `OpenAfter` (varsayılan 2) taze ölçümde görülürse olay açılır; art arda `ResolveAfter` (varsayılan 2) ölçümde görülmezse kapanır. Böylece tek bir kayıp paket alarm üretmez ve alarm "çırpınmaz".
- Açılışta bir, kapanışta bir bildirim gider (kapanışta süre yazılır). Aynı arıza için tekrar tekrar mesaj atılmaz.
- Sunucu yeniden başlarsa açık olaylar veritabanından yüklenir; sayaçlar sıfırdan başlar.

**Sessizlik izleyici** (arka plan servisi, `CheckIntervalSeconds` aralıkla)

- `now - lastSeenAt > ThresholdSeconds` ve açık `SiteSilent` yoksa: sahanın uç IP'sine 3 ping atılır.
  - Uç yanıt veriyor → `SiteSilent` (Critical, ag), başlık "Ajandan veri gelmiyor (saha router'ı ayakta)": sorun sahanın içinde (ajan, sunucusu ya da LAN).
  - Uç yanıt vermiyor → `SiteSilent` (Critical, ag), başlık "Saha erişilemiyor", ayrıntı "WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek."
- Olay açıkken uç durumu her döngüde yeniden ölçülür ve ayrıntı güncellenir.
- Hiç bağlanmamış saha `Unknown` kalır, sessizlik olayı açılmaz.

**Bildirim**

- Kanallar: SMTP (MailKit; demoda Mailpit) ve Telegram Bot API (token tanımlıysa). Kuyruk (`Channel<T>`) + arka plan gönderici; hata günlüğe yazılır, ana akışı bloklamaz.
- Alıcı, bulgunun ekibine göre seçilir (`Alerting:Teams:{ekip}` e-posta listesi, `Alerting:Telegram:ChatIds:{ekip}`). Kesinti doğrulamasında neden ekibine de gider.
- Konu biçimi: `[SahaNet] KRİTİK | Batman Kuyu Sahası | WAN hattı kopuk`, kapanışta `[SahaNet] ÇÖZÜLDÜ | ... (süre 3 dk 20 sn)`, doğrulamada `[SahaNet] ÇÖZÜLDÜ | ... | Kök neden: WAN hattı kesintisi (doğrulandı)`.
- Gövde: saha, olay, ayrıntı, sorumlu ekip, önerilen aksiyon, zaman (Europe/Istanbul), panel bağlantısı.

**Saklama**: Ham ölçümler `Retention:Days` (varsayılan 7) gün sonra silinir.

## 9. API ve SignalR

Ajan portu (:8443, mTLS zorunlu): yalnız `POST /api/agent/v1/snapshots`. Panel uçları bu porttan, ajan ucu panel portundan erişilemez. Ayrım `Host` başlığına göre değil bağlantının yerel portuna (`Connection.LocalPort`) göre yapılır; Docker port eşlemesinde (8088 → 8080) `Host` başlığı dış portu taşıdığı için `RequireHost` yanlış sonuç verir.

Panel portu (:8080, HTTP; üretimde ters vekil + TLS + kimlik doğrulama arkasında çalışır):

| Uç | Yanıt |
| --- | --- |
| `GET /api/health` | `{ status, database }` |
| `GET /api/sites` | `SiteSummary[]` |
| `GET /api/sites/{id}` | `SiteDetail` |
| `GET /api/sites/{id}/metrics?minutes=60` | `MetricPoint[]` (en fazla 1440 dk) |
| `GET /api/incidents?status=open\|all&siteId=&limit=100` | `IncidentView[]` (yeni olan önce) |
| `/hubs/live` (SignalR) | Sunucudan istemciye: `siteUpdated(SiteSummary)`, `incidentChanged(IncidentView)` |

```ts
type SiteHealth = 'Ok' | 'Degraded' | 'Critical' | 'Silent' | 'Unknown';
interface SiteSummary {
  id: string; name: string; lat: number | null; lon: number | null;
  linkType: 'Fiber' | 'Cellular' | 'Satellite';
  health: SiteHealth; headline: string;            // kök neden cümlesi
  lastSeenAt: string | null; edgeIp: string | null;
  agentOs: string | null; agentVersion: string | null;
  lanRttMs: number | null;
  wan: { rttMs: number | null; lossPct: number | null; jitterMs: number | null } | null;
  openIncidents: number;
}
interface DeviceView {
  id: string; name: string; kind: string; ip: string; parentId: string | null;
  state: 'Up' | 'Down' | 'Affected' | 'Degraded' | 'Unknown'; // Affected: üst cihaz/port yüzünden erişilemiyor
  note: string | null; pingRttMs: number | null;
  tcp: { port: number; open: boolean }[];
  snmp: { ok: boolean; sysName: string | null; uptimeSeconds: number | null;
          interfaces: { name: string; adminUp: boolean; operUp: boolean; inBps: number | null; outBps: number | null }[] } | null;
}
interface SiteDetail extends SiteSummary {
  lanGateway: { target: string; reachable: boolean; rttMs: number | null } | null;
  wanTargets: { target: string; reachable: boolean; rttMs: number | null; lossPct: number; jitterMs: number | null }[];
  dns: { name: string; ok: boolean; durationMs: number | null; error: string | null }[];
  devices: DeviceView[];
  findings: { code: string; severity: string; title: string; detail: string; team: string; targetId: string | null; affectedIds: string[] }[];
  discovered: { ip: string; mac: string | null; source: string; knownDeviceId: string | null; firstSeen: string; lastSeen: string }[];
  traceroute: { target: string; at: string; reached: boolean; hops: { ttl: number; address: string | null; rttMs: number | null }[] } | null;
}
interface MetricPoint { t: string; lanRttMs: number | null; wanRttMs: number | null; wanLossPct: number | null; wanJitterMs: number | null; late: boolean; }
interface IncidentView {
  id: number; siteId: string; siteName: string; code: string; severity: 'Info' | 'Warning' | 'Critical';
  title: string; detail: string; team: string; teamName: string; action: string;
  targetId: string | null; affectedIds: string[];
  openedAt: string; resolvedAt: string | null;
  confirmedCause: string | null; confirmedTitle: string | null; confirmedExplanation: string | null; coverage: number | null;
}
```

## 10. Veritabanı (PostgreSQL, EF Core migration'ları)

| Tablo | Alanlar |
| --- | --- |
| `sites` | id (pk), name, lat, lon, link_type, edge_ip, last_seen_at, last_snapshot_at, agent_version, agent_os, boot_id, last_snapshot_json, last_diagnosis_json |
| `snapshots` | id (bigserial), site_id, boot_id, seq, measured_at, received_at, is_late, lan_rtt_ms, wan_rtt_ms, wan_loss_pct, wan_jitter_ms, finding_codes, payload (jsonb). Benzersiz: (site_id, boot_id, seq). İndeks: (site_id, measured_at). |
| `incidents` | id, site_id, code, target_id, severity, title, detail, team, affected_ids, opened_at, last_seen_at, resolved_at, silence_started_at, confirmed_cause, confirmed_title, confirmed_explanation, coverage |
| `discovered_hosts` | (site_id, ip) pk, mac, source, known_device_id, first_seen, last_seen |
| `alert_log` | id, incident_id, kind (opened/resolved/confirmed), channel, recipient, sent_at, success, error |

## 11. Güvenlik

- **mTLS**: Ajan portu istemci sertifikası olmadan TLS el sıkışmasını tamamlamaz. Sunucu, istemci sertifikasını yalnız kendi kök CA'sına göre doğrular (`X509ChainTrustMode.CustomRootTrust`), istemci kimlik doğrulama EKU'sunu (1.3.6.1.5.5.7.3.2) ister. Sertifikanın CN'i saha kimliğidir; başka sahanın adına veri gönderilemez.
- Ajan da sunucu sertifikasını yalnız aynı kök CA'ya göre doğrular (sabitleme). İşletim sisteminin güven deposu kullanılmaz; araya giren biri başka bir CA'dan sertifika gösterse bağlantı kurulmaz.
- Sertifikalar ECDSA P-256; CA 5 yıl, uç sertifikalar 1 yıl. CA özel anahtarı (`ca.key`) yalnız sertifika üretilen makinede kalmalıdır.
- SNMP v2c salt okunur, community `public` değil; demoda `sahanet-ro`. Üretimde SNMPv3 (authPriv) önerilir.
- Kapsam dışı (demo): panel kimlik doğrulaması, sertifika iptal listesi (CRL/OCSP), gizli bilgilerin kasada tutulması. README'de açıkça yazılır.

## 12. Demo ağ laboratuvarı (Docker Compose)

Her saha ayrı Docker ağlarında durur; trafik gerçekten router ve switch konteynerlerinden geçer.

| Ağ | Alt ağ | Üyeler |
| --- | --- | --- |
| `merkez` | 172.30.0.0/24 | sunucu .10, dns .53, mailpit .25, router WAN uçları .101 (batman) .102 (adiyaman) .103 (karadeniz) |
| `db` (internal) | 172.30.9.0/24 | sunucu, postgres |
| `<saha>-lan` (izole) | 10.N.0.0/24 | router .1, switch .2, ajan .10 |
| `<saha>-saha` (izole) | 10.N.1.0/24 | switch .1, plc .11, kamera .12 |

N: batman=1, adiyaman=2, karadeniz=3.

Saha ağları `internal: true` değildir: Docker 29, internal bir ağdan çıkan paketleri router konteyneri yönlendirse bile düşürür. Bunun yerine `com.docker.network.bridge.inhibit_ipv4: "true"` kullanılır; host bu ağlarda IP almaz, saha dışarıya yalnız kendi router'ı üzerinden çıkabilir.

| Saha | Ad | Hat | Konum |
| --- | --- | --- | --- |
| batman | Batman Kuyu Sahası | Cellular (4G) | 37.88, 41.13 |
| adiyaman | Adıyaman Üretim Sahası | Fiber | 37.76, 38.28 |
| karadeniz | Karadeniz Doğalgaz Platformu | Satellite (VSAT) | 41.95, 31.40 |
| ankara-ofis | Ankara Merkez Ofis (Windows ajanı) | Fiber | 39.92, 32.85 |

`ankara-ofis` Compose'da yoktur; Windows'ta servis olarak çalışan ajanı temsil eder ve sunucuya `https://localhost:8443` üzerinden bağlanır.

**Ağ düğümü imajı** (`deploy/docker/netnode`, Alpine): `net-snmp` (snmpd), `iproute2`, `iproute2-tc`, `iptables`, `socat`. Rolü `ROLE` ortam değişkeniyle seçilir:

- `router`: IP yönlendirme açık; WAN arayüzünü IP'sinden bulur (Docker'da arayüz sırası sabit değildir); WAN çıkışında NAT (MASQUERADE); hat profiline göre temel gecikme (netem varsa).
- `switch`: iki bacaklı L3 switch (LAN ↔ saha ağı), yönlendirme açık.
- `device`: saha ağındaki cihaz; LAN'a dönüş rotası switch üzerinden; `TCP_PORTS` için `socat` dinleyicileri.
- Hepsi snmpd çalıştırır (salt okunur community `sahanet-ro`); SNMP verisi konteynerin gerçek arayüzlerinden gelir, sahte değildir.

**Ajan konteyneri**: varsayılan rotayı saha router'ına, saha ağına giden rotayı switch'e çevirir (`NET_ADMIN`); DNS sunucusu olarak merkez DNS'i (172.30.0.53) kullanır. Böylece WAN kesilince DNS de gerçekten kesilir.

**Hat bozma yöntemi**: `tc netem` çekirdekte varsa gecikme, jitter ve kayıp onunla yapılır. Yoksa (ör. WSL çekirdeği 5.15) kayıp `iptables -m statistic` ile, hat kopması her durumda `iptables DROP` ile yapılır; gecikme senaryoları uyarı verir. Betik hangi yöntemin kullanıldığını yazar.

**Senaryolar** (`scripts/senaryo.ps1 <senaryo> [saha]`, Linux/macOS için `senaryo.sh`):

| Senaryo | Ne yapar | Beklenen teşhis |
| --- | --- | --- |
| `normal` | Hat profilini temel değerlere döndürür, tüm bozmaları kaldırır | Normal |
| `bozuk-hat` | WAN'da %40 kayıp (+ netem varsa 900 ms ± 300 ms) | WanDegraded |
| `hat-kopar` / `hat-onar` | WAN'ı iki yönde keser / açar | SiteSilent (uç erişilemiyor) → düzelince WanOutage doğrulaması |
| `cihaz-kapat` / `cihaz-ac` | PLC konteynerini durdurur / başlatır | DeviceDown (PLC) |
| `servis-durdur` / `servis-baslat` | PLC'deki 502 dinleyicisini durdurur / başlatır | ServiceDown |
| `port-kapat` / `port-ac` | Switch'in saha ağı arayüzünü kapatır / açar | InterfaceDown (switch), PLC ve kamera "etkilenen" |
| `switch-kapat` / `switch-ac` | Switch konteynerini durdurur / başlatır | DeviceDown (Switch arızası, 2 cihaz etkilendi) |
| `router-kapat` / `router-ac` | Router konteynerini durdurur / başlatır | SiteSilent → SiteRouterOutage doğrulaması |
| `dns-bozuk` / `dns-onar` | Merkez DNS'i durdurur / başlatır | DnsFailure |
| `enerji-kes` / `enerji-ver` | Sahanın tüm konteynerlerini durdurur / başlatır | SiteSilent → PowerOrAgentOutage doğrulaması |
| `yabanci-cihaz` / `yabanci-kaldir` | Saha LAN'ına tanımsız bir konteyner ekler / kaldırır | UnknownHost |

Demo zamanlaması: ajan 5 sn'de bir ölçer, sunucu 20 sn sessizlikte olay açar, histerezis 2 ölçüm. Üretim varsayılanları: 30 sn, 120 sn, 2.

## 13. Test stratejisi

| Katman | Ne test edilir |
| --- | --- |
| Core | Her kök neden kuralı, bastırma (switch → alt cihazlar), port kapalı ile cihaz arızası ayrımı, hat türüne göre eşik, kesinti doğrulama (kapsama, çoğunluk, yeniden başlama), JSON gidiş-dönüş |
| Ajan | Ping istatistiği (kayıp, jitter), CIDR genişletme, ARP ayrıştırma (Linux `/proc/net/arp`, Windows `arp -a` İngilizce ve Türkçe çıktı), SQLite tampon (sıra, silme, üst sınır, yeniden açınca kalıcılık), yükleyici (yalnız 2xx'te siler, geri çekilme), yapılandırma doğrulama |
| Sunucu | Olay motoru (histerezis, tekilleştirme, tek bildirim), kabul (tekrar eleme, CN uyuşmazlığı 403, gecikmeli işaretleme, eski ölçümle alarm yok), sessizlik izleyici (uç ayakta/değil), kesinti doğrulama akışı, bildirim metni ve ekip yönlendirme, **gerçek Kestrel üzerinde mTLS** (geçerli sertifika, sertifikasız, yabancı CA, yanlış CN, panel ucunun ajan portunda kapalı olması) |
| Uçtan uca | Docker demosu ayakta iken senaryolar çalıştırılır ve API'den beklenen teşhis, Mailpit'ten tek e-posta doğrulanır |

## 14. Uygulama notları

- Kültür bağımsızlık: Türkçe Windows'ta `double.Parse("0.5")` hata verir, `"i".ToUpper()` "İ" olur. Bütün ayrıştırma ve sayı biçimlendirme `CultureInfo.InvariantCulture`, metin karşılaştırmaları `StringComparison.Ordinal(IgnoreCase)` ile yapılır. Yalnız kullanıcıya gösterilen tarih metinleri `tr-TR`.
- Zaman: kodda `DateTime.Now` yok; `TimeProvider` enjekte edilir, testlerde `FakeTimeProvider`.
- Ajan ölçümü önce diske yazar, gönderim ayrı döngüdür ("önce kaydet, sonra gönder"); ajan çökse de ölçüm kaybolmaz.
- Kod yorumları ve kullanıcıya görünen metinler Türkçe, tanımlayıcılar İngilizce.

## 15. Sınırlamalar

- Gerçek zamanlı "hat mı enerji mi" ayrımı yapılamaz; doğrulama bağlantı dönünce yapılır (bölüm 7).
- ARP yalnız aynı L2 ağını görür; L3 arkasındaki cihazların MAC adresi switch'in SNMP ARP tablosundan okunur.
- Demo SNMP v2c kullanır; SNMPv3 eklenmedi.
- Windows'ta DNS istemci önbelleği kısa DNS kesintilerini gizleyebilir.

## 16. Yapılandırma şemaları

**Ajan** (`SAHANET_AGENT_CONFIG` ortam değişkenindeki JSON dosyası; yoksa çalışma klasöründeki `sahanet-agent.json`; ortam değişkenleri `SAHANET_` önekiyle ezer, ör. `SAHANET_Agent__SiteId`):

```json
{
  "Agent": {
    "SiteId": "batman",
    "LinkType": "Cellular",
    "IntervalSeconds": 5,
    "Server": {
      "Url": "https://172.30.0.10:8443",
      "ClientCertificate": "/certs/batman.pfx",
      "ClientCertificatePassword": "",
      "CaCertificate": "/certs/ca.crt",
      "TimeoutSeconds": 8,
      "BatchSize": 100,
      "MaxBackoffSeconds": 15
    },
    "Ping": { "Count": 4, "IntervalMs": 200, "TimeoutMs": 1500 },
    "LanGateway": "10.1.0.1",
    "WanTargets": ["172.30.0.10", "172.30.0.53"],
    "DnsNames": ["merkez.sahanet.lab"],
    "Devices": [
      { "Id": "router", "Name": "Saha Router", "Kind": "Router", "Ip": "10.1.0.1", "SnmpCommunity": "sahanet-ro" },
      { "Id": "switch", "Name": "Ana Switch", "Kind": "Switch", "Ip": "10.1.0.2", "SnmpCommunity": "sahanet-ro" },
      { "Id": "plc", "Name": "Kuyu Başı PLC", "Kind": "Plc", "Ip": "10.1.1.11", "Parent": "switch", "TcpPorts": [502], "SnmpCommunity": "sahanet-ro" },
      { "Id": "kamera", "Name": "Güvenlik Kamerası", "Kind": "Camera", "Ip": "10.1.1.12", "Parent": "switch", "TcpPorts": [554], "SnmpCommunity": "sahanet-ro" }
    ],
    "Discovery": { "Enabled": true, "IntervalSeconds": 60, "Cidrs": ["10.1.0.0/24", "10.1.1.0/24"], "IgnoreIps": ["10.1.0.254", "10.1.1.254"] },
    "Traceroute": { "Enabled": true, "Target": "172.30.0.10", "IntervalSeconds": 300, "MaxHops": 12 },
    "Buffer": { "Path": "/data/buffer.db", "MaxRows": 100000 }
  }
}
```

- `LanGateway: "auto"` işletim sisteminin varsayılan ağ geçidini kullanır (Windows ofis ajanı için).
- `SnmpCommunity` boşsa cihaz SNMP ile sorgulanmaz; `TcpPorts` boşsa port kontrolü yapılmaz.
- Traceroute ayrıca WAN durumu `Ok`'tan `WanDegraded`/`WanDown`'a geçtiğinde hemen bir kez çalışır.

**Sunucu** (`appsettings.json`, demo için `appsettings.Demo.json`, `ASPNETCORE_ENVIRONMENT=Demo`):

```json
{
  "ConnectionStrings": { "SahaNet": "Host=postgres;Database=sahanet;Username=sahanet;Password=sahanet" },
  "SahaNet": {
    "PanelPort": 8080,
    "AgentPort": 8443,
    "PublicPanelUrl": "http://localhost:8088",
    "Tls": { "ServerCertificate": "/certs/server.pfx", "ServerCertificatePassword": "", "CaCertificate": "/certs/ca.crt" },
    "Silence": { "ThresholdSeconds": 20, "CheckIntervalSeconds": 5 },
    "Incidents": { "OpenAfter": 2, "ResolveAfter": 2, "FreshnessSeconds": 30 },
    "Retention": { "Days": 7 },
    "Sites": [
      { "Id": "batman", "Name": "Batman Kuyu Sahası", "Lat": 37.88, "Lon": 41.13, "LinkType": "Cellular" },
      { "Id": "adiyaman", "Name": "Adıyaman Üretim Sahası", "Lat": 37.76, "Lon": 38.28, "LinkType": "Fiber" },
      { "Id": "karadeniz", "Name": "Karadeniz Doğalgaz Platformu", "Lat": 41.95, "Lon": 31.40, "LinkType": "Satellite" },
      { "Id": "ankara-ofis", "Name": "Ankara Merkez Ofis (Windows ajanı)", "Lat": 39.92, "Lon": 32.85, "LinkType": "Fiber" }
    ],
    "Alerting": {
      "Smtp": { "Enabled": true, "Host": "mailpit", "Port": 1025, "UseSsl": false, "From": "sahanet@sahanet.lab", "User": "", "Password": "" },
      "Telegram": { "BotToken": "", "ChatIds": {} },
      "Teams": {
        "ag": ["ag-ekibi@sahanet.lab"],
        "saha": ["saha-teknik@sahanet.lab"],
        "sistem": ["sistem@sahanet.lab"],
        "uygulama": ["scada@sahanet.lab"]
      }
    }
  }
}
```

Saha kaydında `EdgeIp` ve eşikler (`RttWarnMs`, `LossWarnPct`, `JitterWarnMs`) isteğe bağlıdır. Yapılandırmada olmayan ama geçerli sertifikayla bağlanan saha otomatik kaydedilir (konumsuz).

**Sertifika aracı** (`SahaNet.CertGen`):

```
SahaNet.CertGen init  --out <klasör> --sites batman,adiyaman,karadeniz,ankara-ofis --server-dns merkez.sahanet.lab,localhost,server --server-ip 172.30.0.10,127.0.0.1 [--force]
SahaNet.CertGen issue --out <klasör> --site <saha-id>
```

`init` yoksa üretir, varsa korur (`--force` uç sertifikaları yeniler; CA'yı asla ezmez): `ca.crt`, `ca.key`, `server.crt`, `server.key`, `server.pfx`, her saha için `<saha>.crt`, `<saha>.key`, `<saha>.pfx`. PFX dosyaları parolasızdır (demo). `issue` mevcut CA ile tek bir saha sertifikası üretir.

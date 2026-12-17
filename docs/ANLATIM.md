# SahaNet anlatım rehberi (mülakat hazırlığı)

Bu belge Mert'in projeyi anlatması içindir. Her şey repodaki koda ve `docs/TASARIM.md`'ye dayanır; bilmediğin bir şey sorulursa uydurma, "bunu projede yapmadım, şöyle yapardım" de.

## 1. İki dakikalık anlatım

**Problem.** Petrol ve doğalgaz sahaları merkeze uydu, 4G ya da kiralık hatla bağlanır. Bu hatlar kararsızdır. Saha düştüğünde merkezdeki BT ekibi hattın mı koptuğunu, sahadaki switch'in mi bozulduğunu, sadece bir cihazdaki servisin mi durduğunu yoksa elektriğin mi gittiğini ayıramaz. Yanlış teşhis boşa saha ziyareti ve yanlış ekibe açılan kayıt demek.

**Nasıl.** Sahada bir ajan çalışıyor (.NET Worker Service; Windows'ta Windows Service, Linux'ta systemd). Ağ geçidini, WAN hedeflerini, DNS'i ve cihazları ping, TCP port ve SNMP ile ölçüyor. Ölçümü önce yerel SQLite'a yazıyor, sonra mTLS ile merkeze gönderiyor. Merkez ölçümü kök neden kurallarından geçiriyor: router yanıt vermiyorsa saha router'ı, WAN yoksa ama yerel ağ sağlamsa hat, switch düştüyse tek bir "switch arızası" (arkasındaki cihazlar için ayrı alarm yok), ping var ama port kapalıysa servis. Her bulgunun sorumlu ekibi var: ağ, saha, sistem, SCADA. Bağlantı tamamen kesilirse "hat mı elektrik mi" gerçek zamanlı bilinemez; sistem bunu uydurmuyor. Ajan kesinti boyunca ölçmeye devam ettiği için hat dönünce biriken ölçümler gelir ve merkez nedeni geriye dönük doğrular.

**Sonuç.** Docker Compose ile 3 sahalı gerçek bir ağ laboratuvarı kurdum (router, switch, PLC, kamera konteynerleri; NAT, SNMP, gerçek yönlendirme). Betikle hat kopar, port kapat, servis durdur; 20-30 saniyede panelde doğru teşhis ve doğru ekibe e-posta çıkıyor. 219 birim testi ve Docker demosuna karşı 15 uçtan uca test var.

## 2. Mülakatta canlı demo

Önceden: `docker compose up -d --build` (ilk derleme birkaç dakika sürer, mülakattan önce yap), http://localhost:8088 ve http://localhost:8025 sekmeleri açık, `.\scripts\senaryo.ps1 normal batman` ile temiz başla. Üç sahanın da "Ok" olduğunu gör. Hazır bir komut penceresi ve panel yan yana olsun.

### Senaryo 1: hat-kopar -> doğrulandı

```powershell
.\scripts\senaryo.ps1 hat-kopar batman
```

Söyle: "Batman sahasının WAN hattını iki yönde kesiyorum. Ajan ayakta ve ölçmeye devam ediyor, ama merkeze ulaşamıyor." 20-30 sn sonra panelde saha kırmızı, "Saha erişilemiyor" çıkar. Söyle: "Merkez sahanın dış ucuna kendisi ping atıyor, cevap yok. Bu aşamada hat mı elektrik mi diye bilemez, bunu dürüstçe yazıyor." Sonra:

```powershell
.\scripts\senaryo.ps1 hat-onar batman
```

Biriken ölçümler gelir, olay "WAN hattı kesintisi (doğrulandı)" ile kapanır. Söyle: "Kesinti boyunca ajan ölçmeye devam etti ve yerel ağ sağlamdı, o yüzden neden hat. Elektrik olsaydı ölçüm olmayacaktı ve kapsama düşük çıkacaktı." Mailpit'te açılış ve kapanış e-postalarını göster (neden ekibi Ağ ve Telekom).

### Senaryo 2: port-kapat -> bastırma

```powershell
.\scripts\senaryo.ps1 port-kapat batman
```

Söyle: "Switch'in saha tarafı portunu kapattım. PLC ve kamera aynı anda erişilemez oldu. Normal bir izleme sistemi üç alarm üretirdi." Panelde tek bulgu: "Port kapalı: switch ...", PLC ve kamera "etkilenen". Söyle: "Üst cihaz ayakta ve SNMP'de ilgili arayüz kapalı, o yüzden kök neden port; ekip Saha Teknik. Cihaz arızası ya da hat arızası değil." Geri al: `port-ac batman`.

### Senaryo 3: servis-durdur -> host up, service down

```powershell
.\scripts\senaryo.ps1 servis-durdur karadeniz
```

Söyle: "PLC ayakta, ping cevap veriyor, ama 502 (Modbus) portu bağlantı kabul etmiyor." Teşhis `ServiceDown`, ekip SCADA/Uygulama. Söyle: "Bu, cihaz arızasından farklı: yanlışlıkla saha ekibini yollamıyoruz." Geri al: `servis-baslat karadeniz`. Sonunda `normal` ile temizle.

Yedek: bir şey beklendiği gibi çıkmazsa panelde "Olaylar" listesine ve `docker compose logs server` çıktısına bak; sakin kal, "bu bir laboratuvar, şunu kontrol ediyorum" de.

## 3. Veri akışı (dosya referanslarıyla)

1. Ölçüm: `src/SahaNet.Agent/Measurement/MeasurementWorker.cs` döngüyü yönetir. Problar `src/SahaNet.Agent/Probes/`: `PingProbe.cs` (ICMP, kayıp ve jitter), `TcpAndDnsProbes.cs`, `SnmpProbe.cs` (OID'ler), `TracerouteProbe.cs`. Keşif: `src/SahaNet.Agent/Discovery/` (ping taraması, ARP, SNMP ARP).
2. Tampon: `src/SahaNet.Agent/Buffering/SqliteSnapshotBuffer.cs`. Ölçüm önce diske yazılır ("önce kaydet, sonra gönder"); üst sınırı aşarsa en eski kayıtlar düşer.
3. Gönderim: `src/SahaNet.Agent/Upload/UploadWorker.cs`, `SnapshotUploader.cs` (yalnız 2xx'te siler, üstel geri çekilme), `MtlsHttpClientFactory.cs` (istemci sertifikası, CA sabitleme).
4. Kabul: `src/SahaNet.Server/Security/AgentCertificateValidator.cs` (sertifika zinciri, EKU), `src/SahaNet.Server/Api/AgentApi.cs` ve `Services/IngestService.cs` (CN = saha kimliği kontrolü, tekrar eleme, gecikmeli işaretleme).
5. Teşhis: `src/SahaNet.Core/Diagnostics/SiteDiagnoser.cs` (kök neden kuralları), `DeviceStateResolver.cs`, `LinkThresholds.cs`, `Playbook.cs` (ekip ve öneri).
6. Olay: `src/SahaNet.Server/Services/IncidentEngine.cs` (histerezis, tekilleştirme), `IncidentService.cs`, `SilenceMonitor.cs` (ajan susunca uç ping'i).
7. Doğrulama: `src/SahaNet.Core/Diagnostics/OutageClassifier.cs` (kapsama ve çoğunluk bulgusu).
8. Bildirim ve panel: `Services/AlertDispatcher.cs`, `Services/Alerts.cs` (SMTP/Telegram), `Hubs/LiveHub.cs` (SignalR), `Api/PanelApi.cs`, `panel/src/`.
9. Sertifikalar: `tools/SahaNet.CertGen/`. Demo ağı: `compose.yaml`, `deploy/docker/netnode/` (router/switch/cihaz davranışı), `scripts/senaryo.sh`.

## 4. Olası mülakat soruları

**1. Zabbix ya da PRTG varken neden bunu yazdın?**
Var olduklarını biliyorum ve gerçek bir ortamda önce onları değerlendiririm. Zabbix'te de bağımlılık (trigger dependency) mantığı var. Bu projede iki şeye odaklandım: kararsız hatlarda kök nedeni ve sorumlu ekibi otomatik söylemek, ve bağlantı yokken ölçümü saklayıp hat dönünce kesintinin nedenini geriye dönük doğrulamak. Aynı zamanda ağ, Windows/Linux servis ve güvenlik konularını uçtan uca öğrenmek için bir çalışma. Ürün iddiam yok.

**2. mTLS ile API anahtarı arasındaki fark ne, neden mTLS?**
API anahtarı bir paylaşılan sırdır; sızarsa herkes kullanır, döndürmek zordur. mTLS'te iki taraf da sertifikayla kimlik kanıtlar; özel anahtar makineden çıkmaz, her saha ayrı sertifika alır, tek bir sahayı iptal etmek mümkündür. Sunucu istemciyi, ajan da sunucuyu doğrular. Ek olarak sertifikanın CN'i saha kimliği olduğu için bir saha başkasının adına veri gönderemez (sunucu 403 döner).

**3. CA, CN ve EKU nedir?**
CA (sertifika otoritesi) sertifikaları imzalayan güvenilen kök. CN (Common Name) sertifikanın sahibinin adı; burada saha kimliği. EKU (Extended Key Usage) sertifikanın ne için kullanılabileceğini söyler: istemci kimlik doğrulama (1.3.6.1.5.5.7.3.2) ya da sunucu kimlik doğrulama (1.3.6.1.5.5.7.3.1). Sunucu istemci sertifikasında clientAuth EKU'sunu ister.

**4. CA sabitleme ne demek?**
Ajan sunucu sertifikasını işletim sisteminin güven deposuna değil, yalnız bizim kök CA'mıza göre doğrular (`X509ChainTrustMode.CustomRootTrust`). Araya giren biri başka bir CA'dan geçerli görünen sertifika gösterse bağlantı kurulmaz.

**5. SNMP v2c ile v3 farkı? Neden v2c?**
v2c community string'i düz metin gönderir, kimlik doğrulama ve şifreleme yoktur. v3 kullanıcı bazlı kimlik doğrulama (auth) ve şifreleme (priv) sağlar. Demoda v2c kullandım, salt okunur ve `public` olmayan bir community ile; bunu bilinen sınırlama olarak yazdım. Üretimde SNMPv3 authPriv kullanırdım; projede henüz yok.

**6. Hangi OID'leri kullanıyorsun?**
`sysName` 1.3.6.1.2.1.1.5, `ifOperStatus` 1.3.6.1.2.1.2.2.1.8 (arayüz çalışıyor mu), `ifAdminStatus` ...2.2.1.7 (yönetimsel kapalı mı, yani shutdown), `ifInOctets`/`ifOutOctets` (trafik hızı), `ipNetToMediaPhysAddress` 1.3.6.1.2.1.4.22.1.2 (ARP tablosu). Tam liste `SnmpProbe.cs` içinde. `ifOperStatus` kapalı ama `ifAdminStatus` açıksa kablo ya da karşı uç kaybı, ikisi de kapalıysa shutdown.

**7. ARP neden L3 geçmez, SNMP ARP tablosu bunu nasıl çözüyor?**
ARP yayın (broadcast) tabanlıdır ve router'da durur; ajan yalnız kendi L2 ağındaki MAC adreslerini görür. Ajan ile cihazlar farklı alt ağdaysa MAC'i yerel ARP'tan alamaz. Aradaki switch/router'ın ARP tablosunu SNMP ile (`ipNetToMediaPhysAddress`) okuyunca arkasındaki alt ağın IP-MAC eşleşmesini görürüm.

**8. ICMP ve bir cihaz neden ping'e cevap vermeyebilir?**
Güvenlik duvarı ya da cihaz yapılandırması ICMP echo'yu engelleyebilir; bu cihazın çöktüğü anlamına gelmez. O yüzden "cihaz yanıt veriyor" tanımım üçlü: ping yanıtı veya SNMP başarılı veya en az bir TCP portu açık. ICMP'yi engelleyen ama SNMP'ye cevap veren cihaz ayakta sayılır.

**9. Traceroute nasıl çalışıyor?**
TTL (Time To Live) her router'da bir azalır; sıfır olunca router "TTL aşıldı" ICMP mesajı döner ve kendi adresini ele verir. TTL 1, 2, 3... ile paket gönderip dönen adreslerden yolu çıkarırım. Projede TTL 1..MaxHops paralel gönderiliyor, hedefe ulaşılan ilk TTL'de kesiliyor (`TracerouteProbe.cs`). WAN `Ok`'tan bozuğa geçince hemen bir kez çalışır, sorunun hangi atlamada başladığına bakmak için.

**10. Jitter'ı nasıl tanımlıyorsun?**
Bir ölçümdeki ardışık yanıtların RTT farklarının mutlak değerlerinin ortalaması (`PingProbe.cs`). RFC 3550'deki üstel yumuşatmalı tanım değil, daha basit bir tanım. Eşikler hat türüne göre: fiber 30 ms, 4G 80 ms, uydu 200 ms.

**11. Saha router'ında NAT neden var?**
Gerçek sahalarda saha LAN'ı özel adres kullanır ve merkeze router üzerinden NAT'lı çıkar. Demoda router konteyneri WAN çıkışında MASQUERADE yapar. Sunucu ajanın uzak IP'sini router'ın WAN adresi olarak görür; ajan susunca merkez ping'i bu adrese atar ve "router ayakta mı" sorusunu bununla yanıtlar.

**12. Demoda hattı nasıl bozuyorsun? netem ve iptables?**
`tc netem` çekirdek düzeyinde gecikme, jitter ve kayıp ekler. Hat kopması ve (netem yoksa) kayıp `iptables` ile yapılır: DROP kuralı ya da `-m statistic` ile rastgele kayıp. Konteynerler host çekirdeğini paylaştığı için netem host çekirdeğinde olmalı; eski WSL çekirdeklerinde yok, betik bunu söyler ve gecikme senaryosunu atlar.

**13. Docker ağlarında neden `internal: true`'dan vazgeçtin?**
Docker 29'da internal bir ağdan çıkan paketler, router konteyneri yönlendirse bile düşürülüyor. Bunun yerine `com.docker.network.bridge.inhibit_ipv4: "true"` kullandım: host o ağlarda IP almıyor, saha dışarıya yalnız kendi router'ı üzerinden çıkabiliyor. Bu bir deneme yanılma sonucuydu, `docs/TASARIM.md` bölüm 12'de yazılı.

**14. Windows Service ile systemd farkı?**
İkisi de süreci arka planda yönetir, otomatik başlatır, çökünce yeniden başlatır. Windows'ta `AddWindowsService` ile SCM'ye cevap veririm; çökme sonrası yeniden başlatma `sc.exe failure` ile (5, 10, 30 sn), günlük Olay Günlüğü'ne (`SahaNetAgent`). Linux'ta `AddSystemd` ile `Type=notify`: servis hazır olunca systemd'ye haber verir; `Restart=always`, günlükler `journalctl`'de. Aynı kod tabanı, iki hosting entegrasyonu; kurulum betikleri ayrı (`deploy/windows`, `deploy/linux`).

**15. systemd unit'inde `CAP_NET_RAW` neden?**
Ham ICMP (ping, traceroute) için gerekir. Servisi root çalıştırmak yerine `sahanet` kullanıcısıyla ve yalnız bu yetkiyle (`AmbientCapabilities`, `CapabilityBoundingSet`) çalıştırıyorum, ayrıca `NoNewPrivileges`, `ProtectSystem=strict`, `ProtectHome`, `PrivateTmp`. Bilinen bir istisna: demo sunucu imajı root çalışıyor, çünkü root olmayan kullanıcıyla imajdaki ping desteği çalışmadı (Dockerfile'da yazıyor).

**16. Store-and-forward ve idempotency nasıl çalışıyor?**
Ajan her ölçümü önce SQLite'a yazar, ayrı bir döngü en eskiden başlayarak toplu gönderir ve yalnız 2xx yanıtında siler. Zaman aşımında aynı paket tekrar gidebilir; sunucu `(site, bootId, seq)` üçlüsünü benzersiz tuttuğu için tekrarı sessizce atlar. `bootId` ajan her başladığında değişir ve `seq` sıfırlanabilir; bu yüzden üçlü gerekir. Ayrıca bir ölçümün `receivedAt - measuredAt` farkı aralığın iki katından büyükse "gecikmeli" işaretlenir ve biriken ölçümler için canlı alarm üretilmez.

**17. Histerezis ve flapping nedir?**
Flapping bir alarmın sürekli açılıp kapanmasıdır. Bir bulgu art arda iki taze ölçümde görülürse olay açılır, art arda iki ölçümde görülmezse kapanır (`OpenAfter`, `ResolveAfter`). Tek kayıp paket alarm üretmez. Her anahtar `(site, kod, hedef)` için en fazla bir açık olay vardır; açılışta bir, kapanışta bir bildirim gider.

**18. Neden gerçek zamanlı "hat mı elektrik mi" ayrımı imkansız, geriye dönük doğrulama nasıl çalışıyor?**
Merkezin gördüğü tek şey ajandan veri gelmemesi; hat kopsa da elektrik gitse de aynı. Ayırt edecek bilgi sahada. Ajan kesinti boyunca ölçüp biriktirirse (elektrik gitmedikçe) hat dönünce kesinti penceresindeki ölçümler gelir. `OutageClassifier` kapsamayı hesaplar: beklenen ölçüm sayısına göre gelen oran 0.5'in altındaysa ajan çalışmıyordu, yani enerji ya da ajan kapalıydı. Yeterliyse çoğunluk bulgusuna bakar: yerel ağ sağlam, WAN yok ise hat; router yok ise saha router'ı. Sınırı: bir UPS'li ya da ajanı ayrı beslenen bir ortamda enerji kesintisi hat kesintisi gibi görünebilir.

**19. Saat dilimi ve Türkçe yerel ayar tuzakları?**
Türkçe Windows'ta `double.Parse("0.5")` hata verir, çünkü ondalık ayırıcı virgüldür; `"i".ToUpper()` ise noktalı "İ" verir. O yüzden tüm ayrıştırma ve sayı biçimlendirme `CultureInfo.InvariantCulture`, metin karşılaştırmaları `StringComparison.Ordinal`/`OrdinalIgnoreCase` ile yapılır. Zamanlar `DateTimeOffset` UTC saklanır, yalnız e-posta ve ekranda `Europe/Istanbul` gösterilir. Kodda `DateTime.Now` yok, `TimeProvider` enjekte edilir; testlerde sahte saat kullanılır. Windows `arp -a` çıktısının Türkçe başlıkları için ayrı test var.

**20. Daha çok saha olursa nasıl ölçeklenir?**
Şu an tek sunucu ve tek PostgreSQL. Sahalar bağımsız ve ajan push yaptığı için yatay ölçek kolay: sunucuyu birden fazla kopya yapıp yük dengeleyicinin arkasına koymak, ölçüm tablosunu zaman serisi için TimescaleDB ile bölümlemek (şu an 7 gün saklama var), kabulü bir ileti kuyruğuna (ör. RabbitMQ/Kafka) ayırıp analizi ayrı işçilerle yapmak. Sessizlik izleyici ve olay motoru şu an saha bazında kilitli tek örnek varsayıyor; çoklu kopyada bunun için lider seçimi ya da veritabanı kilidi gerekir. Bunu ölçmedim, tasarım düzeyinde bir cevap.

**21. Bir sonraki adım olarak ne eklerdin?**
SNMPv3, panelde kimlik doğrulama (kurumsal dizin ile), sertifika iptali (CRL) ve sertifika yenileme otomasyonu, eşiklerin sahada öğrenilmiş taban değerinden (baseline) hesaplanması, bakım penceresi (planlı kesintide alarm bastırma) ve ServiceNow benzeri bir arıza kayıt sistemine entegrasyon.

**22. Neden olay mantığı `SahaNet.Core` içinde ve G/Ç yok?**
Kök neden kuralları saf fonksiyon: girdi bir ölçüm, çıktı bir teşhis. Docker'a, veritabanına ya da saate bağlı olmadan hızlı test edilir (120 test). Ajan ve sunucu aynı sözleşmeleri paylaşır.

**23. Test stratejin nedir? mTLS'i gerçekten test ettin mi?**
Üç birim test katmanı (Core 120, Agent 52, Server 47) ve Docker demosuna karşı 15 E2E. Sunucu testlerinde mTLS gerçek Kestrel üzerinde denenir: geçerli sertifika, sertifikasız, yabancı CA, yanlış CN, panel ucunun ajan portunda kapalı olması. E2E testleri senaryo betiğini çalıştırıp API'den beklenen teşhisi ve Mailpit'ten tek e-posta olduğunu doğrular.

**24. Sertifika sızarsa ne olur?**
O sahanın sertifikasıyla yalnız o sahanın adına veri gönderilebilir, başka sahanın değil (CN kontrolü). Ama projede iptal listesi (CRL/OCSP) yok; kalan çözüm sertifikayı yenileyip CA'yı değiştirmek. Bunu açık bir eksik olarak söylüyorum.

**25. SNMP salt okunur ne demek, neden önemli?**
Community yalnız okuma yetkili; saldırgan community'yi ele geçirse bile cihaz yapılandırmasını değiştiremez. Yine de v2c düz metindir, ağ içinde dinleyen bir kişi community'yi görür; bu yüzden v3 öneriyorum.

## 5. Ön yazı için

**Kısa:**
"SahaNet adlı bir portföy projesi geliştirdim: kararsız saha hatlarında kesintinin kök nedenini (hat, switch, port, servis ya da enerji) otomatik bulup doğru ekibe bildiren, hem Windows servisi hem Linux systemd servisi olarak çalışan bir izleme sistemi. Kod ve Docker ile kurulan demo ortamı burada: https://github.com/Mertgdk/SahaNet"

**Uzun:**
"Ağ teknolojileri, Windows ve Linux konusundaki ilgimi somut bir projeyle gösterdim: SahaNet, uzak sahalardaki (uydu, 4G, kiralık hat) ağları izleyen ve bir kesintinin hattan mı, switch ya da porttan mı, servisten mi yoksa elektrikten mi kaynaklandığını otomatik bulan bir sistem. Sahadaki ajan aynı kodla Windows Service ve Linux systemd servisi olarak çalışıyor; ping, SNMP, ARP ve traceroute ile ölçüm yapıyor, merkeze karşılıklı sertifika doğrulamalı (mTLS) bağlanıyor ve bağlantı yokken ölçümleri biriktirerek kesintinin nedenini sonradan doğruluyor. Sistemi Docker ile router, switch ve cihazlardan oluşan üç sahalı bir laboratuvarda hat kesme, port kapatma ve servis durdurma senaryolarıyla test ettim. Kod ve kurulum adımları https://github.com/Mertgdk/SahaNet adresinde."

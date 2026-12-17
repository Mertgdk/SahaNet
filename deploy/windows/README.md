# SahaNet ajanı - Windows hizmeti

## 1. Derleme (geliştirme makinesinde)

```powershell
dotnet publish src/SahaNet.Agent -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/agent-win-x64
```

## 2. Hazırlık

- `demo/config/ankara-ofis.windows.json` dosyasını sahaya göre düzenleyin (`SiteId`, `Url`, `LinkType`).
- Sertifika üretin (`SahaNet.CertGen`) ve `<saha>.pfx` ile `ca.crt` dosyalarını bir klasöre koyun.
  Yapılandırmadaki yollar `C:\ProgramData\SahaNet\certs\` altını gösterir; `pfx` adı `SiteId` ile aynı olmalı.

## 3. Kurulum (yönetici PowerShell)

```powershell
.\deploy\windows\install-service.ps1 -PublishDir .\artifacts\agent-win-x64 `
    -ConfigFile .\demo\config\ankara-ofis.windows.json -CertDir C:\yol\sertifikalar
```

Betik dosyaları `C:\Program Files\SahaNet\Agent` altına kopyalar, yapılandırmayı
`C:\ProgramData\SahaNet\sahanet-agent.json` olarak koyar (varsa dokunmaz), hizmeti otomatik başlatmaya ayarlar,
çökerse yeniden başlatma kuralını ve Olay Günlüğü kaynağını (`SahaNetAgent`) ekler.

## 4. İzleme

```powershell
Get-Service SahaNetAgent
Get-EventLog -LogName Application -Source SahaNetAgent -Newest 20
```

Saha durumu değiştiğinde ve merkezle bağlantı koptuğunda/döndüğünde Olay Günlüğü'ne kayıt düşer.
Ölçümler `C:\ProgramData\SahaNet\buffer.db` içinde birikir; bağlantı gelince gönderilir.

## 5. Kaldırma

```powershell
.\deploy\windows\uninstall-service.ps1            # yapılandırma ve tampon kalır
.\deploy\windows\uninstall-service.ps1 -RemoveData
```

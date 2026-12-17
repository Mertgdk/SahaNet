# SahaNet ajanı - Linux (systemd)

## 1. Derleme

```bash
dotnet publish src/SahaNet.Agent -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o artifacts/agent-linux-x64
```

## 2. Kurulum

Yapılandırmadaki sertifika yolları `/etc/sahanet/certs/` altını göstermeli (ör. `/etc/sahanet/certs/batman.pfx`).

```bash
sudo deploy/linux/install.sh artifacts/agent-linux-x64 /yol/agent.json /yol/sertifikalar
```

Betik `sahanet` sistem kullanıcısını oluşturur, ajanı `/opt/sahanet-agent` altına, yapılandırmayı
`/etc/sahanet/agent.json` olarak (0640 root:sahanet) koyar ve servisi etkinleştirir.
Ölçüm tamponu için yapılandırmada `/var/lib/sahanet-agent/buffer.db` yolunu kullanın (`StateDirectory`).

## 3. İzleme

```bash
systemctl status sahanet-agent
journalctl -u sahanet-agent -f
```

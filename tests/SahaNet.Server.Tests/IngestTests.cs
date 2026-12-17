using System.Net;
using Microsoft.EntityFrameworkCore;
using SahaNet.Core.Contracts;
using SahaNet.Server.Data;
using SahaNet.Server.Services;
using static SahaNet.Server.Tests.TestData;

namespace SahaNet.Server.Tests;

public class IngestTests
{
    [Fact]
    public async Task Tekrar_gelen_olcum_sessizce_atlanir()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();
        var batch = TestData.Batch("batman", [Snap("batman", 1, now), Snap("batman", 2, now.AddSeconds(5)), Snap("batman", 3, now.AddSeconds(10))]);

        var first = await h.IngestAsync("batman", batch);
        var again = await h.IngestAsync("batman", batch);

        Assert.Equal((3, 0), (first.Accepted, first.Duplicates));
        Assert.Equal((0, 3), (again.Accepted, again.Duplicates));
        Assert.Equal(3, await h.QueryAsync(db => db.Snapshots.CountAsync()));
    }

    [Fact]
    public async Task Ayni_seq_farkli_bootId_ayri_olcumdur()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 1, now, boot: BootA));
        var result = await h.IngestAsync("batman", Snap("batman", 1, now.AddSeconds(5), boot: BootB));
        Assert.Equal(1, result.Accepted);
    }

    [Fact]
    public async Task Gecikmeli_olcum_IsLate_isaretlenir()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();
        // aralık 5 sn: 10 sn'den eski olan gecikmeli
        await h.IngestAsync("batman",
            Snap("batman", 1, now.AddMinutes(-10)),
            Snap("batman", 2, now.AddSeconds(-11)),
            Snap("batman", 3, now.AddSeconds(-9)),
            Snap("batman", 4, now));
        var late = await h.QueryAsync(db => db.Snapshots.AsNoTracking().OrderBy(s => s.Seq).Select(s => s.IsLate).ToListAsync());
        Assert.Equal([true, true, false, false], late);
    }

    [Fact]
    public async Task Eski_olcumler_alarm_uretmez_ama_saklanir()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();
        var old = Enumerable.Range(1, 6).Select(i => Snap("batman", i, now.AddMinutes(-30).AddSeconds(i * 5), Condition.WanDown)).ToArray();
        var result = await h.IngestAsync("batman", old);

        Assert.Equal(6, result.Accepted);
        Assert.Empty(await h.IncidentsAsync());
        Assert.Empty(h.DrainAlerts());
        Assert.Equal(6, await h.QueryAsync(db => db.Snapshots.CountAsync()));
    }

    [Fact]
    public async Task Sertifika_CN_ile_govde_uyusmazsa_reddedilir()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();

        var wrongBatch = await h.IngestAsync("batman", TestData.Batch("adiyaman", [Snap("adiyaman", 1, now)]));
        Assert.Equal(IngestStatus.Forbidden, wrongBatch.Status);

        var wrongSnapshot = await h.IngestAsync("batman", TestData.Batch("batman", [Snap("batman", 1, now), Snap("adiyaman", 2, now)]));
        Assert.Equal(IngestStatus.Forbidden, wrongSnapshot.Status);

        Assert.Equal(0, await h.QueryAsync(db => db.Snapshots.CountAsync()));
        Assert.Equal(1, await h.QueryAsync(db => db.Sites.CountAsync())); // adiyaman kaydedilmedi
    }

    [Fact]
    public async Task Saha_guncellenir_uzak_IP_uc_IP_olur()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();
        await h.IngestAsync("batman", TestData.Batch("batman", [Snap("batman", 1, now)]), IPAddress.Parse("172.30.0.101").MapToIPv6());

        var site = await h.QueryAsync(db => db.Sites.AsNoTracking().SingleAsync(s => s.Id == "batman"));
        Assert.Equal("172.30.0.101", site.EdgeIp);
        Assert.Equal("1.0.0", site.AgentVersion);
        Assert.Equal("Linux", site.AgentOs);
        Assert.Equal(now.UtcDateTime, site.LastSnapshotAt);
        Assert.NotNull(site.LastSeenAt);
    }

    [Fact]
    public async Task Yapilandirmadaki_EdgeIp_uzak_IPyi_ezer()
    {
        using var h = new Harness(o => o.Sites[0].EdgeIp = "203.0.113.7");
        // Harness yapılandırmadaki EdgeIp'yi sahaya yazar
        await h.IngestAsync("batman", TestData.Batch("batman", [Snap("batman", 1, h.Time.GetUtcNow())]), IPAddress.Parse("172.30.0.101"));
        var site = await h.QueryAsync(db => db.Sites.AsNoTracking().SingleAsync(s => s.Id == "batman"));
        Assert.Equal("203.0.113.7", site.EdgeIp);
    }

    [Fact]
    public async Task Bilinmeyen_saha_otomatik_kaydedilir()
    {
        using var h = new Harness();
        await h.IngestAsync("yeni-saha", TestData.Batch("yeni-saha", [Snap("yeni-saha", 1, h.Time.GetUtcNow(), link: LinkType.Satellite)]));
        var site = await h.QueryAsync(db => db.Sites.AsNoTracking().SingleAsync(s => s.Id == "yeni-saha"));
        Assert.Equal("yeni-saha", site.Name);
        Assert.Null(site.Lat);
        Assert.Equal(LinkType.Satellite, site.LinkType);
    }

    [Fact]
    public async Task Eski_paket_sahanin_son_durumunu_ezmez()
    {
        using var h = new Harness();
        var now = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 10, now));
        await h.IngestAsync("batman", Snap("batman", 1, now.AddMinutes(-20), Condition.WanDown));
        var site = await h.QueryAsync(db => db.Sites.AsNoTracking().SingleAsync(s => s.Id == "batman"));
        Assert.Equal(now.UtcDateTime, site.LastSnapshotAt);
        Assert.DoesNotContain("WanDown", site.LastDiagnosisJson);
    }

    [Fact]
    public async Task Esik_saha_yapilandirmasiyla_ezilebilir()
    {
        // Hücresel varsayılan gecikme eşiği 300 ms; saha 50 ms'e indirir
        using var h = new Harness(o => o.Sites[0].RttWarnMs = 50);
        Snapshot Slow(long seq) => Snap("batman", seq, h.Time.GetUtcNow()) with
        {
            Wan = [new PingResult("172.30.0.10", 4, 4, 120, 100, 140, 2)],
        };
        await h.IngestAsync("batman", Slow(1));
        await h.IngestAsync("batman", Slow(2));
        Assert.Equal(FindingCode.WanDegraded, Assert.Single(await h.IncidentsAsync()).Code);
    }

    [Fact]
    public async Task Keşif_tanimsiz_cihaz_icin_UnknownHost_acar_gorunmezse_kapatir()
    {
        using var h = new Harness();
        Snapshot WithDiscovery(long seq, params (string Ip, string? Known)[] hosts)
            => Snap("batman", seq, h.Time.GetUtcNow(), discovery: Discovery(h.Time.GetUtcNow(), hosts));

        await h.IngestAsync("batman", WithDiscovery(1, ("10.1.1.11", "plc"), ("10.1.1.99", null)));
        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(FindingCode.UnknownHost, incident.Code);
        Assert.Equal("10.1.1.99", incident.TargetId);
        Assert.Equal(Severity.Info, incident.Severity);
        Assert.Equal(AlertKind.Opened, Assert.Single(h.DrainAlerts()).Kind);

        // Aynı cihaz tekrar görülünce yeni olay ya da bildirim yok
        await h.IngestAsync("batman", WithDiscovery(2, ("10.1.1.11", "plc"), ("10.1.1.99", null)));
        Assert.Single(await h.IncidentsAsync());
        Assert.Empty(h.DrainAlerts());

        // Keşifte görünmezse kapanır
        await h.IngestAsync("batman", WithDiscovery(3, ("10.1.1.11", "plc")));
        Assert.NotNull(Assert.Single(await h.IncidentsAsync()).ResolvedAt);
        Assert.Equal(AlertKind.Resolved, Assert.Single(h.DrainAlerts()).Kind);

        var hosts = await h.QueryAsync(db => db.DiscoveredHosts.AsNoTracking().OrderBy(x => x.Ip).ToListAsync());
        Assert.Equal(2, hosts.Count);
    }
}

using SahaNet.Core.Contracts;
using SahaNet.Server.Services;
using static SahaNet.Server.Tests.TestData;

namespace SahaNet.Server.Tests;

public class SilenceMonitorTests
{
    private static async Task<Harness> SeenSiteAsync()
    {
        var h = new Harness(o => o.Incidents.FreshnessSeconds = 8);
        await h.IngestAsync("batman", Snap("batman", 1, h.Time.GetUtcNow()),
            Snap("batman", 2, h.Time.GetUtcNow()));
        return h;
    }

    [Fact]
    public async Task Esikten_once_olay_acilmaz()
    {
        using var h = await SeenSiteAsync();
        h.Time.Advance(TimeSpan.FromSeconds(15));
        await h.Silence.CheckOnceAsync();
        Assert.Empty(await h.IncidentsAsync());
        Assert.Empty(h.Prober.Probed);
    }

    [Fact]
    public async Task Uc_ayakta_ise_ajan_sorunu_olarak_acilir()
    {
        using var h = await SeenSiteAsync();
        h.Prober.Reachable = true;
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Silence.CheckOnceAsync();

        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(FindingCode.SiteSilent, incident.Code);
        Assert.Equal(Severity.Critical, incident.Severity);
        Assert.Equal("ag", incident.Team);
        Assert.Equal(SilenceMonitor.TitleEdgeUp, incident.Title);
        Assert.NotNull(incident.SilenceStartedAt);
        Assert.Equal(AlertKind.Opened, Assert.Single(h.DrainAlerts()).Kind);
    }

    [Fact]
    public async Task Uc_yanit_vermiyorsa_saha_erisilemiyor_ve_ayrinti_guncellenir()
    {
        using var h = await SeenSiteAsync();
        h.Prober.Reachable = false;
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Silence.CheckOnceAsync();

        var opened = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(SilenceMonitor.TitleEdgeDown, opened.Title);
        Assert.Contains("WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek.", opened.Detail);
        h.DrainAlerts();

        // Olay açıkken uç yeniden ölçülür; durum değişirse başlık ve ayrıntı güncellenir, ikinci bildirim gitmez
        h.Prober.Reachable = true;
        h.Time.Advance(TimeSpan.FromSeconds(5));
        await h.Silence.CheckOnceAsync();

        var updated = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(opened.Id, updated.Id);
        Assert.Equal(SilenceMonitor.TitleEdgeDown, updated.Title); // başlık açılıştaki teşhisi korur
        Assert.Contains("yeniden yanıt veriyor", updated.Detail);
        Assert.Empty(h.DrainAlerts());
        Assert.Equal(2, h.Prober.Probed.Count);
    }

    [Fact]
    public async Task Hic_baglanmamis_saha_Unknown_kalir()
    {
        using var h = new Harness();
        h.Time.Advance(TimeSpan.FromHours(3));
        await h.Silence.CheckOnceAsync();
        Assert.Empty(await h.IncidentsAsync());
        Assert.Empty(h.Prober.Probed);
    }

    [Fact]
    public async Task Sessiz_saha_panelde_Silent_gorunur()
    {
        using var h = await SeenSiteAsync();
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Silence.CheckOnceAsync();
        var summary = h.Notifier.Sites.Last();
        Assert.Equal(SiteHealth.Silent, summary.Health);
        Assert.Equal(SilenceMonitor.TitleEdgeDown, summary.Headline);
        Assert.Equal(1, summary.OpenIncidents);
    }
}

public class OutageResolutionTests
{
    // Hat dönerken kesintinin son saniyelerindeki taze WanDown ölçümleri ayrı bir "WAN kopuk" olayı açmamalı
    [Fact]
    public async Task Donus_anindaki_taze_kesinti_olcumleri_yeni_olay_acmaz()
    {
        using var h = new Harness(o => o.Incidents.FreshnessSeconds = 30);
        var t0 = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 1, t0));
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Silence.CheckOnceAsync();
        h.DrainAlerts();

        h.Time.Advance(TimeSpan.FromSeconds(30)); // t0+60
        var gap = Enumerable.Range(2, 9).Select(i => Snap("batman", i, t0.AddSeconds((i - 1) * 5), Condition.WanDown));
        var lastCut = new[] { Snap("batman", 11, t0.AddSeconds(52), Condition.WanDown), Snap("batman", 12, t0.AddSeconds(56), Condition.WanDown) };
        var recovered = Snap("batman", 13, t0.AddSeconds(60));
        await h.IngestAsync("batman", gap.Concat(lastCut).Append(recovered).ToArray());

        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(FindingCode.SiteSilent, incident.Code);
        Assert.Equal("WanOutage", incident.ConfirmedCause);
        Assert.Equal(AlertKind.Confirmed, Assert.Single(h.DrainAlerts()).Kind);
    }

    // Normal akış: ajan her 5 sn'de ölçer, sessizlik açılır, hat dönünce biriken ölçümler + taze ölçüm gelir
    [Fact]
    public async Task Hat_kesintisi_biriken_olcumlerle_WanOutage_olarak_dogrulanir()
    {
        using var h = new Harness(o => o.Incidents.FreshnessSeconds = 8);
        var t0 = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 1, t0));

        h.Time.Advance(TimeSpan.FromSeconds(30)); // t0+30: eşik (20 sn) aşıldı
        await h.Silence.CheckOnceAsync();
        var silent = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(FindingCode.SiteSilent, silent.Code);
        Assert.Equal(AlertKind.Opened, Assert.Single(h.DrainAlerts()).Kind);

        h.Time.Advance(TimeSpan.FromSeconds(30)); // t0+60: hat döndü
        var gap = Enumerable.Range(2, 10).Select(i => Snap("batman", i, t0.AddSeconds((i - 1) * 5), Condition.WanDown));
        var fresh = Snap("batman", 12, t0.AddSeconds(60));
        var result = await h.IngestAsync("batman", gap.Append(fresh).ToArray());
        Assert.Equal(11, result.Accepted);

        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.NotNull(incident.ResolvedAt);
        Assert.Equal("WanOutage", incident.ConfirmedCause);
        Assert.Equal("WAN hattı kesintisi (doğrulandı)", incident.ConfirmedTitle);
        Assert.True(incident.Coverage >= 0.8);

        var alert = Assert.Single(h.DrainAlerts());
        Assert.Equal(AlertKind.Confirmed, alert.Kind);
        Assert.Equal("[SahaNet] ÇÖZÜLDÜ | Batman Kuyu Sahası | Saha erişilemiyor | Kök neden: WAN hattı kesintisi (doğrulandı)", alert.Subject);
        Assert.Equal(["ag"], alert.Teams);
        Assert.Contains("Ağ ve Telekom Ekibi", alert.Body);

        var view = h.Notifier.Incidents.Last();
        Assert.Equal("WanOutage", view.ConfirmedCause);
        Assert.Equal(SiteHealth.Ok, h.Notifier.Sites.Last().Health);
    }

    [Fact]
    public async Task Enerji_kesintisi_ajan_yeniden_basladiysa_BootId_ile_dogrulanir()
    {
        using var h = new Harness(o => o.Incidents.FreshnessSeconds = 8);
        var t0 = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 1, t0));

        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Silence.CheckOnceAsync();
        h.DrainAlerts();

        // Sessizlik boyunca hiç ölçüm yok; enerji gelince ajan yeni BootId ile yalnız taze ölçüm gönderir
        h.Time.Advance(TimeSpan.FromSeconds(90));
        await h.IngestAsync("batman", Snap("batman", 1, h.Time.GetUtcNow(), boot: BootB));

        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.NotNull(incident.ResolvedAt);
        Assert.Equal("PowerOrAgentOutage", incident.ConfirmedCause);
        Assert.Equal(0, incident.Coverage);
        Assert.Contains("yeniden başlamış", incident.ConfirmedExplanation);

        var alert = Assert.Single(h.DrainAlerts());
        Assert.Contains("Kök neden: Saha enerji kesintisi ya da ajan kapalıydı", alert.Subject);
        Assert.Equal(["ag", "saha"], alert.Teams); // neden ekibi de bilgilendirilir
    }

    [Fact]
    public async Task Router_arizasi_SiteRouterOutage_olarak_dogrulanir()
    {
        using var h = new Harness(o => o.Incidents.FreshnessSeconds = 8);
        var t0 = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 1, t0));
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Silence.CheckOnceAsync();
        h.Time.Advance(TimeSpan.FromSeconds(30));
        var gap = Enumerable.Range(2, 10).Select(i => Snap("batman", i, t0.AddSeconds((i - 1) * 5), Condition.RouterDown));
        await h.IngestAsync("batman", gap.Append(Snap("batman", 12, t0.AddSeconds(60))).ToArray());
        Assert.Equal("SiteRouterOutage", Assert.Single(await h.IncidentsAsync()).ConfirmedCause);
    }

    [Fact]
    public async Task Yalniz_eski_paket_gelirse_sessizlik_kapanmaz()
    {
        using var h = new Harness(o => o.Incidents.FreshnessSeconds = 8);
        var t0 = h.Time.GetUtcNow();
        await h.IngestAsync("batman", Snap("batman", 1, t0));
        h.Time.Advance(TimeSpan.FromSeconds(60));
        await h.Silence.CheckOnceAsync();
        h.DrainAlerts();

        // Biriken ölçümlerin ilk partisi hâlâ eski; taze ölçüm gelene kadar olay açık kalır
        await h.IngestAsync("batman", Enumerable.Range(2, 5).Select(i => Snap("batman", i, t0.AddSeconds((i - 1) * 5), Condition.WanDown)).ToArray());
        Assert.Null(Assert.Single(await h.IncidentsAsync()).ResolvedAt);
        Assert.Empty(h.DrainAlerts());
    }
}

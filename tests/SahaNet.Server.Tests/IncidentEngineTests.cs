using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SahaNet.Core.Contracts;
using SahaNet.Server.Data;
using SahaNet.Server.Services;
using static SahaNet.Server.Tests.TestData;

namespace SahaNet.Server.Tests;

public class IncidentEngineTests
{
    private static Snapshot At(Harness h, long seq, Condition c) => Snap("batman", seq, h.Time.GetUtcNow(), c);

    private static async Task Step(Harness h, long seq, Condition c)
    {
        await h.IngestAsync("batman", At(h, seq, c));
        h.Time.Advance(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Tek_kayip_olay_acmaz_ikinci_ardisik_olcum_acar()
    {
        using var h = new Harness();
        await Step(h, 1, Condition.WanDown);
        Assert.Empty(await h.IncidentsAsync());
        Assert.Empty(h.DrainAlerts());

        await Step(h, 2, Condition.WanDown);
        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(FindingCode.WanDown, incident.Code);
        Assert.Equal(Severity.Critical, incident.Severity);
        Assert.Null(incident.ResolvedAt);
    }

    [Fact]
    public async Task Ardisik_olmayan_gorulme_sayilmaz()
    {
        using var h = new Harness();
        await Step(h, 1, Condition.WanDown);
        await Step(h, 2, Condition.Healthy);
        await Step(h, 3, Condition.WanDown);
        Assert.Empty(await h.IncidentsAsync());
    }

    [Fact]
    public async Task Ayni_ariza_tekrarlansa_tek_olay_ve_tek_bildirim()
    {
        using var h = new Harness();
        for (var i = 1; i <= 8; i++) await Step(h, i, Condition.WanDown);

        Assert.Single(await h.IncidentsAsync());
        var alerts = h.DrainAlerts();
        var alert = Assert.Single(alerts);
        Assert.Equal(AlertKind.Opened, alert.Kind);
    }

    [Fact]
    public async Task Kapanis_iki_saglam_olcumden_sonra_ve_tek_bildirimle_olur()
    {
        using var h = new Harness();
        await Step(h, 1, Condition.WanDown);
        await Step(h, 2, Condition.WanDown); // olay burada açılır (t = 5 sn)
        h.DrainAlerts();

        await Step(h, 3, Condition.Healthy);
        Assert.Null((await h.IncidentsAsync()).Single().ResolvedAt); // tek sağlam ölçüm yetmez
        h.Time.Advance(TimeSpan.FromSeconds(190));
        await Step(h, 4, Condition.Healthy);

        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.NotNull(incident.ResolvedAt);
        var alert = Assert.Single(h.DrainAlerts());
        Assert.Equal(AlertKind.Resolved, alert.Kind);
        Assert.Contains("(süre 3 dk 20 sn)", alert.Subject);
        for (var i = 5; i <= 8; i++) await Step(h, i, Condition.Healthy);
        Assert.Empty(h.DrainAlerts());
    }

    [Fact]
    public async Task Sunucu_yeniden_baslayinca_acik_olay_veritabanindan_yuklenir()
    {
        using var h = new Harness();
        await Step(h, 1, Condition.WanDown);
        await Step(h, 2, Condition.WanDown);
        h.DrainAlerts();

        // Yeni sayaçlarla (yeniden başlatma) aynı bulgu yeni olay açmaz, sağlam ölçümler olayı kapatır
        await using var scope = h.Service<IServiceScopeFactory>().CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<SahaNetDb>();
        var engine = new IncidentEngine(db, sp.GetRequiredService<IncidentService>(), new IncidentCounters(),
            sp.GetRequiredService<IOptions<ServerOptions>>());
        var site = await db.Sites.FindAsync("batman");

        await engine.ProcessAsync(site!, SahaNet.Core.Diagnostics.SiteDiagnoser.Diagnose(At(h, 3, Condition.WanDown)));
        Assert.Single(db.Incidents.Where(i => i.ResolvedAt == null));
        Assert.Empty(h.DrainAlerts());

        var healthy = SahaNet.Core.Diagnostics.SiteDiagnoser.Diagnose(At(h, 4, Condition.Healthy));
        await engine.ProcessAsync(site!, healthy);
        await engine.ProcessAsync(site!, healthy);
        Assert.Empty(db.Incidents.Where(i => i.ResolvedAt == null));
        Assert.Equal(AlertKind.Resolved, Assert.Single(h.DrainAlerts()).Kind);
    }

    [Fact]
    public async Task Servis_kesintisi_hedefi_cihaz_ve_port_olur()
    {
        using var h = new Harness();
        Snapshot ServiceDown(long seq)
        {
            var s = At(h, seq, Condition.Healthy);
            var plc = s.Devices[0] with { Tcp = [new TcpResult(502, false, null, "refused")] };
            return s with { Devices = [plc] };
        }
        await h.IngestAsync("batman", ServiceDown(1));
        await h.IngestAsync("batman", ServiceDown(2));
        var incident = Assert.Single(await h.IncidentsAsync());
        Assert.Equal(FindingCode.ServiceDown, incident.Code);
        Assert.Equal("plc:502", incident.TargetId);
        Assert.Equal("uygulama", incident.Team);
    }
}

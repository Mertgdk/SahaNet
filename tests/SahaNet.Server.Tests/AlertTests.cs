using Microsoft.EntityFrameworkCore;
using SahaNet.Core.Contracts;
using SahaNet.Server.Data;
using SahaNet.Server.Services;
using static SahaNet.Server.Tests.TestData;

namespace SahaNet.Server.Tests;

public class AlertTests
{
    private static IncidentEntity Incident(FindingCode code, Severity severity, string title, string team)
        => new()
        {
            Id = 7, SiteId = "batman", Code = code, Severity = severity, Title = title, Detail = "ayrıntı metni", Team = team,
            OpenedAt = Harness.Start.UtcDateTime, LastSeenAt = Harness.Start.UtcDateTime,
        };

    private static AlertComposer Composer(Harness h) => h.Service<AlertComposer>();

    [Fact]
    public void Konu_bicimleri_kritik_uyari_bilgi()
    {
        using var h = new Harness();
        var now = Harness.Start.UtcDateTime;
        Assert.Equal("[SahaNet] KRİTİK | Batman Kuyu Sahası | WAN hattı kopuk",
            Composer(h).Compose(AlertKind.Opened, Incident(FindingCode.WanDown, Severity.Critical, "WAN hattı kopuk", "ag"), "Batman Kuyu Sahası", now).Subject);
        Assert.Equal("[SahaNet] UYARI | Batman Kuyu Sahası | WAN hattı kalitesiz",
            Composer(h).Compose(AlertKind.Opened, Incident(FindingCode.WanDegraded, Severity.Warning, "WAN hattı kalitesiz", "ag"), "Batman Kuyu Sahası", now).Subject);
        Assert.StartsWith("[SahaNet] BİLGİ | ",
            Composer(h).Compose(AlertKind.Opened, Incident(FindingCode.UnknownHost, Severity.Info, "Tanımsız cihaz", "ag"), "X", now).Subject);
    }

    [Fact]
    public void Kapanis_konusu_sureyi_yazar()
    {
        using var h = new Harness();
        var inc = Incident(FindingCode.WanDown, Severity.Critical, "WAN hattı kopuk", "ag");
        inc.ResolvedAt = inc.OpenedAt.AddSeconds(200);
        var msg = Composer(h).Compose(AlertKind.Resolved, inc, "Batman Kuyu Sahası", inc.ResolvedAt.Value);
        Assert.Equal("[SahaNet] ÇÖZÜLDÜ | Batman Kuyu Sahası | WAN hattı kopuk (süre 3 dk 20 sn)", msg.Subject);
        Assert.Equal(["ag"], msg.Teams);
    }

    [Theory]
    [InlineData(20, "20 sn")]
    [InlineData(200, "3 dk 20 sn")]
    [InlineData(3725, "1 sa 2 dk")]
    public void Sure_bicimi(int seconds, string expected)
        => Assert.Equal(expected, AlertComposer.FormatDuration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Govde_ekip_aksiyon_Istanbul_saati_ve_panel_baglantisi_icerir()
    {
        using var h = new Harness();
        var body = Composer(h).Compose(AlertKind.Opened, Incident(FindingCode.WanDown, Severity.Critical, "WAN hattı kopuk", "ag"),
            "Batman Kuyu Sahası", Harness.Start.UtcDateTime).Body;
        Assert.Contains("Saha: Batman Kuyu Sahası (batman)", body);
        Assert.Contains("Ayrıntı: ayrıntı metni", body);
        Assert.Contains("Sorumlu ekip: Ağ ve Telekom Ekibi", body);
        Assert.Contains("Önerilen aksiyon: Hat sağlayıcısına", body);
        Assert.Contains("Zaman: 17.12.2026 13:00:00 (Europe/Istanbul)", body); // 10:00 UTC = 13:00 (+03:00)
        Assert.Contains("Panel: http://panel.test/#/saha/batman", body);
    }

    [Fact]
    public void Ekip_yonlendirme_yapilandirmadan_alicilari_secer()
    {
        var alerting = new AlertingOptions
        {
            Teams = new() { ["ag"] = ["a@x.test", "b@x.test"], ["saha"] = ["s@x.test", "A@x.test"] },
            Telegram = new() { ChatIds = new() { ["ag"] = "111, 222", ["sistem"] = "333" } },
        };
        Assert.Equal(["a@x.test", "b@x.test"], AlertRouting.Emails(alerting, ["ag"]));
        Assert.Equal(["a@x.test", "b@x.test", "s@x.test"], AlertRouting.Emails(alerting, ["ag", "saha"])); // tekrar eden adres bir kez
        Assert.Empty(AlertRouting.Emails(alerting, ["uygulama"]));
        Assert.Equal(["111", "222"], AlertRouting.ChatIds(alerting, ["ag"]));
        Assert.Equal(["111", "222", "333"], AlertRouting.ChatIds(alerting, ["ag", "sistem"]));
    }

    [Fact]
    public async Task Olay_acilisi_dogru_ekibe_yonlenir()
    {
        using var h = new Harness();
        for (var seq = 1; seq <= 2; seq++)
            await h.IngestAsync("batman", Snap("batman", seq, h.Time.GetUtcNow(), Condition.RouterDown));
        var alert = h.DrainAlerts().First(a => a.Subject.Contains("Saha router'ı"));
        Assert.Equal(["saha"], alert.Teams);
        Assert.Equal(["saha@x.test"], AlertRouting.Emails(h.Options.Alerting, alert.Teams));
    }

    [Fact]
    public async Task Smtp_hatasi_ana_akisi_bozmaz_alert_logda_basarisiz_yazilir()
    {
        using var h = new Harness(o =>
        {
            o.Alerting.Smtp = new SmtpOptions { Enabled = true, Host = "127.0.0.1", Port = 1, From = "sahanet@x.test" };
        });
        var message = new AlertMessage(5, AlertKind.Opened, ["ag"], "[SahaNet] KRİTİK | X | Y", "gövde");

        await h.Dispatcher.SendAsync(message, CancellationToken.None); // fırlatmamalı

        var logs = await h.QueryAsync(db => db.AlertLog.AsNoTracking().ToListAsync());
        var row = Assert.Single(logs);
        Assert.False(row.Success);
        Assert.Equal("smtp", row.Channel);
        Assert.Equal("ag@x.test", row.Recipient);
        Assert.Equal("opened", row.Kind);
        Assert.NotNull(row.Error);
    }
}

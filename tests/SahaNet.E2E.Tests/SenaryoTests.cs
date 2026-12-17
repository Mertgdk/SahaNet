using System.Text.Json.Nodes;

namespace SahaNet.E2E.Tests;

/// <summary>docs/TASARIM.md bölüm 12 senaryolarının uçtan uca doğrulaması (canlı Docker laboratuvarı).</summary>
public sealed class SenaryoTests : SiteScenarioTestBase
{
    [E2EFact]
    public async Task UcDockerSahasiBaslangictaSagliklidir()
    {
        foreach (var s in Lab.DockerSites)
            await Lab.WaitSiteReadyAsync(s, 120);
        var sites = await Lab.SitesAsync();
        foreach (var s in Lab.DockerSites)
        {
            var n = sites.First(x => x!["id"]!.GetValue<string>() == s)!;
            Assert.Equal("Ok", n.Str("health"));
            Assert.NotNull(n["lastSeenAt"]);
        }
    }

    [E2EFact]
    public Task HatKopar_SiteSilentAcilir_HatOnar_WanOutageIleKapanir() => RunAsync("batman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("hat-kopar", "batman");
        var silent = await WaitIncidentAsync("batman", baseId, i => OpenCode(i, "SiteSilent"), DetectSec, "SiteSilent açık");
        Assert.Equal("Saha erişilemiyor", silent.Str("title"));

        await ScenarioAsync("hat-onar", "batman");
        var resolved = await WaitResolvedAsync("batman", silent.Id(), RecoverSec, "SiteSilent kapandı");
        Assert.Equal("WanOutage", resolved.Str("confirmedCause"));

        await Lab.WaitSiteReadyAsync("batman");
        var all = await Lab.NewIncidentsAsync("batman", baseId);
        var others = all.Where(i => i.Str("code") != "SiteSilent" && i.Str("severity") != "Info").ToList();
        Assert.True(others.Count == 0, $"SiteSilent dışında olay açıldı (ör. WanDown): {Dump(others)}");

        var metrics = await Lab.MetricsAsync("batman", 15);
        var late = metrics.Count(m => m!["late"]?.GetValue<bool>() == true);
        Assert.True(late > 0, $"boşlukta late:true nokta yok. Metrikler: {metrics.ToJsonString()}");
    });

    [E2EFact]
    public Task HatKesintisi_PostaBirAcilisBirCozulduKokNedenliGider() => RunAsync("adiyaman", async () =>
    {
        const string siteName = "Adıyaman";
        await Lab.DeleteMailsAsync();
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("hat-kopar", "adiyaman");
        var silent = await WaitIncidentAsync("adiyaman", baseId, i => OpenCode(i, "SiteSilent"), DetectSec, "SiteSilent açık");
        await ScenarioAsync("hat-onar", "adiyaman");
        await WaitResolvedAsync("adiyaman", silent.Id(), RecoverSec, "SiteSilent kapandı");
        await Lab.WaitSiteReadyAsync("adiyaman");

        List<JsonNode> mine = [];
        await Lab.WaitUntilAsync(async () =>
        {
            mine = (await Lab.MailsAsync()).Where(m => (m.Str("Subject") ?? "").Contains(siteName) && !(m.Str("Subject") ?? "").Contains("Tanımsız cihaz")).ToList();
            return Probe.Of(mine.Any(m => m.Str("Subject")!.Contains("ÇÖZÜLDÜ")), Dump(mine));
        }, TimeSpan.FromSeconds(30), "ÇÖZÜLDÜ postası geldi");
        await Task.Delay(3000); // geç gelen fazladan posta olursa yakala
        mine = (await Lab.MailsAsync()).Where(m => (m.Str("Subject") ?? "").Contains(siteName) && !(m.Str("Subject") ?? "").Contains("Tanımsız cihaz")).ToList();

        var opened = mine.Where(m => !m.Str("Subject")!.Contains("ÇÖZÜLDÜ")).ToList();
        var closed = mine.Where(m => m.Str("Subject")!.Contains("ÇÖZÜLDÜ")).ToList();
        Assert.True(opened.Count == 1, $"tam 1 açılış postası beklenirdi: {Dump(mine)}");
        Assert.True(closed.Count == 1, $"tam 1 ÇÖZÜLDÜ postası beklenirdi: {Dump(mine)}");
        Assert.Contains("Saha erişilemiyor", opened[0].Str("Subject"));
        Assert.Contains("KRİTİK", opened[0].Str("Subject"));
        Assert.Contains("Kök neden", closed[0].Str("Subject"));
        Assert.Contains("WAN hattı kesintisi", closed[0].Str("Subject"));

        foreach (var m in new[] { opened[0], closed[0] })
        {
            var to = m["To"]!.AsArray().Select(t => t!["Address"]!.GetValue<string>()).ToList();
            Assert.Equal(["ag-ekibi@sahanet.lab"], to); // SiteSilent ve WanOutage sorumlusu: ag (bölüm 5 ve 8)
        }
        var body = await Lab.MailBodyAsync(closed[0].Str("ID")!);
        Assert.Contains("kök neden", body, StringComparison.OrdinalIgnoreCase); // gövdede "Doğrulanan kök neden: ..."
        Assert.Contains("WAN hattı kesintisi", body);
    });

    [E2EFact]
    public Task CihazKapat_DeviceDownPlc_SahaSessizDegil_CihazAcCozer() => RunAsync("adiyaman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("cihaz-kapat", "adiyaman");
        var inc = await WaitIncidentAsync("adiyaman", baseId, i => OpenCode(i, "DeviceDown"), DetectSec, "DeviceDown açık");
        Assert.Equal("plc", inc.Str("targetId"));
        var site = await Lab.SiteAsync("adiyaman");
        Assert.NotEqual("Silent", site.Str("health"));
        var all = await Lab.NewIncidentsAsync("adiyaman", baseId);
        Assert.DoesNotContain(all, i => i.Str("code") == "SiteSilent");

        await ScenarioAsync("cihaz-ac", "adiyaman");
        await WaitResolvedAsync("adiyaman", inc.Id(), RecoverSec, "DeviceDown kapandı");
    });

    [E2EFact]
    public Task ServisDurdur_ServiceDownPlc502() => RunAsync("karadeniz", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("servis-durdur", "karadeniz");
        var inc = await WaitIncidentAsync("karadeniz", baseId, i => OpenCode(i, "ServiceDown"), DetectSec, "ServiceDown açık");
        Assert.Equal("plc:502", inc.Str("targetId"));
        Assert.DoesNotContain(await Lab.NewIncidentsAsync("karadeniz", baseId), i => i.Str("code") == "DeviceDown");

        await ScenarioAsync("servis-baslat", "karadeniz");
        await WaitResolvedAsync("karadeniz", inc.Id(), RecoverSec, "ServiceDown kapandı");
    });

    [E2EFact]
    public Task PortKapat_TekInterfaceDown_PlcKameraEtkilenen() => RunAsync("batman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("port-kapat", "batman");
        var inc = await WaitIncidentAsync("batman", baseId, i => OpenCode(i, "InterfaceDown"), DetectSec, "InterfaceDown açık");
        Assert.Equal("switch", inc.Str("targetId"));
        Assert.Contains("plc", inc.Strings("affectedIds"));
        Assert.Contains("kamera", inc.Strings("affectedIds"));

        // Cihazların Affected olması ve hiçbir DeviceDown açılmaması için birkaç döngü bekle
        await Lab.WaitUntilAsync(async () =>
        {
            var site = await Lab.SiteAsync("batman");
            var devs = site["devices"]!.AsArray().Select(d => d!).ToList();
            string St(string id) => devs.First(d => d.Str("id") == id).Str("state")!;
            return Probe.Of(St("plc") == "Affected" && St("kamera") == "Affected", site["devices"]);
        }, TimeSpan.FromSeconds(30), "plc ve kamera Affected");

        var all = await Lab.NewIncidentsAsync("batman", baseId);
        Assert.True(all.Count(i => i.Str("code") == "InterfaceDown") == 1, $"tam bir InterfaceDown beklenirdi: {Dump(all)}");
        Assert.True(!all.Any(i => i.Str("code") == "DeviceDown" && (i.Str("targetId") is "plc" or "kamera")), $"plc/kamera için DeviceDown açılmamalıydı: {Dump(all)}");

        await ScenarioAsync("port-ac", "batman");
        await WaitResolvedAsync("batman", inc.Id(), RecoverSec, "InterfaceDown kapandı");
    });

    [E2EFact]
    public Task SwitchKapat_TekDeviceDownSwitch_IkiCihazEtkilenir() => RunAsync("karadeniz", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("switch-kapat", "karadeniz");
        var inc = await WaitIncidentAsync("karadeniz", baseId, i => OpenCode(i, "DeviceDown"), DetectSec, "DeviceDown(switch) açık");
        Assert.Equal("switch", inc.Str("targetId"));
        Assert.StartsWith("Switch arızası:", inc.Str("title"));
        Assert.Equal(2, inc.Strings("affectedIds").Count());

        var all = await Lab.NewIncidentsAsync("karadeniz", baseId);
        Assert.True(all.Count(i => i.Str("code") == "DeviceDown") == 1, $"tam bir DeviceDown beklenirdi: {Dump(all)}");

        await ScenarioAsync("switch-ac", "karadeniz");
        await WaitResolvedAsync("karadeniz", inc.Id(), RecoverSec, "DeviceDown(switch) kapandı");
    });

    [E2EFact]
    public Task DnsBozuk_DnsFailure() => RunAsync("adiyaman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("dns-bozuk", "adiyaman");
        var inc = await WaitIncidentAsync("adiyaman", baseId, i => OpenCode(i, "DnsFailure"), DetectSec, "DnsFailure açık");
        Assert.Equal("sistem", inc.Str("team"));
        await ScenarioAsync("dns-onar", "adiyaman");
        await WaitResolvedAsync("adiyaman", inc.Id(), RecoverSec, "DnsFailure kapandı");
    }, extraCleanup: async () =>
    {
        await Lab.ScenarioAsync("dns-onar", "adiyaman");
        foreach (var s in Lab.DockerSites) await Lab.WaitSiteReadyAsync(s);
    });

    [E2EFact]
    public Task BozukHat_WanDegradedKayip() => RunAsync("karadeniz", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("bozuk-hat", "karadeniz");
        var inc = await WaitIncidentAsync("karadeniz", baseId, i => OpenCode(i, "WanDegraded"), DetectSec, "WanDegraded açık");
        Assert.Contains("paket kaybı", inc.Str("detail"));
        await ScenarioAsync("normal", "karadeniz");
        await WaitResolvedAsync("karadeniz", inc.Id(), RecoverSec, "WanDegraded kapandı");
    });

    [E2EFact]
    public Task EnerjiKesVer_SiteSilent_PowerOrAgentOutage() => RunAsync("batman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("enerji-kes", "batman");
        var silent = await WaitIncidentAsync("batman", baseId, i => OpenCode(i, "SiteSilent"), DetectSec, "SiteSilent açık");
        await ScenarioAsync("enerji-ver", "batman");
        var resolved = await WaitResolvedAsync("batman", silent.Id(), 150, "SiteSilent kapandı");
        Assert.Equal("PowerOrAgentOutage", resolved.Str("confirmedCause"));
    });

    [E2EFact]
    public Task RouterKapatAc_SiteSilentDogrulanir() => RunAsync("adiyaman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("router-kapat", "adiyaman");
        var silent = await WaitIncidentAsync("adiyaman", baseId, i => OpenCode(i, "SiteSilent"), DetectSec, "SiteSilent açık");
        await ScenarioAsync("router-ac", "adiyaman");
        var resolved = await WaitResolvedAsync("adiyaman", silent.Id(), 150, "SiteSilent kapandı");
        var cause = resolved.Str("confirmedCause");
        Assert.True(cause is "SiteRouterOutage" or "PowerOrAgentOutage", $"beklenmeyen neden: {resolved.ToJsonString()}");
        // Asıl beklenen SiteRouterOutage; sapma raporda açıklanır
        Assert.True(cause == "SiteRouterOutage", $"gerçekleşen neden {cause} (SiteRouterOutage beklenirdi): {resolved.ToJsonString()}");
    });

    [E2EFact]
    public Task YabanciCihaz_UnknownHostAcilir_Kaldirilinca_Kapanir() => RunAsync("batman", async () =>
    {
        var baseId = await Lab.MaxIncidentIdAsync();
        await ScenarioAsync("yabanci-cihaz", "batman");
        var inc = await WaitIncidentAsync("batman", baseId,
            i => OpenCode(i, "UnknownHost") && ((i.Str("title") ?? "").Contains("10.1.0.77") || i.Str("targetId") == "10.1.0.77"),
            150, "UnknownHost 10.1.0.77 açık");
        Assert.Equal("Info", inc.Str("severity"));
        await ScenarioAsync("yabanci-kaldir", "batman");
        await WaitResolvedAsync("batman", inc.Id(), 150, "UnknownHost kapandı");
    }, extraCleanup: () => Lab.ScenarioAsync("yabanci-kaldir", "batman", allowFailure: true));
}

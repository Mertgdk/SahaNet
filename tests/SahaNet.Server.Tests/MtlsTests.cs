using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SahaNet.CertGen;
using SahaNet.Core;
using SahaNet.Server.Data;
using static SahaNet.Server.Tests.TestData;

namespace SahaNet.Server.Tests;

/// <summary>Gerçek Kestrel üzerinde mTLS ve uç ayrımı; sertifikalar CertGen kütüphanesiyle test içinde üretilir.</summary>
public sealed class MtlsFixture : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sahanet-mtls-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnection keeper = new("Data Source=:memory:");
    private WebApplication? app;

    public int PanelPort { get; } = FreePort();
    public int AgentPort { get; } = FreePort();
    public string CertDir => Path.Combine(root, "good");
    public string ForeignDir => Path.Combine(root, "foreign");

    public async Task InitializeAsync()
    {
        foreach (var dir in new[] { CertDir, ForeignDir })
        {
            var code = CertGenCli.Run(["init", "--out", dir, "--sites", "batman,adiyaman", "--server-dns", "localhost", "--server-ip", "127.0.0.1"],
                TextWriter.Null, TextWriter.Null, TimeProvider.System);
            Assert.Equal(0, code);
        }
        keeper.Open();

        app = ServerApp.Build([], b =>
        {
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SahaNet:PanelPort"] = PanelPort.ToString(),
                ["SahaNet:AgentPort"] = AgentPort.ToString(),
                ["SahaNet:Tls:ServerCertificate"] = Path.Combine(CertDir, "server.pfx"),
                ["SahaNet:Tls:CaCertificate"] = Path.Combine(CertDir, "ca.crt"),
                ["SahaNet:Sites:0:Id"] = "batman",
                ["SahaNet:Sites:0:Name"] = "Batman Kuyu Sahası",
                ["SahaNet:Sites:0:LinkType"] = "Cellular",
                ["SahaNet:Alerting:Smtp:Enabled"] = "false",
            });
            b.Services.RemoveAll<IDbProviderConfigurator>();
            b.Services.AddSingleton<IDbProviderConfigurator>(new SqliteProviderConfigurator(keeper));
            b.Logging.ClearProviders();
        });
        await app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (app is not null) await app.StopAsync();
        if (app is not null) await app.DisposeAsync();
        keeper.Dispose();
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    public HttpClient AgentClient(string certDir, string site)
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions =
            {
                ClientCertificates = [X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(certDir, site + ".pfx"), null)],
                RemoteCertificateValidationCallback = (_, _, _, _) => true, // sunucu doğrulaması bu testlerin konusu değil
            },
        };
        return new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{AgentPort}"), Timeout = TimeSpan.FromSeconds(15) };
    }

    public HttpClient NoCertClient()
    {
        var handler = new SocketsHttpHandler { SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true } };
        return new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{AgentPort}"), Timeout = TimeSpan.FromSeconds(15) };
    }

    public HttpClient PanelClient() => new() { BaseAddress = new Uri($"http://127.0.0.1:{PanelPort}"), Timeout = TimeSpan.FromSeconds(15) };

    public static StringContent Batch(string bodySite, string snapshotSite, long seq)
    {
        var batch = TestData.Batch(bodySite, [Snap(snapshotSite, seq, DateTimeOffset.UtcNow)]);
        return new StringContent(JsonSerializer.Serialize(batch, SahaNetJson.Options), System.Text.Encoding.UTF8, "application/json");
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

public class MtlsTests(MtlsFixture fx) : IClassFixture<MtlsFixture>
{
    private const string Path = "/api/agent/v1/snapshots";

    [Fact]
    public async Task Gecerli_sertifika_ile_paket_kabul_edilir()
    {
        using var client = fx.AgentClient(fx.CertDir, "batman");
        var response = await client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 1));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("accepted").GetInt32());
        Assert.Equal(0, body.GetProperty("duplicates").GetInt32());

        // Aynı paket yeniden gelirse tekrar sayılır
        var again = await (await client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 1))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, again.GetProperty("duplicates").GetInt32());
    }

    [Fact]
    public async Task Sertifikasiz_istemci_el_sikismada_reddedilir()
    {
        using var client = fx.NoCertClient();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 2)));
    }

    [Fact]
    public async Task Yabanci_CAdan_sertifika_reddedilir()
    {
        using var client = fx.AgentClient(fx.ForeignDir, "batman");
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 3)));
    }

    [Fact]
    public async Task Sunucu_sertifikasi_istemci_olarak_kullanilamaz_EKU()
    {
        var handler = new SocketsHttpHandler
        {
            SslOptions =
            {
                ClientCertificates = [X509CertificateLoader.LoadPkcs12FromFile(System.IO.Path.Combine(fx.CertDir, "server.pfx"), null)],
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            },
        };
        using var client = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{fx.AgentPort}"), Timeout = TimeSpan.FromSeconds(15) };
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 4)));
    }

    [Fact]
    public async Task Baska_sahanin_adina_veri_gonderilemez_403()
    {
        using var client = fx.AgentClient(fx.CertDir, "adiyaman");
        var response = await client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 5));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Agent_portunda_panel_ve_diger_yollar_404()
    {
        using var client = fx.AgentClient(fx.CertDir, "batman");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/sites")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/hubs/live/negotiate")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path)).StatusCode); // yalnız POST
    }

    [Fact]
    public async Task Panel_portunda_ajan_ucu_404()
    {
        using var client = fx.PanelClient();
        var post = await client.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 6));
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/agent/v1/baska")).StatusCode);
    }

    [Fact]
    public async Task Panel_portu_API_ve_saglik_calisir()
    {
        using var client = fx.PanelClient();
        var health = await client.GetFromJsonAsync<JsonElement>("/api/health");
        Assert.Equal("ok", health.GetProperty("status").GetString());

        using var agent = fx.AgentClient(fx.CertDir, "batman");
        Assert.Equal(HttpStatusCode.OK, (await agent.PostAsync(Path, MtlsFixture.Batch("batman", "batman", 7))).StatusCode);

        var sites = await client.GetFromJsonAsync<JsonElement>("/api/sites");
        var batman = sites.EnumerateArray().Single(s => s.GetProperty("id").GetString() == "batman");
        Assert.Equal("Cellular", batman.GetProperty("linkType").GetString());
        Assert.Equal("Ok", batman.GetProperty("health").GetString());
        Assert.Equal("Batman Kuyu Sahası", batman.GetProperty("name").GetString());

        var detail = await client.GetFromJsonAsync<JsonElement>("/api/sites/batman");
        Assert.Equal("Up", detail.GetProperty("devices")[0].GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/sites/yok")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/bilinmeyen")).StatusCode);

        var metrics = await client.GetFromJsonAsync<JsonElement>("/api/sites/batman/metrics?minutes=60");
        Assert.True(metrics.GetArrayLength() >= 1);
        var incidents = await client.GetFromJsonAsync<JsonElement>("/api/incidents?status=open");
        Assert.Equal(JsonValueKind.Array, incidents.ValueKind);
    }
}

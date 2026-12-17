using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using SahaNet.Core;
using SahaNet.Core.Contracts;

namespace SahaNet.E2E.Tests;

/// <summary>Ajan portu (8443) mTLS davranışı; sunucuya yalnız ca.crt kökü ile güvenilir.</summary>
public sealed class MtlsE2ETests
{
    private const string Url = "https://localhost:8443";

    private static HttpClient CreateClient(string? pfx)
    {
        var certs = Path.Combine(Lab.RepoRoot, "demo", "certs");
        var ca = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(certs, "ca.crt"));
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, errors) =>
            {
                // Ad uyumsuzluğu vb. hatalar kalırsa reddet; yalnız zincir CA köküne karşı doğrulanır
                if ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None || cert is null) return false;
                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(ca);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                return chain.Build(cert);
            },
        };
        if (pfx is not null)
        {
            handler.ClientCertificateOptions = ClientCertificateOption.Manual;
            handler.ClientCertificates.Add(X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(certs, pfx), ""));
        }
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
    }

    private static SnapshotBatch BatchFor(string siteId)
    {
        var boot = Guid.NewGuid();
        var ping = new PingResult("10.0.0.1", 4, 4, 1, 1, 1, 0);
        var snap = new Snapshot(siteId, boot, 1, DateTimeOffset.UtcNow, 5, LinkType.Fiber, ping, [ping], [], [],
            new UploadStatus(0, null, null), null, null);
        return new SnapshotBatch(siteId, new AgentInfo("e2e", "test", "e2e", boot, DateTimeOffset.UtcNow), [snap]);
    }

    private const string SnapshotsPath = "/api/agent/v1/snapshots";

    [E2EFact]
    public async Task IstemciSertifikasiOlmadanSnapshotGonderimiBasarisizOlur()
    {
        using var http = CreateClient(null);
        // TLS 1.3'te sertifikasız bağlantı kimi zaman el sıkışma sonrası düşer: ya istisna ya 2xx dışı yanıt
        try
        {
            using var resp = await http.PostAsJsonAsync(Url + SnapshotsPath, BatchFor("batman"), SahaNetJson.Options);
            Assert.False(resp.IsSuccessStatusCode, $"sertifikasız istek kabul edildi: {(int)resp.StatusCode}");
        }
        catch (HttpRequestException) { /* beklenen: bağlantı reddedildi */ }
    }

    [E2EFact]
    public async Task BaskaSahaninSertifikasiylaGovdeSiteIdUyusmazsa403()
    {
        using var http = CreateClient("batman.pfx");
        using var resp = await http.PostAsJsonAsync(Url + SnapshotsPath, BatchFor("adiyaman"), SahaNetJson.Options);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [E2EFact]
    public async Task PanelUclariAjanPortundaYok404()
    {
        using var http = CreateClient("batman.pfx");
        using var resp = await http.GetAsync(Url + "/api/sites");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}

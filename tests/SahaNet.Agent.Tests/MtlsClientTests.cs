using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using SahaNet.Agent.Upload;

namespace SahaNet.Agent.Tests;

/// <summary>Gerçek TLS (SslStream) üzerinde: istemci sertifikası sunulur, sunucu yalnız verilen CA'ya göre doğrulanır.</summary>
public sealed class MtlsClientTests : IDisposable
{
    private readonly string _dir = TestData.TempDir();

    private sealed record Pki(X509Certificate2 Ca, string CaPath);

    private Pki NewCa(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        var ca = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var withKey = X509CertificateLoader.LoadPkcs12(ca.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
        var path = Path.Combine(_dir, name + ".crt");
        File.WriteAllText(path, ca.ExportCertificatePem());
        return new Pki(withKey, path);
    }

    private static byte[] Issue(Pki ca, string cn, string eku, string? sanIp)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(eku)], false));
        if (sanIp is not null)
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Parse(sanIp));
            req.CertificateExtensions.Add(san.Build());
        }
        var serial = RandomNumberGenerator.GetBytes(8);
        using var cert = req.Create(ca.Ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), serial);
        using var withKey = cert.CopyWithPrivateKey(key);
        return withKey.Export(X509ContentType.Pfx);
    }

    private static async Task<(int Port, Task<string?> ClientSubject, CancellationTokenSource Stop)> StartServer(byte[] serverPfx)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var stop = new CancellationTokenSource();
        var subject = new TaskCompletionSource<string?>();
        _ = Task.Run(async () =>
        {
            try
            {
                using var serverCert = X509CertificateLoader.LoadPkcs12(serverPfx, null);
                using var tcp = await listener.AcceptTcpClientAsync(stop.Token);
                using var ssl = new SslStream(tcp.GetStream(), false);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCert,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                }, stop.Token);
                subject.TrySetResult(ssl.RemoteCertificate?.Subject);
                var buf = new byte[4096];
                var read = 0;
                while (!Encoding.ASCII.GetString(buf, 0, read).Contains("\r\n\r\n"))
                    read += await ssl.ReadAsync(buf.AsMemory(read), stop.Token);
                await ssl.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(), stop.Token);
                await ssl.FlushAsync(stop.Token);
            }
            catch (Exception) { subject.TrySetResult(null); }
            finally { listener.Stop(); }
        });
        await Task.Yield();
        return (((IPEndPoint)listener.LocalEndpoint).Port, subject.Task, stop);
    }

    private ServerOptions ClientOptions(Pki trustedCa, int port, Pki clientCa)
    {
        var pfxPath = Path.Combine(_dir, "istemci.pfx");
        File.WriteAllBytes(pfxPath, Issue(clientCa, "test-saha", "1.3.6.1.5.5.7.3.2", null));
        return new ServerOptions
        {
            Url = $"https://127.0.0.1:{port}",
            ClientCertificate = pfxPath,
            CaCertificate = trustedCa.CaPath,
            TimeoutSeconds = 5,
        };
    }

    [Fact]
    public async Task Presents_client_certificate_and_trusts_server_signed_by_the_ca()
    {
        var ca = NewCa("sahanet-test-ca");
        var (port, clientSubject, stop) = await StartServer(Issue(ca, "server", "1.3.6.1.5.5.7.3.1", "127.0.0.1"));
        using var http = MtlsHttpClientFactory.Create(ClientOptions(ca, port, ca));
        using var response = await http.PostAsync($"https://127.0.0.1:{port}/x", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("CN=test-saha", await clientSubject);
        stop.Cancel();
    }

    [Fact]
    public async Task Rejects_server_certificate_from_another_ca()
    {
        var trusted = NewCa("guvenilen-ca");
        var other = NewCa("yabanci-ca");
        var (port, _, stop) = await StartServer(Issue(other, "server", "1.3.6.1.5.5.7.3.1", "127.0.0.1"));
        using var http = MtlsHttpClientFactory.Create(ClientOptions(trusted, port, trusted));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync($"https://127.0.0.1:{port}/x", new StringContent("{}")));
        Assert.Equal(HttpRequestError.SecureConnectionError, ex.HttpRequestError);
        stop.Cancel();
    }

    [Fact]
    public async Task Rejects_name_mismatch_even_with_the_right_ca()
    {
        var ca = NewCa("sahanet-test-ca");
        var (port, _, stop) = await StartServer(Issue(ca, "server", "1.3.6.1.5.5.7.3.1", "10.9.9.9"));
        using var http = MtlsHttpClientFactory.Create(ClientOptions(ca, port, ca));
        await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync($"https://127.0.0.1:{port}/x", new StringContent("{}")));
        stop.Cancel();
    }

    [Fact]
    public void Missing_pfx_gives_clear_certificate_error()
    {
        var ca = NewCa("c");
        var o = new ServerOptions { Url = "https://x", ClientCertificate = Path.Combine(_dir, "yok.pfx"), CaCertificate = ca.CaPath };
        var ex = Assert.Throws<CertificateLoadException>(() => MtlsHttpClientFactory.Create(o));
        Assert.Contains("İstemci sertifikası yüklenemedi", ex.Message);
    }

    public void Dispose() => TestData.Cleanup(_dir);
}

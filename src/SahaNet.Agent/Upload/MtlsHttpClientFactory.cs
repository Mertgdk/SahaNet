using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace SahaNet.Agent.Upload;

/// <summary>
/// Sunucuya karşılıklı TLS ile bağlanan HttpClient üretir. Sunucu sertifikası yalnız yapılandırılan CA'ya göre
/// doğrulanır (işletim sistemi güven deposu kullanılmaz); ad uyuşmazlığı reddedilir.
/// </summary>
public static class MtlsHttpClientFactory
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    public static HttpClient Create(ServerOptions server)
    {
        X509Certificate2 clientCert;
        X509Certificate2 ca;
        try
        {
            // Windows'ta SChannel geçici (ephemeral) anahtarla istemci kimliği sunamaz; varsayılan anahtar deposu gerekir.
            var flags = OperatingSystem.IsWindows() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
            clientCert = X509CertificateLoader.LoadPkcs12FromFile(server.ClientCertificate, server.ClientCertificatePassword, flags);
            if (!clientCert.HasPrivateKey) throw new CertificateLoadException("PFX dosyasında özel anahtar yok.");
        }
        catch (Exception ex) when (ex is not CertificateLoadException)
        {
            throw new CertificateLoadException($"İstemci sertifikası yüklenemedi ({server.ClientCertificate}): {ex.Message}", ex);
        }
        try
        {
            ca = LoadCa(server.CaCertificate);
        }
        catch (Exception ex)
        {
            throw new CertificateLoadException($"CA sertifikası yüklenemedi ({server.CaCertificate}): {ex.Message}", ex);
        }

        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = [clientCert],
                RemoteCertificateValidationCallback = (_, cert, _, errors) => ValidateServer(cert, errors, ca),
            },
        };
        return new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(server.TimeoutSeconds) };
    }

    public static X509Certificate2 LoadCa(string path)
    {
        var text = File.ReadAllText(path);
        return text.Contains("-----BEGIN", StringComparison.Ordinal)
            ? X509Certificate2.CreateFromPem(text)
            : X509CertificateLoader.LoadCertificateFromFile(path);
    }

    internal static bool ValidateServer(X509Certificate? cert, SslPolicyErrors errors, X509Certificate2 ca)
    {
        if (cert is null) return false;
        if ((errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) != 0) return false;

        using var leaf = X509CertificateLoader.LoadCertificate(cert.GetRawCertData());
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new System.Security.Cryptography.Oid(ServerAuthOid));
        return chain.Build(leaf);
    }
}

public sealed class CertificateLoadException(string message, Exception? inner = null) : Exception(message, inner);

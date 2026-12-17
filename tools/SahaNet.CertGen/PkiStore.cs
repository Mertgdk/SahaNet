using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SahaNet.CertGen;

/// <summary>Sertifika dosyalarını bir klasörde üretir ve okur (ca.crt, ca.key, server.*, &lt;saha&gt;.*).</summary>
public sealed class PkiStore(string directory, TimeProvider time)
{
    public string Directory { get; } = directory;

    public string CaCertPath => Path.Combine(Directory, "ca.crt");
    public string CaKeyPath => Path.Combine(Directory, "ca.key");

    /// <summary>CA yoksa üretir, varsa aynen yükler (asla ezmez). İkinci değer: CA bu çağrıda mı üretildi.</summary>
    public (X509Certificate2 Ca, bool Created) EnsureCa()
    {
        System.IO.Directory.CreateDirectory(Directory);
        var hasCert = File.Exists(CaCertPath);
        var hasKey = File.Exists(CaKeyPath);
        if (hasCert && hasKey) return (LoadCa(), false);
        if (hasCert || hasKey)
            throw new InvalidOperationException(
                "ca.crt ve ca.key dosyalarından yalnız biri var; mevcut CA ezilmez. Eksik dosyayı geri yükleyin ya da ikisini de elle silin.");

        var ca = CertificateFactory.CreateCa(time);
        WriteCertPem(CaCertPath, ca);
        WriteKeyPem(CaKeyPath, ca);
        return (ca, true);
    }

    public X509Certificate2 LoadCa()
    {
        if (!File.Exists(CaCertPath) || !File.Exists(CaKeyPath))
            throw new InvalidOperationException($"CA bulunamadı ({Directory}); önce 'init' komutunu çalıştırın.");
        return X509Certificate2.CreateFromPemFile(CaCertPath, CaKeyPath);
    }

    /// <summary>Sunucu sertifikasını üretir ve server.crt/key/pfx olarak yazar.</summary>
    public void WriteServer(X509Certificate2 ca, IEnumerable<string> dnsNames, IEnumerable<IPAddress> ips)
    {
        using var cert = CertificateFactory.IssueServer(ca, "SahaNet Server", dnsNames, ips, time);
        WriteSet("server", cert);
    }

    /// <summary>Bir saha için istemci sertifikasını (CN = saha kimliği) üretir ve yazar.</summary>
    public void WriteSite(X509Certificate2 ca, string siteId)
    {
        ValidateSiteId(siteId);
        using var cert = CertificateFactory.IssueClient(ca, siteId, time);
        WriteSet(siteId, cert);
    }

    public bool Exists(string name) => File.Exists(Path.Combine(Directory, name + ".pfx"));

    public static void ValidateSiteId(string siteId)
    {
        if (string.IsNullOrWhiteSpace(siteId) || siteId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            throw new ArgumentException($"Geçersiz saha kimliği '{siteId}': yalnız harf, rakam, '-', '_' ve '.' kullanılabilir.");
    }

    private void WriteSet(string name, X509Certificate2 cert)
    {
        WriteCertPem(Path.Combine(Directory, name + ".crt"), cert);
        WriteKeyPem(Path.Combine(Directory, name + ".key"), cert);
        var pfx = Path.Combine(Directory, name + ".pfx");
        File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx)); // parolasız (demo)
        RestrictToOwner(pfx);
    }

    private static void WriteCertPem(string path, X509Certificate2 cert)
        => File.WriteAllText(path, cert.ExportCertificatePem() + "\n");

    private static void WriteKeyPem(string path, X509Certificate2 cert)
    {
        using var key = cert.GetECDsaPrivateKey() ?? throw new InvalidOperationException("Sertifikada özel anahtar yok.");
        File.WriteAllText(path, key.ExportPkcs8PrivateKeyPem() + "\n"); // PKCS#8
        RestrictToOwner(path);
    }

    private static void RestrictToOwner(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

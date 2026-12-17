using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SahaNet.CertGen;

/// <summary>Demo PKI için sertifika üretimi: ECDSA P-256 / SHA-256, CA 5 yıl, uç sertifikalar 1 yıl.</summary>
public static class CertificateFactory
{
    public const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    public const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    private static readonly TimeSpan BackDate = TimeSpan.FromMinutes(5);

    /// <summary>Kendinden imzalı kök CA üretir (özel anahtarıyla birlikte).</summary>
    public static X509Certificate2 CreateCa(TimeProvider time, string commonName = "SahaNet Demo CA")
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={commonName}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var notBefore = time.GetUtcNow() - BackDate;
        using var selfSigned = request.CreateSelfSigned(notBefore, notBefore.AddYears(5));
        return Reimport(selfSigned);
    }

    /// <summary>Sunucu sertifikası: DNS ve IP SAN'ları, serverAuth EKU.</summary>
    public static X509Certificate2 IssueServer(X509Certificate2 ca, string commonName,
        IEnumerable<string> dnsNames, IEnumerable<IPAddress> ipAddresses, TimeProvider time)
    {
        var san = new SubjectAlternativeNameBuilder();
        foreach (var dns in dnsNames) san.AddDnsName(dns);
        foreach (var ip in ipAddresses) san.AddIpAddress(ip);
        return Issue(ca, commonName, ServerAuthOid, san, time);
    }

    /// <summary>İstemci sertifikası: CN = saha kimliği, clientAuth EKU.</summary>
    public static X509Certificate2 IssueClient(X509Certificate2 ca, string siteId, TimeProvider time)
        => Issue(ca, siteId, ClientAuthOid, null, time);

    private static X509Certificate2 Issue(X509Certificate2 ca, string commonName, string ekuOid,
        SubjectAlternativeNameBuilder? san, TimeProvider time)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={commonName}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid(ekuOid)], false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
        if (san is not null) request.CertificateExtensions.Add(san.Build());

        var notBefore = time.GetUtcNow() - BackDate;
        var serial = new byte[16];
        RandomNumberGenerator.Fill(serial);
        serial[0] &= 0x7F; // pozitif sayı
        serial[0] |= 0x01; // sıfır olamaz

        using var signed = request.Create(ca, notBefore, notBefore.AddYears(1), serial);
        using var withKey = signed.CopyWithPrivateKey(key);
        return Reimport(withKey);
    }

    // Anahtarı dışa aktarılabilir bir PFX üzerinden yeniden yükler; böylece her platformda ExportPkcs8/PFX çalışır
    private static X509Certificate2 Reimport(X509Certificate2 cert)
        => X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
}

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SahaNet.Server.Security;

/// <summary>
/// İstemci sertifikasını yalnız kendi kök CA'mıza göre doğrular: CustomRootTrust, clientAuth EKU,
/// iptal denetimi yok (CRL/OCSP kapsam dışı, bölüm 11).
/// </summary>
public sealed class AgentCertificateValidator(X509Certificate2 ca)
{
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    public bool Validate(X509Certificate2 certificate)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ClientAuthOid));
        return chain.Build(certificate);
    }
}

using System.Security.Cryptography.X509Certificates;
using SahaNet.CertGen;

namespace SahaNet.Server.Tests;

public sealed class CertGenTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "sahanet-certgen-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(dir, true); } catch (IOException) { } }

    private int Run(params string[] args) => CertGenCli.Run(args, TextWriter.Null, TextWriter.Null, TimeProvider.System);

    [Fact]
    public void Init_beklenen_dosyalari_ve_uzantilari_uretir()
    {
        Assert.Equal(0, Run("init", "--out", dir, "--sites", "batman", "--server-dns", "merkez.sahanet.lab,localhost", "--server-ip", "172.30.0.10,127.0.0.1"));
        foreach (var f in new[] { "ca.crt", "ca.key", "server.crt", "server.key", "server.pfx", "batman.crt", "batman.key", "batman.pfx" })
            Assert.True(File.Exists(Path.Combine(dir, f)), f);

        var ca = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(dir, "ca.crt"));
        Assert.True(ca.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
        Assert.True(ca.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages.HasFlag(X509KeyUsageFlags.KeyCertSign));
        Assert.InRange((ca.NotAfter - ca.NotBefore).TotalDays, 365 * 5 - 1, 365 * 5 + 2);

        var client = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(dir, "batman.pfx"), null);
        Assert.Equal("batman", client.GetNameInfo(X509NameType.SimpleName, false));
        Assert.Contains(CertificateFactory.ClientAuthOid, EkuOf(client));
        Assert.True(client.HasPrivateKey);
        Assert.Contains("PRIVATE KEY", File.ReadAllText(Path.Combine(dir, "batman.key")));

        var server = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(dir, "server.pfx"), null);
        Assert.Contains(CertificateFactory.ServerAuthOid, EkuOf(server));
        var san = server.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("merkez.sahanet.lab", san.EnumerateDnsNames());
        Assert.Contains(san.EnumerateIPAddresses(), ip => ip.ToString() == "172.30.0.10");
    }

    [Fact]
    public void Mevcut_CA_asla_ezilmez_force_yalniz_uc_sertifikalari_yeniler()
    {
        Run("init", "--out", dir, "--sites", "batman");
        var caBefore = File.ReadAllText(Path.Combine(dir, "ca.crt"));
        var leafBefore = File.ReadAllText(Path.Combine(dir, "batman.crt"));

        Run("init", "--out", dir, "--sites", "batman");
        Assert.Equal(leafBefore, File.ReadAllText(Path.Combine(dir, "batman.crt")));

        Run("init", "--out", dir, "--sites", "batman", "--force");
        Assert.Equal(caBefore, File.ReadAllText(Path.Combine(dir, "ca.crt")));
        Assert.NotEqual(leafBefore, File.ReadAllText(Path.Combine(dir, "batman.crt")));
    }

    [Fact]
    public void Issue_mevcut_CA_ile_sertifika_uretir_CA_yoksa_hata_kodu_doner()
    {
        Assert.NotEqual(0, Run("issue", "--out", dir, "--site", "x"));
        Run("init", "--out", dir);
        Assert.Equal(0, Run("issue", "--out", dir, "--site", "adiyaman"));

        var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificateFromFile(Path.Combine(dir, "ca.crt")));
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        Assert.True(chain.Build(X509CertificateLoader.LoadCertificateFromFile(Path.Combine(dir, "adiyaman.crt"))));
    }

    [Fact]
    public void Gecersiz_arguman_sifirdan_farkli_cikis_kodu_verir()
    {
        Assert.NotEqual(0, Run());
        Assert.NotEqual(0, Run("init"));
        Assert.NotEqual(0, Run("init", "--out", dir, "--sites", "../kotu"));
        Assert.NotEqual(0, Run("bilinmeyen", "--out", dir));
    }

    private static IEnumerable<string?> EkuOf(X509Certificate2 c)
        => c.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Select(o => o.Value);
}

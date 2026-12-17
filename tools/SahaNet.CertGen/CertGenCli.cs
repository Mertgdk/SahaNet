using System.Net;

namespace SahaNet.CertGen;

/// <summary>Komut satırı: init ve issue (TASARIM.md bölüm 16). Hata durumunda sıfırdan farklı çıkış kodu döner.</summary>
public static class CertGenCli
{
    private const string Usage = """
        Kullanım:
          SahaNet.CertGen init  --out <klasör> [--sites a,b,c] [--server-dns d1,d2] [--server-ip ip1,ip2] [--force]
          SahaNet.CertGen issue --out <klasör> --site <saha-id>
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error, TimeProvider time)
    {
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                (args.Length == 0 ? error : output).WriteLine(Usage);
                return args.Length == 0 ? 1 : 0;
            }

            var options = ParseOptions(args.Skip(1).ToArray());
            var outDir = options.Value("out") ?? throw new ArgumentException("--out gerekli.");
            var store = new PkiStore(outDir, time);

            return args[0] switch
            {
                "init" => Init(store, options, output),
                "issue" => Issue(store, options, output),
                _ => throw new ArgumentException($"Bilinmeyen komut '{args[0]}'.\n{Usage}"),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException
                                       or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            error.WriteLine($"HATA: {ex.Message}");
            return 1;
        }
    }

    private static int Init(PkiStore store, Options options, TextWriter output)
    {
        var sites = options.List("sites");
        var dns = options.List("server-dns");
        var ips = options.List("server-ip").Select(ParseIp).ToList();
        if (dns.Count == 0 && ips.Count == 0) dns = ["localhost"];
        var force = options.Flag("force");
        foreach (var site in sites) PkiStore.ValidateSiteId(site);

        var (ca, created) = store.EnsureCa();
        output.WriteLine(created ? $"Kök CA üretildi: {store.CaCertPath}" : $"Mevcut kök CA korundu: {store.CaCertPath}");

        if (force || !store.Exists("server"))
        {
            store.WriteServer(ca, dns, ips);
            output.WriteLine("Sunucu sertifikası üretildi: server.crt, server.key, server.pfx");
        }
        else output.WriteLine("Sunucu sertifikası zaten var, atlandı (yenilemek için --force).");

        foreach (var site in sites)
        {
            if (force || !store.Exists(site))
            {
                store.WriteSite(ca, site);
                output.WriteLine($"Saha sertifikası üretildi: {site}");
            }
            else output.WriteLine($"Saha sertifikası zaten var, atlandı: {site}");
        }
        output.WriteLine("Tamamlandı.");
        return 0;
    }

    private static int Issue(PkiStore store, Options options, TextWriter output)
    {
        var site = options.Value("site") ?? throw new ArgumentException("--site gerekli.");
        var ca = store.LoadCa();
        store.WriteSite(ca, site);
        output.WriteLine($"Saha sertifikası üretildi: {site}");
        return 0;
    }

    private static IPAddress ParseIp(string text)
        => IPAddress.TryParse(text, out var ip) ? ip : throw new ArgumentException($"Geçersiz IP adresi '{text}'.");

    private static Options ParseOptions(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Beklenmeyen argüman '{arg}'.");
            var name = arg[2..];
            if (name == "force") { flags.Add(name); continue; }
            if (i + 1 >= args.Length) throw new ArgumentException($"{arg} için değer gerekli.");
            values[name] = args[++i];
        }
        return new Options(values, flags);
    }

    private sealed class Options(Dictionary<string, string> values, HashSet<string> flags)
    {
        public string? Value(string name) => values.GetValueOrDefault(name);
        public bool Flag(string name) => flags.Contains(name);
        public List<string> List(string name) => values.TryGetValue(name, out var v)
            ? v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : [];
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SahaNet.Agent.Discovery;

public sealed record ArpEntry(string Ip, string Mac);

/// <summary>ARP tablosunu işletim sisteminden okur; ayrıştırma kültür ve dilden bağımsızdır.</summary>
public interface IArpReader
{
    Task<IReadOnlyList<ArpEntry>> ReadAsync(CancellationToken ct);
}

public static partial class ArpParser
{
    public const string ZeroMac = "00:00:00:00:00:00";

    /// <summary>Linux /proc/net/arp: "IP HWtype Flags HWaddr Mask Device". Flags 0x0 = tamamlanmamış kayıt.</summary>
    public static List<ArpEntry> ParseLinux(string text)
    {
        var result = new List<ArpEntry>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (t.Length < 4 || !IpOnly().IsMatch(t[0])) continue; // başlık satırı
            var flags = t[2].StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(t[2].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var f) ? f : -1;
            if (flags == 0) continue;
            var mac = NormalizeMac(t[3]);
            if (mac is null || mac == ZeroMac) continue;
            result.Add(new ArpEntry(t[0], mac));
        }
        return result;
    }

    /// <summary>
    /// Windows "arp -a": "Interface/Arabirim" başlıkları, "Internet Address/Internet Adresi" sütun başlıkları ve
    /// "dynamic/dinamik" türleri dile göre değişir; bu yüzden yalnız "IPv4 + MAC" desenine bakılır.
    /// </summary>
    public static List<ArpEntry> ParseWindows(string text)
    {
        var result = new List<ArpEntry>();
        foreach (Match m in WindowsLine().Matches(text))
        {
            var mac = NormalizeMac(m.Groups["mac"].Value);
            if (mac is null || mac == ZeroMac) continue;
            result.Add(new ArpEntry(m.Groups["ip"].Value, mac));
        }
        return result;
    }

    public static string? NormalizeMac(string raw)
    {
        var hex = raw.Replace("-", "").Replace(":", "");
        if (hex.Length != 12 || !hex.All(Uri.IsHexDigit)) return null;
        return string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2))).ToLowerInvariant();
    }

    [GeneratedRegex(@"^\d{1,3}(\.\d{1,3}){3}$")]
    private static partial Regex IpOnly();

    [GeneratedRegex(@"^\s*(?<ip>\d{1,3}(?:\.\d{1,3}){3})\s+(?<mac>[0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})\b", RegexOptions.Multiline)]
    private static partial Regex WindowsLine();
}

public sealed class LinuxArpReader : IArpReader
{
    public async Task<IReadOnlyList<ArpEntry>> ReadAsync(CancellationToken ct) =>
        File.Exists("/proc/net/arp") ? ArpParser.ParseLinux(await File.ReadAllTextAsync("/proc/net/arp", ct)) : [];
}

public sealed class WindowsArpReader : IArpReader
{
    public async Task<IReadOnlyList<ArpEntry>> ReadAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo("arp", "-a")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("arp komutu başlatılamadı.");
        var output = await p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return ArpParser.ParseWindows(output);
    }
}

public static class ArpReaderFactory
{
    public static IArpReader Create() =>
        OperatingSystem.IsWindows() ? new WindowsArpReader()
        : OperatingSystem.IsLinux() ? new LinuxArpReader()
        : new NullArpReader();

    private sealed class NullArpReader : IArpReader
    {
        public Task<IReadOnlyList<ArpEntry>> ReadAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ArpEntry>>([]);
    }
}

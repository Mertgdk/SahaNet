using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using SahaNet.Agent.Probes;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Discovery;

public static class DiscoveryMerger
{
    public const string SelfId = "ajan";

    /// <summary>Kaynak önceliği: arp, snmp-arp, ping. Yoksayılan, çoklu/yayın ve MAC'siz-tamamlanmamış kayıtlar atılır.</summary>
    public static IReadOnlyList<DiscoveredHost> Merge(
        IReadOnlyList<Cidr> cidrs, IEnumerable<string> pingResponders, IEnumerable<ArpEntry> arp, IEnumerable<ArpEntry> snmpArp,
        IReadOnlyList<DeviceOptions> devices, IEnumerable<string> ignoreIps, IEnumerable<string>? selfIps = null)
    {
        var ignore = new HashSet<string>(ignoreIps, StringComparer.Ordinal);
        // Cihazın ana IP'si ve ek IP'leri (ör. L3 switch'in ikinci bacağı) tanımlı sayılır; ajanın kendi IP'leri "ajan" olarak işaretlenir.
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in devices)
            foreach (var ip in d.ExtraIps.Prepend(d.Ip))
                known.TryAdd(ip, d.Id);
        foreach (var ip in selfIps ?? []) known.TryAdd(ip, SelfId);
        var found = new Dictionary<string, (string? Mac, string Source)>(StringComparer.Ordinal);

        bool Accept(string ip) =>
            IPAddress.TryParse(ip, out var addr) && !ignore.Contains(ip) && !IsSpecial(addr, cidrs)
            && cidrs.Any(c => c.Contains(addr));

        void Add(string ip, string? mac, string source, int rank)
        {
            if (!Accept(ip)) return;
            if (mac == ArpParser.ZeroMac) return;
            if (found.TryGetValue(ip, out var existing) && Rank(existing.Source) <= rank) return;
            found[ip] = (mac, source);
        }
        static int Rank(string s) => s switch { "arp" => 0, "snmp-arp" => 1, _ => 2 };

        foreach (var e in arp) Add(e.Ip, e.Mac, "arp", 0);
        foreach (var e in snmpArp) Add(e.Ip, e.Mac, "snmp-arp", 1);
        foreach (var ip in pingResponders) Add(ip, null, "ping", 2);

        return found
            .OrderBy(kv => Cidr.ToUInt(IPAddress.Parse(kv.Key)))
            .Select(kv => new DiscoveredHost(kv.Key, kv.Value.Mac, kv.Value.Source, known.GetValueOrDefault(kv.Key)))
            .ToList();
    }

    private static bool IsSpecial(IPAddress ip, IReadOnlyList<Cidr> cidrs)
    {
        var b = ip.GetAddressBytes();
        if (b[0] >= 224) return true; // çoklu yayın (224-239), ayrılmış ve 255.255.255.255
        var v = Cidr.ToUInt(ip);
        return cidrs.Any(c => c.Contains(ip) && c.Prefix < 31 && (v == c.Broadcast || v == c.Network));
    }
}

public sealed class DiscoveryService(
    IPingTransport ping, IArpReader arpReader, SnmpProbe snmp, TimeProvider time, ILogger<DiscoveryService> log)
{
    private const int SweepTimeoutMs = 500;
    private const int SweepConcurrency = 64;

    public async Task<DiscoveryResult> RunAsync(DiscoveryOptions options, IReadOnlyList<DeviceOptions> devices, CancellationToken ct)
    {
        var cidrs = options.Cidrs.Select(Cidr.Parse).ToList();
        var responders = new ConcurrentBag<string>();
        await Parallel.ForEachAsync(cidrs.SelectMany(c => c.Hosts()),
            new ParallelOptions { MaxDegreeOfParallelism = SweepConcurrency, CancellationToken = ct },
            async (ip, token) =>
            {
                var r = await ping.SendAsync(ip.ToString(), SweepTimeoutMs, null, token);
                if (r.Success) responders.Add(ip.ToString());
            });

        IReadOnlyList<ArpEntry> arp = [];
        try { arp = await arpReader.ReadAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning("ARP tablosu okunamadı: {Message}", ex.Message); }

        var snmpArp = new List<ArpEntry>();
        foreach (var d in devices.Where(d => d.Kind is DeviceKind.Router or DeviceKind.Switch && !string.IsNullOrEmpty(d.SnmpCommunity)))
        {
            try { snmpArp.AddRange(await snmp.ReadArpTableAsync(d, ct)); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogDebug("{Device} SNMP ARP tablosu okunamadı: {Message}", d.Id, ex.Message);
            }
        }

        var selfIps = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString());
        var hosts = DiscoveryMerger.Merge(cidrs, responders, arp, snmpArp, devices, options.IgnoreIps, selfIps);
        return new DiscoveryResult(time.GetUtcNow(), hosts);
    }
}

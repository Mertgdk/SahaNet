using System.Net;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Probes;

/// <summary>32 bitlik sayaçlardan bit/sn hesaplar; sayaç başa sararsa (wrap) farkı 2^32 ile düzeltir.</summary>
public sealed class SnmpRateCalculator
{
    private const long Wrap = 1L << 32;
    private readonly Dictionary<(string Device, int Index), (long In, long Out, DateTimeOffset At)> _last = new();

    public (double? InBps, double? OutBps) Update(string deviceId, int ifIndex, long inOctets, long outOctets, DateTimeOffset now)
    {
        var key = (deviceId, ifIndex);
        double? inBps = null, outBps = null;
        if (_last.TryGetValue(key, out var prev))
        {
            var seconds = (now - prev.At).TotalSeconds;
            if (seconds > 0)
            {
                inBps = Math.Round(Delta(prev.In, inOctets) * 8 / seconds, 1);
                outBps = Math.Round(Delta(prev.Out, outOctets) * 8 / seconds, 1);
            }
        }
        _last[key] = (inOctets, outOctets, now);
        return (inBps, outBps);
    }

    private static long Delta(long previous, long current) => current >= previous ? current - previous : current + Wrap - previous;
}

public static class SnmpOids
{
    public const string SysDescr = "1.3.6.1.2.1.1.1.0";
    public const string SysUpTime = "1.3.6.1.2.1.1.3.0";
    public const string SysName = "1.3.6.1.2.1.1.5.0";
    public const string IfIndex = "1.3.6.1.2.1.2.2.1.1";
    public const string IfDescr = "1.3.6.1.2.1.2.2.1.2";
    public const string IfType = "1.3.6.1.2.1.2.2.1.3";
    public const string IfAdminStatus = "1.3.6.1.2.1.2.2.1.7";
    public const string IfOperStatus = "1.3.6.1.2.1.2.2.1.8";
    public const string IfInOctets = "1.3.6.1.2.1.2.2.1.10";
    public const string IfOutOctets = "1.3.6.1.2.1.2.2.1.16";
    public const string IpNetToMediaPhysAddress = "1.3.6.1.2.1.4.22.1.2";
}

public sealed class SnmpProbe(TimeProvider time, int timeoutMs)
{
    private readonly SnmpRateCalculator _rates = new();

    public async Task<SnmpResult> RunAsync(DeviceOptions device, CancellationToken ct)
    {
        try
        {
            var endpoint = new IPEndPoint(IPAddress.Parse(device.Ip), 161);
            var community = new OctetString(device.SnmpCommunity);
            var now = time.GetUtcNow();

            var vars = await GetAsync(endpoint, community, [SnmpOids.SysName, SnmpOids.SysDescr, SnmpOids.SysUpTime], ct);
            string? sysName = null, sysDescr = null;
            long? uptime = null;
            foreach (var v in vars)
            {
                var id = v.Id.ToString();
                if (id == SnmpOids.SysName && v.Data is OctetString n) sysName = n.ToString();
                else if (id == SnmpOids.SysDescr && v.Data is OctetString d) sysDescr = d.ToString();
                else if (id == SnmpOids.SysUpTime && v.Data is TimeTicks t) uptime = (long)t.ToTimeSpan().TotalSeconds;
            }

            // Sütunlar paralel gezilir; her biri ağ geçişi başına bir GetNext gönderir
            var cols = await Task.WhenAll(
                WalkAsync(endpoint, community, SnmpOids.IfDescr, ct),
                WalkAsync(endpoint, community, SnmpOids.IfType, ct),
                WalkAsync(endpoint, community, SnmpOids.IfAdminStatus, ct),
                WalkAsync(endpoint, community, SnmpOids.IfOperStatus, ct),
                WalkAsync(endpoint, community, SnmpOids.IfInOctets, ct),
                WalkAsync(endpoint, community, SnmpOids.IfOutOctets, ct));

            var descr = Index(cols[0]); var type = Index(cols[1]); var admin = Index(cols[2]);
            var oper = Index(cols[3]); var inO = Index(cols[4]); var outO = Index(cols[5]);

            var interfaces = new List<SnmpInterface>();
            foreach (var idx in descr.Keys.OrderBy(i => i))
            {
                long? inOctets = inO.TryGetValue(idx, out var a) ? Num(a) : null;
                long? outOctets = outO.TryGetValue(idx, out var b) ? Num(b) : null;
                double? inBps = null, outBps = null;
                if (inOctets is { } io && outOctets is { } oo)
                    (inBps, outBps) = _rates.Update(device.Id, idx, io, oo, now);
                interfaces.Add(new SnmpInterface(idx, descr[idx].ToString(),
                    type.TryGetValue(idx, out var ty) ? (int)(Num(ty) ?? 0) : 0,
                    admin.TryGetValue(idx, out var ad) && Num(ad) == 1,   // 1 = up
                    oper.TryGetValue(idx, out var op) && Num(op) == 1,
                    inOctets, outOctets, inBps, outBps));
            }
            return new SnmpResult(true, sysName, sysDescr, uptime, interfaces, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail("Zaman aşımı");
        }
        catch (Exception ex) when (ex is System.TimeoutException or Lextm.SharpSnmpLib.Messaging.TimeoutException)
        {
            return Fail("Zaman aşımı");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail($"SNMP hatası: {ex.GetType().Name}");
        }
    }

    private static SnmpResult Fail(string error) => new(false, null, null, null, [], error);

    private static long? Num(ISnmpData d) => d switch
    {
        Integer32 i => i.ToInt32(),
        Counter32 c => c.ToUInt32(),
        Gauge32 g => g.ToUInt32(),
        _ => null,
    };

    private static Dictionary<int, ISnmpData> Index(IEnumerable<Variable> vars) =>
        vars.GroupBy(v => (int)v.Id.ToNumerical()[^1]).ToDictionary(g => g.Key, g => g.First().Data);

    private async Task<IList<Variable>> GetAsync(IPEndPoint ep, OctetString community, string[] oids, CancellationToken ct)
    {
        var list = oids.Select(o => new Variable(new ObjectIdentifier(o))).ToList();
        return await Messenger.GetAsync(VersionCode.V2, ep, community, list, ct)
            .WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct);
    }

    private async Task<List<Variable>> WalkAsync(IPEndPoint ep, OctetString community, string oid, CancellationToken ct)
    {
        var list = new List<Variable>();
        await Messenger.WalkAsync(VersionCode.V2, ep, community, new ObjectIdentifier(oid), list, WalkMode.WithinSubtree, ct)
            .WaitAsync(TimeSpan.FromMilliseconds(timeoutMs * 2), ct);
        return list;
    }

    /// <summary>Keşif için: cihazın SNMP ARP tablosu (ipNetToMediaPhysAddress). OID soneki: ifIndex.a.b.c.d</summary>
    public async Task<List<Discovery.ArpEntry>> ReadArpTableAsync(DeviceOptions device, CancellationToken ct)
    {
        var list = await WalkAsync(new IPEndPoint(IPAddress.Parse(device.Ip), 161), new OctetString(device.SnmpCommunity),
            SnmpOids.IpNetToMediaPhysAddress, ct);
        var result = new List<Discovery.ArpEntry>();
        foreach (var v in list)
        {
            var n = v.Id.ToNumerical();
            if (n.Length < 4 || v.Data is not OctetString mac) continue;
            var raw = mac.GetRaw();
            if (raw.Length != 6) continue;
            var normalized = string.Join(':', raw.Select(b => b.ToString("x2")));
            result.Add(new Discovery.ArpEntry($"{n[^4]}.{n[^3]}.{n[^2]}.{n[^1]}", normalized));
        }
        return result;
    }
}

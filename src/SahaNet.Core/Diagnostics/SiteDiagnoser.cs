using System.Globalization;
using SahaNet.Core.Contracts;

namespace SahaNet.Core.Diagnostics;

/// <summary>Tek bir ölçümden kök neden bulgularını üretir (TASARIM.md bölüm 6). Saf fonksiyon, G/Ç yok.</summary>
public static class SiteDiagnoser
{
    private const int EthernetIfType = 6;
    private const int CenterFailureLimit = 3;

    public static Diagnosis Diagnose(Snapshot s, LinkThresholds? thresholds = null)
    {
        thresholds ??= LinkThresholds.For(s.LinkType);
        var map = new DeviceMap(s.Devices);
        var deviceFindings = DeviceRootCauses(s, map, out var gatewayAffected);

        var findings = new List<Finding>();
        if (!s.LanGateway.Reachable)
            findings.Add(LanGatewayFinding(s, gatewayAffected)); // WAN, DNS ve merkez kuralları atlanır
        else
            AddWanDnsCenterFindings(s, thresholds, findings);
        findings.AddRange(deviceFindings);
        AddServiceFindings(s, findings);
        AddSnmpFindings(s, findings);

        // OrderBy kararlıdır: aynı önemdeki bulgular kural sırasını korur
        var sorted = findings.OrderByDescending(f => f.Severity).ToList();
        var health = sorted.Any(f => f.Severity == Severity.Critical) ? SiteHealth.Critical
            : sorted.Any(f => f.Severity == Severity.Warning) ? SiteHealth.Degraded
            : SiteHealth.Ok;
        return new Diagnosis(health, sorted);
    }

    // Cihaz yanıt veriyor = ping yanıtı veya SNMP başarılı veya en az bir TCP portu açık.
    private static bool IsResponsive(DeviceResult d) =>
        d.Ping.Reachable || d.Snmp is { Ok: true } || d.Tcp.Any(t => t.Open);

    // Ethernet (ifType 6) ve operasyonel olarak kapalı portlar; tünel, loopback vb. sayılmaz.
    internal static List<SnmpInterface> DownPorts(DeviceResult d) =>
        d.Snmp is { Ok: true } snmp
            ? snmp.Interfaces.Where(i => i.Type == EthernetIfType && !i.OperUp).ToList()
            : [];

    // ---- Kural 1 ----
    private static Finding LanGatewayFinding(Snapshot s, List<DeviceResult> affected)
    {
        var detail = F($"Yerel ağ geçidi ({s.LanGateway.Target}) ping'e yanıt vermiyor; WAN, DNS ve merkez kontrolleri router'a bağlı olduğundan değerlendirilmedi.");
        if (affected.Count > 0)
            detail += F($" Router'ın arkasındaki {affected.Count} cihaz da erişilemiyor: {Names(affected)}");
        return Make(FindingCode.LanGatewayDown, Severity.Critical, null,
            "Saha router'ı (yerel ağ geçidi) yanıt vermiyor", detail, affected.Select(a => a.DeviceId).ToList());
    }

    // ---- Kural 2-5 ----
    private static void AddWanDnsCenterFindings(Snapshot s, LinkThresholds t, List<Finding> findings)
    {
        if (s.Wan.Count == 0) return; // WAN hedefi yoksa hat durumu bilinemez

        var reachable = s.Wan.Where(p => p.Reachable).ToList();
        if (reachable.Count == 0)
        {
            var lan = s.LanGateway.RttAvgMs is { } lanRtt ? F($" (router gecikmesi {Ms(lanRtt)} ms)") : "";
            findings.Add(Make(FindingCode.WanDown, Severity.Critical, null, "WAN hattı kopuk",
                F($"Yerel ağ sağlam{lan} fakat hiçbir WAN hedefine ulaşılamıyor: {string.Join(", ", s.Wan.Select(p => p.Target))}")));
            return;
        }

        var best = reachable.OrderBy(p => p.LossPct).First();
        var parts = new List<string>();
        if (best.LossPct > t.LossWarnPct)
            parts.Add(F($"%{Pct(best.LossPct)} paket kaybı (eşik %{Pct(t.LossWarnPct)})"));
        if (best.RttAvgMs is { } rtt && rtt > t.RttWarnMs)
            parts.Add(F($"{Ms(rtt)} ms gecikme (eşik {Ms(t.RttWarnMs)} ms)"));
        if (best.JitterMs is { } jitter && jitter > t.JitterWarnMs)
            parts.Add(F($"{Ms(jitter)} ms jitter (eşik {Ms(t.JitterWarnMs)} ms)"));
        if (parts.Count > 0)
            findings.Add(Make(FindingCode.WanDegraded, Severity.Warning, null, "WAN hattı kalitesiz", string.Join(", ", parts)));

        var failedNames = s.Dns.Where(r => !r.Ok).Select(r => r.Name).ToList();
        if (failedNames.Count > 0)
            findings.Add(Make(FindingCode.DnsFailure, Severity.Warning, null, "DNS çözümleme hatası",
                $"Çözülemeyen ad: {string.Join(", ", failedNames)}. IP erişimi var, sorun DNS'te"));

        if (s.Upload.ConsecutiveFailures >= CenterFailureLimit)
        {
            var err = string.IsNullOrEmpty(s.Upload.LastError) ? "" : $" (son hata: {s.Upload.LastError})";
            findings.Add(Make(FindingCode.CenterServiceDown, Severity.Warning, null, "Merkez servisine ulaşılamıyor",
                F($"Merkeze art arda {s.Upload.ConsecutiveFailures} gönderim başarısız oldu{err}. Saha hattı sağlam, sorun merkez tarafında")));
        }
    }

    // ---- Kural 6 ----
    private static List<Finding> DeviceRootCauses(Snapshot s, DeviceMap map, out List<DeviceResult> gatewayAffected)
    {
        gatewayAffected = [];
        var result = new List<Finding>();

        // Her yanıt vermeyen cihazı en üstteki yanıt vermeyen atasına bağla (kökler ilk görülme sırasında)
        var groups = new List<RootGroup>();
        var groupOf = new Dictionary<string, RootGroup>();
        foreach (var d in s.Devices.Where(d => !IsResponsive(d)))
        {
            var root = map.Root(d);
            if (!groupOf.TryGetValue(root.DeviceId, out var group))
            {
                group = new RootGroup(root);
                groupOf[root.DeviceId] = group;
                groups.Add(group);
            }
            if (!ReferenceEquals(root, d)) group.Affected.Add(d);
        }

        // Kökün üst cihazı yanıt veriyor ve kapalı ethernet portu varsa neden o porttur
        DeviceResult? PortParent(RootGroup g) =>
            map.Parent(g.Root) is { } p && IsResponsive(p) && DownPorts(p).Count > 0 ? p : null;

        var portParentsDone = new HashSet<string>();
        foreach (var g in groups)
        {
            if (PortParent(g) is { } parent)
            {
                if (portParentsDone.Add(parent.DeviceId))
                    result.Add(InterfaceDownFinding(s, parent, groups.Where(x => ReferenceEquals(PortParent(x), parent)).ToList()));
            }
            else if (string.Equals(g.Root.Ip, s.LanGateway.Target, StringComparison.Ordinal))
            {
                // Router'ın kendi DeviceDown'ı yok; etkilenenler LanGatewayDown'a yazılır
                gatewayAffected.AddRange(g.Affected);
            }
            else
            {
                result.Add(DeviceDownFinding(g));
            }
        }
        return result;
    }

    private static Finding InterfaceDownFinding(Snapshot s, DeviceResult parent, List<RootGroup> members)
    {
        var ids = new HashSet<string>();
        foreach (var m in members)
        {
            ids.Add(m.Root.DeviceId);
            foreach (var a in m.Affected) ids.Add(a.DeviceId);
        }
        var affected = s.Devices.Where(d => ids.Contains(d.DeviceId)).ToList();

        var ports = DownPorts(parent);
        var portText = string.Join("; ", ports.Select(p => p.AdminUp
            ? $"{p.Name} portunda bağlantı kaybı (kablo veya karşı uç)"
            : $"{p.Name} portu yönetimsel olarak kapatılmış (shutdown)"));
        return Make(FindingCode.InterfaceDown, Severity.Critical, parent.DeviceId,
            $"Port kapalı: {parent.Name} {string.Join(", ", ports.Select(p => p.Name))}",
            F($"{portText}. {affected.Count} cihaz erişilemiyor: {Names(affected)}"),
            affected.Select(a => a.DeviceId).ToList());
    }

    private static Finding DeviceDownFinding(RootGroup g)
    {
        var root = g.Root;
        var severity = root.Kind is DeviceKind.Router or DeviceKind.Switch ? Severity.Critical : Severity.Warning;
        var affectedIds = g.Affected.Select(a => a.DeviceId).ToList();
        return g.Affected.Count > 0
            ? Make(FindingCode.DeviceDown, severity, root.DeviceId, $"{(root.Kind switch { DeviceKind.Switch => "Switch", DeviceKind.Router => "Router", _ => "Cihaz" })} arızası: {root.Name}",
                F($"{g.Affected.Count} cihaz da erişilemiyor: {Names(g.Affected)}"), affectedIds)
            : Make(FindingCode.DeviceDown, severity, root.DeviceId, $"Cihaz yanıt vermiyor: {root.Name}",
                $"{root.Ip} adresindeki cihaz ping, SNMP ve TCP kontrollerinin hiçbirine yanıt vermiyor", affectedIds);
    }

    // ---- Kural 7 ----
    private static void AddServiceFindings(Snapshot s, List<Finding> findings)
    {
        foreach (var d in s.Devices.Where(d => d.Ping.Reachable))
        {
            foreach (var tcp in d.Tcp.Where(t => !t.Open))
            {
                var ping = d.Ping.RttAvgMs is { } rtt ? F($"ping {Ms(rtt)} ms") : "ping yanıt veriyor";
                // Anahtar (kod, hedef) tekil olsun diye hedef cihaz:port biçimindedir
                findings.Add(Make(FindingCode.ServiceDown, Severity.Warning, F($"{d.DeviceId}:{tcp.Port}"),
                    F($"Servis yanıt vermiyor: {d.Name}:{tcp.Port}"),
                    F($"Cihaz ayakta ({ping}) fakat {tcp.Port} portu bağlantı kabul etmiyor")));
            }
        }
    }

    // ---- Kural 8 ----
    private static void AddSnmpFindings(Snapshot s, List<Finding> findings)
    {
        foreach (var d in s.Devices.Where(d => d.Ping.Reachable && d.Snmp is { Ok: false }))
        {
            var err = string.IsNullOrEmpty(d.Snmp!.Error) ? "" : $" ({d.Snmp.Error})";
            findings.Add(Make(FindingCode.SnmpNoResponse, Severity.Info, d.DeviceId,
                $"SNMP yanıt vermiyor: {d.Name}", $"Cihaz ping'e yanıt veriyor fakat SNMP sorgusu başarısız{err}"));
        }
    }

    private static Finding Make(FindingCode code, Severity severity, string? targetId, string title, string detail,
        IReadOnlyList<string>? affectedIds = null) =>
        new(code, severity, targetId, title, detail, affectedIds ?? [], Playbook.TeamFor(code));

    private static string Names(IEnumerable<DeviceResult> devices) => string.Join(", ", devices.Select(d => d.Name));

    // Kültürden bağımsız biçimlendirme: türkçe kültürde bile ondalık ayırıcı "."
    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    private static string Ms(double v) => v.ToString("0", CultureInfo.InvariantCulture);
    private static string Pct(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private sealed class RootGroup(DeviceResult root)
    {
        public DeviceResult Root { get; } = root;
        public List<DeviceResult> Affected { get; } = [];
    }

    private sealed class DeviceMap
    {
        private readonly Dictionary<string, DeviceResult> _byId = new();

        public DeviceMap(IReadOnlyList<DeviceResult> devices)
        {
            foreach (var d in devices) _byId.TryAdd(d.DeviceId, d);
        }

        public DeviceResult? Parent(DeviceResult d) =>
            d.ParentId is not null && _byId.TryGetValue(d.ParentId, out var p) ? p : null;

        // Zincirde yukarı yürür, yanıt veren ilk üst cihazda durur; döngü olursa kesilir
        public DeviceResult Root(DeviceResult d)
        {
            var seen = new HashSet<string> { d.DeviceId };
            var current = d;
            while (Parent(current) is { } p && !IsResponsive(p) && seen.Add(p.DeviceId))
                current = p;
            return current;
        }
    }
}

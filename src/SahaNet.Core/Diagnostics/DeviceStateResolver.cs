using SahaNet.Core.Contracts;

namespace SahaNet.Core.Diagnostics;

/// <summary>Teşhis bulgularından her cihazın panel durumunu çıkarır (anahtar: DeviceId).</summary>
public static class DeviceStateResolver
{
    public static IReadOnlyDictionary<string, DeviceState> Resolve(Snapshot s, Diagnosis d)
    {
        var states = new Dictionary<string, DeviceState>();
        var byId = new Dictionary<string, DeviceResult>();
        foreach (var dev in s.Devices)
        {
            byId.TryAdd(dev.DeviceId, dev);
            states.TryAdd(dev.DeviceId, new DeviceState(DeviceHealth.Up, null));
        }

        string NameOf(string? id) => id is not null && byId.TryGetValue(id, out var dev) ? dev.Name : id ?? "";

        void Mark(string id, DeviceHealth health, string note)
        {
            if (!states.TryGetValue(id, out var current)) return;
            if (Rank(health) > Rank(current.State))
                states[id] = new DeviceState(health, note);
            else if (health == DeviceHealth.Degraded && current.State == DeviceHealth.Degraded)
                states[id] = new DeviceState(health, $"{current.Note}; {note}"); // bir cihazda birden çok bozukluk
        }

        foreach (var f in d.Findings)
        {
            switch (f.Code)
            {
                case FindingCode.LanGatewayDown:
                    var gateway = s.Devices.Where(x => string.Equals(x.Ip, s.LanGateway.Target, StringComparison.Ordinal)).ToList();
                    foreach (var g in gateway) Mark(g.DeviceId, DeviceHealth.Down, "Saha router'ı yanıt vermiyor");
                    var routerName = gateway.Count > 0 ? gateway[0].Name : "Saha router'ı";
                    foreach (var id in f.AffectedIds)
                        Mark(id, DeviceHealth.Affected, $"{routerName} arızası nedeniyle erişilemiyor");
                    break;

                case FindingCode.DeviceDown when f.TargetId is not null:
                    Mark(f.TargetId, DeviceHealth.Down, "Yanıt vermiyor");
                    foreach (var id in f.AffectedIds)
                        Mark(id, DeviceHealth.Affected, $"{NameOf(f.TargetId)} arızası nedeniyle erişilemiyor");
                    break;

                case FindingCode.InterfaceDown when f.TargetId is not null:
                    var portNames = byId.TryGetValue(f.TargetId, out var parent)
                        ? string.Join(", ", SiteDiagnoser.DownPorts(parent).Select(p => p.Name))
                        : "";
                    foreach (var id in f.AffectedIds)
                        Mark(id, DeviceHealth.Affected, $"{NameOf(f.TargetId)} {portNames} portu kapalı");
                    break;

                case FindingCode.ServiceDown when f.TargetId is not null:
                    // Hedef "cihaz:port" biçimindedir
                    var colon = f.TargetId.LastIndexOf(':');
                    if (colon > 0)
                        Mark(f.TargetId[..colon], DeviceHealth.Degraded, $"{f.TargetId[(colon + 1)..]} portu yanıt vermiyor");
                    break;

                case FindingCode.SnmpNoResponse when f.TargetId is not null:
                    Mark(f.TargetId, DeviceHealth.Degraded, "SNMP yanıt vermiyor");
                    break;
            }
        }
        return states;
    }

    // Durumlar çakışırsa en ağırı kalır: Down > Affected > Degraded > Up
    private static int Rank(DeviceHealth h) => h switch
    {
        DeviceHealth.Down => 3,
        DeviceHealth.Affected => 2,
        DeviceHealth.Degraded => 1,
        _ => 0,
    };
}

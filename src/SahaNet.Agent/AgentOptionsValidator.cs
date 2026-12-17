using System.Net;
using Microsoft.Extensions.Options;
using SahaNet.Agent.Discovery;

namespace SahaNet.Agent;

/// <summary>Açılışta yapılandırmayı doğrular; hata iletileri Türkçe ve düzeltmeye yönelik.</summary>
public sealed class AgentOptionsValidator : IValidateOptions<AgentOptions>
{
    public ValidateOptionsResult Validate(string? name, AgentOptions o)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(o.SiteId)) errors.Add("Agent:SiteId boş olamaz (saha kimliği, ör. \"batman\").");
        if (!Enum.IsDefined(o.LinkType)) errors.Add("Agent:LinkType geçersiz; Fiber, Cellular veya Satellite olmalı.");
        if (o.IntervalSeconds is < 1 or > 3600) errors.Add("Agent:IntervalSeconds 1 ile 3600 arasında olmalı.");

        ValidateServer(o.Server, errors);

        if (o.Ping.Count is < 1 or > 20) errors.Add("Agent:Ping:Count 1 ile 20 arasında olmalı.");
        if (o.Ping.IntervalMs is < 0 or > 10000) errors.Add("Agent:Ping:IntervalMs 0 ile 10000 arasında olmalı.");
        if (o.Ping.TimeoutMs is < 100 or > 30000) errors.Add("Agent:Ping:TimeoutMs 100 ile 30000 arasında olmalı.");

        if (string.IsNullOrWhiteSpace(o.LanGateway))
            errors.Add("Agent:LanGateway boş olamaz; \"auto\" ya da bir IPv4 adresi yazın.");
        else if (!string.Equals(o.LanGateway, "auto", StringComparison.OrdinalIgnoreCase) && !IsIpv4(o.LanGateway))
            errors.Add($"Agent:LanGateway \"auto\" ya da geçerli bir IPv4 adresi olmalı: \"{o.LanGateway}\".");

        if (o.WanTargets.Any(string.IsNullOrWhiteSpace)) errors.Add("Agent:WanTargets içinde boş değer var.");
        if (o.DnsNames.Any(string.IsNullOrWhiteSpace)) errors.Add("Agent:DnsNames içinde boş değer var.");

        ValidateDevices(o, errors);
        ValidateDiscovery(o.Discovery, errors);

        if (o.Traceroute.Enabled)
        {
            if (string.IsNullOrWhiteSpace(o.Traceroute.Target)) errors.Add("Agent:Traceroute:Target boş olamaz.");
            if (o.Traceroute.IntervalSeconds < 10) errors.Add("Agent:Traceroute:IntervalSeconds en az 10 olmalı.");
            if (o.Traceroute.MaxHops is < 1 or > 64) errors.Add("Agent:Traceroute:MaxHops 1 ile 64 arasında olmalı.");
        }

        if (string.IsNullOrWhiteSpace(o.Buffer.Path)) errors.Add("Agent:Buffer:Path boş olamaz (SQLite tampon dosyası).");
        if (o.Buffer.MaxRows < 100) errors.Add("Agent:Buffer:MaxRows en az 100 olmalı.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void ValidateServer(ServerOptions s, List<string> errors)
    {
        if (!Uri.TryCreate(s.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            errors.Add($"Agent:Server:Url https:// ile başlayan geçerli bir adres olmalı: \"{s.Url}\".");
        RequireFile(s.ClientCertificate, "Agent:Server:ClientCertificate (istemci sertifikası, .pfx)", errors);
        RequireFile(s.CaCertificate, "Agent:Server:CaCertificate (CA sertifikası)", errors);
        if (s.TimeoutSeconds is < 1 or > 120) errors.Add("Agent:Server:TimeoutSeconds 1 ile 120 arasında olmalı.");
        if (s.BatchSize is < 1 or > 1000) errors.Add("Agent:Server:BatchSize 1 ile 1000 arasında olmalı.");
        if (s.MaxBackoffSeconds is < 1 or > 3600) errors.Add("Agent:Server:MaxBackoffSeconds 1 ile 3600 arasında olmalı.");
    }

    private static void RequireFile(string path, string what, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(path)) errors.Add($"{what} yolu boş olamaz.");
        else if (!File.Exists(path)) errors.Add($"{what} bulunamadı: \"{path}\".");
    }

    private static void ValidateDevices(AgentOptions o, List<string> errors)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in o.Devices)
        {
            var label = string.IsNullOrWhiteSpace(d.Id) ? "(kimliksiz cihaz)" : $"\"{d.Id}\"";
            if (string.IsNullOrWhiteSpace(d.Id)) errors.Add("Agent:Devices içinde Id'si boş bir cihaz var.");
            else if (!ids.Add(d.Id)) errors.Add($"Agent:Devices içinde {label} kimliği birden fazla kez kullanılmış.");
            if (string.IsNullOrWhiteSpace(d.Name)) errors.Add($"Cihaz {label} için Name boş olamaz.");
            if (!Enum.IsDefined(d.Kind)) errors.Add($"Cihaz {label} için Kind geçersiz.");
            if (!IsIpv4(d.Ip)) errors.Add($"Cihaz {label} için Ip geçerli bir IPv4 adresi olmalı: \"{d.Ip}\".");
            if (d.TcpPorts.Any(p => p is < 1 or > 65535)) errors.Add($"Cihaz {label} için TcpPorts 1-65535 aralığında olmalı.");
        }
        foreach (var d in o.Devices.Where(d => !string.IsNullOrEmpty(d.Parent)))
        {
            if (d.Parent == d.Id) errors.Add($"Cihaz \"{d.Id}\" kendisinin üst cihazı olamaz.");
            else if (!ids.Contains(d.Parent!)) errors.Add($"Cihaz \"{d.Id}\" için Parent \"{d.Parent}\" tanımlı bir cihaz değil.");
        }
    }

    private static void ValidateDiscovery(DiscoveryOptions d, List<string> errors)
    {
        if (!d.Enabled) return;
        if (d.IntervalSeconds < 10) errors.Add("Agent:Discovery:IntervalSeconds en az 10 olmalı.");
        if (d.Cidrs.Count == 0) errors.Add("Agent:Discovery:Cidrs en az bir ağ içermeli (ör. \"10.1.0.0/24\").");
        foreach (var c in d.Cidrs)
            if (!Cidr.TryParse(c, out _)) errors.Add($"Agent:Discovery:Cidrs içindeki \"{c}\" geçerli bir CIDR değil (ör. 10.1.0.0/24, en küçük ön ek /{Cidr.MinPrefix}).");
        foreach (var ip in d.IgnoreIps)
            if (!IsIpv4(ip)) errors.Add($"Agent:Discovery:IgnoreIps içindeki \"{ip}\" geçerli bir IPv4 adresi değil.");
    }

    internal static bool IsIpv4(string? s) =>
        IPAddress.TryParse(s, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
        && s!.Count(c => c == '.') == 3;
}

using Microsoft.Extensions.Configuration;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Tests;

public sealed class OptionsValidatorTests : IDisposable
{
    private readonly string _dir = TestData.TempDir();
    private readonly AgentOptionsValidator _validator = new();

    private AgentOptions Valid()
    {
        var pfx = Path.Combine(_dir, "c.pfx");
        var ca = Path.Combine(_dir, "ca.crt");
        File.WriteAllText(pfx, "x");
        File.WriteAllText(ca, "x");
        return new AgentOptions
        {
            SiteId = "ankara-ofis",
            Server = new ServerOptions { Url = "https://localhost:8443", ClientCertificate = pfx, CaCertificate = ca },
            WanTargets = ["1.1.1.1"],
            Buffer = new BufferOptions { Path = Path.Combine(_dir, "b.db") },
            Devices = [new DeviceOptions { Id = "sw", Name = "Switch", Kind = DeviceKind.Switch, Ip = "10.0.0.2" }],
        };
    }

    private string[] Errors(AgentOptions o) => _validator.Validate(null, o).Failures?.ToArray() ?? [];

    [Fact]
    public void Valid_config_passes() => Assert.Empty(Errors(Valid()));

    [Fact]
    public void Reports_every_problem_in_turkish()
    {
        var o = Valid();
        o.SiteId = "";
        o.IntervalSeconds = 0;
        o.Server.Url = "http://merkez";
        o.Server.CaCertificate = Path.Combine(_dir, "yok.crt");
        o.LanGateway = "kapi";
        o.Buffer.MaxRows = 5;
        var errors = Errors(o);
        Assert.Contains(errors, e => e.Contains("SiteId boş olamaz"));
        Assert.Contains(errors, e => e.Contains("IntervalSeconds"));
        Assert.Contains(errors, e => e.Contains("https://"));
        Assert.Contains(errors, e => e.Contains("bulunamadı"));
        Assert.Contains(errors, e => e.Contains("LanGateway"));
        Assert.Contains(errors, e => e.Contains("MaxRows"));
    }

    [Fact]
    public void Device_rules_unique_id_parent_ip_ports()
    {
        var o = Valid();
        o.Devices.Add(new DeviceOptions { Id = "sw", Name = "Kopya", Kind = DeviceKind.Plc, Ip = "10.0.0.3", Parent = "yok", TcpPorts = [70000] });
        o.Devices.Add(new DeviceOptions { Id = "kamera", Name = "K", Kind = DeviceKind.Camera, Ip = "999.1.1.1" });
        var errors = Errors(o);
        Assert.Contains(errors, e => e.Contains("birden fazla"));
        Assert.Contains(errors, e => e.Contains("Parent \"yok\""));
        Assert.Contains(errors, e => e.Contains("TcpPorts"));
        Assert.Contains(errors, e => e.Contains("999.1.1.1"));
    }

    [Fact]
    public void Discovery_needs_valid_cidrs_only_when_enabled()
    {
        var o = Valid();
        o.Discovery = new DiscoveryOptions { Enabled = false, Cidrs = ["bozuk"] };
        Assert.Empty(Errors(o));
        o.Discovery.Enabled = true;
        Assert.Contains(Errors(o), e => e.Contains("bozuk"));
        o.Discovery.Cidrs = ["10.0.0.0/24"];
        Assert.Empty(Errors(o));
    }

    [Fact]
    public void Binds_the_design_document_json_shape()
    {
        var json = """
        { "Agent": { "SiteId": "batman", "LinkType": "Cellular", "IntervalSeconds": 5,
          "LanGateway": "10.1.0.1", "WanTargets": ["172.30.0.10"],
          "Devices": [ { "Id": "plc", "Name": "PLC", "Kind": "Plc", "Ip": "10.1.1.11", "Parent": "switch", "TcpPorts": [502], "SnmpCommunity": "sahanet-ro" } ],
          "Discovery": { "Enabled": true, "IntervalSeconds": 60, "Cidrs": ["10.1.0.0/24"], "IgnoreIps": ["10.1.0.254"] },
          "Traceroute": { "Enabled": true, "Target": "172.30.0.10", "IntervalSeconds": 300, "MaxHops": 12 } } }
        """;
        var cfg = new ConfigurationBuilder().AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).Build();
        var o = cfg.GetSection("Agent").Get<AgentOptions>()!;
        Assert.Equal(LinkType.Cellular, o.LinkType);
        Assert.Equal(DeviceKind.Plc, o.Devices[0].Kind);
        Assert.Equal([502], o.Devices[0].TcpPorts);
        Assert.Equal("10.1.0.254", o.Discovery.IgnoreIps[0]);
        Assert.Equal(12, o.Traceroute.MaxHops);
    }

    public void Dispose() => TestData.Cleanup(_dir);
}

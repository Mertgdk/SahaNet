using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using SahaNet.Core.Contracts;
using SahaNet.Server;
using SahaNet.Server.Api;
using SahaNet.Server.Data;
using SahaNet.Server.Hubs;
using SahaNet.Server.Services;

namespace SahaNet.Server.Tests;

public sealed class SqliteProviderConfigurator(SqliteConnection connection) : IDbProviderConfigurator
{
    public void Configure(DbContextOptionsBuilder options) => options.UseSqlite(connection);
}

public sealed class RecordingNotifier : ILiveNotifier
{
    public List<SiteSummary> Sites { get; } = [];
    public List<IncidentView> Incidents { get; } = [];
    public Task SiteUpdatedAsync(SiteSummary site) { lock (Sites) Sites.Add(site); return Task.CompletedTask; }
    public Task IncidentChangedAsync(IncidentView incident) { lock (Incidents) Incidents.Add(incident); return Task.CompletedTask; }
}

public sealed class FakeProber : IEdgeProber
{
    public bool Reachable { get; set; }
    public List<string?> Probed { get; } = [];
    public Task<bool> IsReachableAsync(string? ip, CancellationToken ct = default)
    {
        lock (Probed) Probed.Add(ip);
        return Task.FromResult(Reachable);
    }
}

/// <summary>Bellek içi SQLite, FakeTimeProvider ve sahte bağımlılıklarla servis kapsayıcısı.</summary>
public sealed class Harness : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection keeper = new("Data Source=:memory:");
    private readonly ServiceProvider provider;

    public FakeTimeProvider Time { get; } = new(Start);
    public ServerOptions Options { get; } = new();
    public RecordingNotifier Notifier { get; } = new();
    public FakeProber Prober { get; } = new();
    public AlertQueue Queue => provider.GetRequiredService<AlertQueue>();

    public Harness(Action<ServerOptions>? tune = null)
    {
        keeper.Open();
        Options.PublicPanelUrl = "http://panel.test";
        Options.Silence.ThresholdSeconds = 20;
        Options.Incidents.FreshnessSeconds = 30;
        Options.Sites.Add(new SiteConfig { Id = "batman", Name = "Batman Kuyu Sahası", LinkType = LinkType.Cellular });
        Options.Alerting.Teams = new()
        {
            ["ag"] = ["ag@x.test"], ["saha"] = ["saha@x.test"], ["sistem"] = ["sistem@x.test"], ["uygulama"] = ["scada@x.test"],
        };
        tune?.Invoke(Options);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient();
        services.AddSingleton<IOptions<ServerOptions>>(Microsoft.Extensions.Options.Options.Create(Options));
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<IDbProviderConfigurator>(new SqliteProviderConfigurator(keeper));
        ServerApp.AddServices(services);
        services.AddSingleton<ILiveNotifier>(Notifier);
        services.AddSingleton<IEdgeProber>(Prober);
        services.AddSingleton<SilenceMonitor>();
        services.AddSingleton<AlertDispatcher>();
        provider = services.BuildServiceProvider();

        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<SahaNetDb>().Database.EnsureCreated();
        // Yapılandırmadaki saha kaydı (DatabaseInitializer'ın yaptığı işin aynısı)
        var db = scope.ServiceProvider.GetRequiredService<SahaNetDb>();
        foreach (var cfg in Options.Sites)
            db.Sites.Add(new SiteEntity { Id = cfg.Id, Name = cfg.Name, LinkType = cfg.LinkType, EdgeIp = cfg.EdgeIp });
        db.SaveChanges();
    }

    public T Service<T>() where T : notnull => provider.GetRequiredService<T>();
    public SilenceMonitor Silence => Service<SilenceMonitor>();
    public AlertDispatcher Dispatcher => Service<AlertDispatcher>();

    public async Task<IngestResult> IngestAsync(string certSite, SnapshotBatch batch, IPAddress? remote = null)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IngestService>().IngestAsync(certSite, batch, remote);
    }

    public Task<IngestResult> IngestAsync(string site, params Snapshot[] snapshots)
        => IngestAsync(site, TestData.Batch(site, snapshots));

    public async Task<T> QueryAsync<T>(Func<SahaNetDb, Task<T>> query)
    {
        await using var scope = provider.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<SahaNetDb>());
    }

    public async Task<List<IncidentEntity>> IncidentsAsync(string? siteId = null)
        => await QueryAsync(db => db.Incidents.AsNoTracking().Where(i => siteId == null || i.SiteId == siteId).OrderBy(i => i.Id).ToListAsync());

    public List<AlertMessage> DrainAlerts()
    {
        var list = new List<AlertMessage>();
        while (Queue.Reader.TryRead(out var m)) list.Add(m);
        return list;
    }

    public void Dispose()
    {
        provider.Dispose();
        keeper.Dispose();
    }
}

public static class TestData
{
    public static readonly Guid BootA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid BootB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static PingResult Ping(string target, bool ok, double rtt = 20)
        => new(target, 4, ok ? 4 : 0, ok ? rtt : null, ok ? rtt : null, ok ? rtt : null, ok ? 1 : null);

    public enum Condition { Healthy, WanDown, RouterDown }

    public static Snapshot Snap(string site, long seq, DateTimeOffset at, Condition condition = Condition.Healthy,
        Guid? boot = null, int interval = 5, DiscoveryResult? discovery = null, LinkType link = LinkType.Cellular)
    {
        var lanOk = condition != Condition.RouterDown;
        var wanOk = condition == Condition.Healthy;
        return new Snapshot(site, boot ?? BootA, seq, at, interval, link,
            Ping("10.1.0.1", lanOk, 2),
            [Ping("172.30.0.10", wanOk), Ping("172.30.0.53", wanOk)],
            [new DnsResult("merkez.sahanet.lab", wanOk, wanOk ? 10 : null, wanOk ? ["172.30.0.10"] : [], wanOk ? null : "timeout")],
            [new DeviceResult("plc", "Kuyu Başı PLC", DeviceKind.Plc, "10.1.1.11", null, Ping("10.1.1.11", lanOk), [new TcpResult(502, lanOk, 3, null)], null)],
            new UploadStatus(0, null, null),
            discovery, null);
    }

    public static SnapshotBatch Batch(string site, IEnumerable<Snapshot> snapshots, Guid? boot = null)
        => new(site, new AgentInfo("1.0.0", "Linux", "agent-" + site, boot ?? BootA, Harness.Start), snapshots.ToList());

    public static DiscoveryResult Discovery(DateTimeOffset at, params (string Ip, string? Known)[] hosts)
        => new(at, hosts.Select(h => new DiscoveredHost(h.Ip, "aa:bb:cc:00:00:01", "arp", h.Known)).ToList());
}

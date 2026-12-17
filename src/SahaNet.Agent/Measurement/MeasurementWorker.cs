using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SahaNet.Agent.Buffering;
using SahaNet.Agent.Discovery;
using SahaNet.Agent.Probes;
using SahaNet.Agent.Upload;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Agent.Measurement;

/// <summary>Her IntervalSeconds'ta tüm ölçümleri eşzamanlı çalıştırır, Snapshot üretir ve tampona yazar.</summary>
public sealed class MeasurementWorker(
    IOptions<AgentOptions> options, PingProbe ping, SnmpProbe snmp, IGatewayResolver gateway,
    DiscoveryService discovery, TracerouteProbe traceroute, ISnapshotBuffer buffer, UploadState upload,
    AgentInfo info, TimeProvider time, ILogger<MeasurementWorker> log) : BackgroundService
{
    private readonly AgentOptions _o = options.Value;
    private readonly TracerouteScheduler _traceSchedule = new(TimeSpan.FromSeconds(options.Value.Traceroute.IntervalSeconds));
    private DateTimeOffset? _lastDiscovery;
    private long _seq;
    private (SiteHealth Health, string Headline)? _lastDiagnosis;
    private bool _gatewayMissingLogged;
    // Keşif ve traceroute uzun sürebilir (ör. router kapalıyken 12 atlama x zaman aşımı); döngüyü bekletmemeleri için
    // arka planda çalışır, sonuçları bittikten sonraki ilk ölçüme eklenir.
    private Task<DiscoveryResult?>? _discoveryRun;
    private Task<TracerouteResult?>? _traceRun;
    private CancellationToken _stopping;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(_o.IntervalSeconds);
        // Döngü aralığı asla aşmamalı: aşarsa ölçüm atlanır ve merkez kesinti sırasında "ölçüm yok" (enerji kesintisi) sanar.
        var cycleTimeout = TimeSpan.FromSeconds(Math.Max(2, _o.IntervalSeconds - 0.5));
        _stopping = stoppingToken;
        using var timer = new PeriodicTimer(interval, time);
        log.LogInformation("Ajan başladı: saha {SiteId}, {Interval} sn aralık, {Devices} cihaz.", _o.SiteId, _o.IntervalSeconds, _o.Devices.Count);
        do
        {
            using var cycle = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            cycle.CancelAfter(cycleTimeout);
            try
            {
                await RunCycleAsync(cycle.Token);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Ölçüm döngüsü {Seconds} sn içinde bitmedi, bu döngü atlandı.", cycleTimeout.TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Ölçüm döngüsü beklenmeyen hata verdi.");
            }
        } while (await WaitNextAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitNextAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    internal async Task RunCycleAsync(CancellationToken ct)
    {
        var measuredAt = time.GetUtcNow();

        var gwTarget = _o.LanGateway.Equals("auto", StringComparison.OrdinalIgnoreCase) ? gateway.Resolve() : _o.LanGateway;
        if (gwTarget is null && !_gatewayMissingLogged)
        {
            log.LogWarning("Varsayılan ağ geçidi bulunamadı; yerel ağ geçidi ölçümü başarısız sayılacak.");
            _gatewayMissingLogged = true;
        }
        else if (gwTarget is not null) _gatewayMissingLogged = false;

        var lanTask = gwTarget is null
            ? Task.FromResult(new PingResult("auto", _o.Ping.Count, 0, null, null, null, null))
            : ping.RunAsync(gwTarget, _o.Ping, ct);
        var wanTasks = _o.WanTargets.Select(t => ping.RunAsync(t, _o.Ping, ct)).ToList();
        var dnsTasks = _o.DnsNames.Select(n => DnsProbe.RunAsync(n, _o.Ping.TimeoutMs, ct)).ToList();
        var deviceTasks = _o.Devices.Select(d => MeasureDeviceAsync(d, ct)).ToList();

        if (_o.Discovery.Enabled && _discoveryRun is null
            && (_lastDiscovery is null || measuredAt - _lastDiscovery >= TimeSpan.FromSeconds(_o.Discovery.IntervalSeconds)))
        {
            _lastDiscovery = measuredAt;
            _discoveryRun = DiscoverAsync(_stopping);
        }
        if (_o.Traceroute.Enabled && _traceRun is null && _traceSchedule.IsDue(measuredAt))
            _traceRun = TraceAsync(measuredAt, _stopping);

        await Task.WhenAll(lanTask, Task.WhenAll(wanTasks), Task.WhenAll(dnsTasks), Task.WhenAll(deviceTasks));

        var snapshot = new Snapshot(_o.SiteId, info.BootId, ++_seq, measuredAt, _o.IntervalSeconds, _o.LinkType,
            lanTask.Result, wanTasks.Select(t => t.Result).ToList(), dnsTasks.Select(t => t.Result).ToList(),
            deviceTasks.Select(t => t.Result).ToList(), upload.ToStatus(), TakeIfDone(ref _discoveryRun), TakeIfDone(ref _traceRun));

        var diagnosis = SiteDiagnoser.Diagnose(snapshot);
        LogDiagnosisChange(diagnosis);

        // WAN sorunsuzdan sorunluya geçtiyse traceroute sırasını beklemeden hemen başlar (sonucu sonraki ölçümde gelir)
        var wanProblem = diagnosis.Findings.Any(f => f.Code is FindingCode.WanDown or FindingCode.WanDegraded);
        if (_traceSchedule.ObserveWan(wanProblem) && _o.Traceroute.Enabled && _traceRun is null)
            _traceRun = TraceAsync(measuredAt, _stopping);

        try
        {
            buffer.Enqueue(snapshot);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Ölçüm tampona yazılamadı (seq {Seq}).", snapshot.Seq);
        }
    }

    private static T? TakeIfDone<T>(ref Task<T?>? run) where T : class
    {
        if (run is not { IsCompleted: true }) return null;
        var result = run.IsCompletedSuccessfully ? run.Result : null;
        run = null;
        return result;
    }

    private async Task<DeviceResult> MeasureDeviceAsync(DeviceOptions d, CancellationToken ct)
    {
        var pingTask = ping.RunAsync(d.Ip, _o.Ping, ct);
        var tcpTasks = d.TcpPorts.Select(p => TcpProbe.RunAsync(d.Ip, p, _o.Ping.TimeoutMs, ct)).ToList();
        var snmpTask = string.IsNullOrEmpty(d.SnmpCommunity) ? Task.FromResult<SnmpResult?>(null) : SnmpAsync(d, ct);
        await Task.WhenAll(pingTask, Task.WhenAll(tcpTasks), snmpTask);
        return new DeviceResult(d.Id, d.Name, d.Kind, d.Ip, d.Parent, pingTask.Result, tcpTasks.Select(t => t.Result).ToList(), snmpTask.Result);
    }

    private async Task<SnmpResult?> SnmpAsync(DeviceOptions d, CancellationToken ct) => await snmp.RunAsync(d, ct);

    private async Task<DiscoveryResult?> DiscoverAsync(CancellationToken ct)
    {
        try { return await discovery.RunAsync(_o.Discovery, _o.Devices, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Ağ keşfi başarısız: {Message}", ex.Message);
            return null;
        }
    }

    private async Task<TracerouteResult?> TraceAsync(DateTimeOffset now, CancellationToken ct)
    {
        _traceSchedule.MarkRun(now);
        try { return await traceroute.RunAsync(_o.Traceroute.Target, _o.Traceroute.MaxHops, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Traceroute başarısız: {Message}", ex.Message);
            return null;
        }
    }

    // Yalnız durum ya da başlık değişince yazılır; Windows Olay Günlüğü / journald'de görünür
    private void LogDiagnosisChange(Diagnosis diagnosis)
    {
        var current = (diagnosis.Health, diagnosis.Headline);
        if (_lastDiagnosis == current) return;
        _lastDiagnosis = current;
        var level = diagnosis.Health switch
        {
            SiteHealth.Critical => LogLevel.Error,
            SiteHealth.Degraded => LogLevel.Warning,
            _ => LogLevel.Information,
        };
        log.Log(level, "Saha durumu: {Health} - {Headline}", diagnosis.Health, diagnosis.Headline);
    }
}

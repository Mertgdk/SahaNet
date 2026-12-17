using System.Reflection;
using Microsoft.Extensions.Options;
using SahaNet.Agent;
using SahaNet.Agent.Buffering;
using SahaNet.Agent.Discovery;
using SahaNet.Agent.Measurement;
using SahaNet.Agent.Probes;
using SahaNet.Agent.Upload;
using SahaNet.Core.Contracts;

// Windows hizmetleri System32'de başlar; yapılandırma çalıştırılabilir dosyanın yanından aranır
var configPath = Environment.GetEnvironmentVariable("SAHANET_AGENT_CONFIG") is { Length: > 0 } fromEnv
    ? fromEnv
    : Path.Combine(AppContext.BaseDirectory, "sahanet-agent.json");

if (!File.Exists(configPath))
{
    Console.Error.WriteLine($"Ajan yapılandırma dosyası bulunamadı: {configPath}");
    Console.Error.WriteLine("SAHANET_AGENT_CONFIG ortam değişkeniyle dosya yolunu verin ya da sahanet-agent.json dosyasını çalıştırılabilir dosyanın yanına koyun.");
    return 1;
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.Configuration.AddJsonFile(configPath, optional: false, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables(prefix: "SAHANET_");

// GeÃ§ersiz yapÄ±landÄ±rma iÃ§in yÄ±ÄŸÄ±n izi yerine okunur bir hata listesi yazÄ±lÄ±r
var validation = new AgentOptionsValidator().Validate(null, builder.Configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new AgentOptions());
if (validation.Failed)
{
    Console.Error.WriteLine($"Ajan yapÄ±landÄ±rmasÄ± geÃ§ersiz ({configPath}):");
    foreach (var failure in validation.Failures) Console.Error.WriteLine($"  - {failure}");
    return 1;
}

builder.Services.AddWindowsService(o => o.ServiceName = "SahaNetAgent");
builder.Services.AddSystemd();

builder.Services.AddSingleton<IValidateOptions<AgentOptions>, AgentOptionsValidator>();
builder.Services.AddOptions<AgentOptions>().Bind(builder.Configuration.GetSection(AgentOptions.SectionName)).ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp =>
{
    var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
    return new AgentInfo(version.Split('+')[0], System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        Environment.MachineName, Guid.NewGuid(), sp.GetRequiredService<TimeProvider>().GetUtcNow());
});

builder.Services.AddSingleton<IPingTransport, SystemPingTransport>();
builder.Services.AddSingleton<IGatewayResolver, SystemGatewayResolver>();
builder.Services.AddSingleton<IArpReader>(_ => ArpReaderFactory.Create());
builder.Services.AddSingleton<PingProbe>();
builder.Services.AddSingleton<TracerouteProbe>();
builder.Services.AddSingleton(sp =>
    new SnmpProbe(sp.GetRequiredService<TimeProvider>(), Math.Max(2000, sp.GetRequiredService<IOptions<AgentOptions>>().Value.Ping.TimeoutMs * 2)));
builder.Services.AddSingleton<DiscoveryService>();

builder.Services.AddSingleton<ISnapshotBuffer>(sp =>
{
    var o = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
    return new SqliteSnapshotBuffer(o.Buffer.Path, o.Buffer.MaxRows, sp.GetRequiredService<ILogger<SqliteSnapshotBuffer>>());
});
builder.Services.AddSingleton<UploadState>();
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
    return MtlsHttpClientFactory.Create(o.Server);
});
builder.Services.AddSingleton(sp => new SnapshotUploader(
    sp.GetRequiredService<ISnapshotBuffer>(), sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<UploadState>(),
    sp.GetRequiredService<IOptions<AgentOptions>>().Value, sp.GetRequiredService<AgentInfo>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<SnapshotUploader>>()));

builder.Services.AddHostedService<MeasurementWorker>();
builder.Services.AddHostedService<UploadWorker>();

try
{
    using var host = builder.Build();
    await host.RunAsync();
    return 0;
}
catch (OptionsValidationException ex)
{
    Console.Error.WriteLine($"Ajan yapılandırması geçersiz ({configPath}):");
    foreach (var failure in ex.Failures) Console.Error.WriteLine($"  - {failure}");
    return 1;
}
catch (CertificateLoadException ex)
{
    Console.Error.WriteLine($"Ajan başlatılamadı: {ex.Message}");
    return 1;
}

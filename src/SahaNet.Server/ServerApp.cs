using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.EntityFrameworkCore;
using SahaNet.Server.Api;
using SahaNet.Server.Data;
using SahaNet.Server.Hubs;
using SahaNet.Server.Security;
using SahaNet.Server.Services;

namespace SahaNet.Server;

public static class ServerApp
{
    /// <summary>Sunucuyu kurar. <paramref name="configure"/> testlerin yapılandırma ve servisleri ezmesi içindir.</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.Configure<ServerOptions>(builder.Configuration.GetSection(ServerOptions.Section));

        AddServices(builder.Services);
        builder.Services.AddSingleton<IDbProviderConfigurator, NpgsqlProviderConfigurator>();
        builder.Services.AddSingleton<IEdgeProber, PingEdgeProber>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHostedService<DatabaseInitializer>(); // diğer arka plan servislerinden önce
        builder.Services.AddHostedService<SilenceMonitor>(sp => sp.GetRequiredService<SilenceMonitor>());
        builder.Services.AddSingleton<SilenceMonitor>();
        builder.Services.AddHostedService<AlertDispatcher>(sp => sp.GetRequiredService<AlertDispatcher>());
        builder.Services.AddSingleton<AlertDispatcher>();
        builder.Services.AddHostedService<RetentionService>();

        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddHttpClient("telegram", c => c.Timeout = TimeSpan.FromSeconds(10));
        builder.Services.AddSignalR().AddJsonProtocol(o =>
        {
            o.PayloadSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
            o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        configure?.Invoke(builder);

        var options = builder.Configuration.GetSection(ServerOptions.Section).Get<ServerOptions>() ?? new ServerOptions();
        ConfigureKestrel(builder, options);

        var app = builder.Build();
        MapPipeline(app, options);
        return app;
    }

    /// <summary>Veritabanı sağlayıcısından bağımsız servisler (testler de bunu kullanır).</summary>
    public static void AddServices(IServiceCollection services)
    {
        services.AddDbContext<SahaNetDb>((sp, o) => sp.GetRequiredService<IDbProviderConfigurator>().Configure(o));
        services.AddSingleton<SiteLocks>();
        services.AddSingleton<IncidentCounters>();
        services.AddSingleton<AlertQueue>();
        services.AddSingleton<AlertComposer>();
        services.AddSingleton<ILiveNotifier, LiveNotifier>();
        services.AddScoped<IncidentService>();
        services.AddScoped<IncidentEngine>();
        services.AddScoped<IngestService>();
    }

    private static void ConfigureKestrel(WebApplicationBuilder builder, ServerOptions options)
    {
        var tls = options.Tls;
        if (string.IsNullOrWhiteSpace(tls.ServerCertificate) || string.IsNullOrWhiteSpace(tls.CaCertificate))
            throw new InvalidOperationException("SahaNet:Tls:ServerCertificate ve SahaNet:Tls:CaCertificate tanımlı olmalı.");
        if (!File.Exists(tls.ServerCertificate) || !File.Exists(tls.CaCertificate))
            throw new FileNotFoundException(
                $"Sertifika dosyası bulunamadı ({tls.ServerCertificate} / {tls.CaCertificate}); önce SahaNet.CertGen init çalıştırın.");

        var serverCert = X509CertificateLoader.LoadPkcs12FromFile(tls.ServerCertificate,
            string.IsNullOrEmpty(tls.ServerCertificatePassword) ? null : tls.ServerCertificatePassword);
        var validator = new AgentCertificateValidator(X509CertificateLoader.LoadCertificateFromFile(tls.CaCertificate));

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenAnyIP(options.PanelPort);
            k.ListenAnyIP(options.AgentPort, listen => listen.UseHttps(https =>
            {
                https.ServerCertificate = serverCert;
                https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                https.CheckCertificateRevocation = false;
                https.ClientCertificateValidation = (cert, _, _) => validator.Validate(cert);
            }));
        });
    }

    private static void MapPipeline(WebApplication app, ServerOptions options)
    {
        // Uç ayrımı Host başlığına değil bağlantının yerel portuna göre yapılır (Docker port eşlemesinde Host dış portu taşır)
        app.Use(async (http, next) =>
        {
            var onAgentPort = http.Connection.LocalPort == options.AgentPort;
            var isAgentPath = http.Request.Path.Equals(AgentApi.SnapshotsPath, StringComparison.OrdinalIgnoreCase);
            var allowed = onAgentPort
                ? isAgentPath && HttpMethods.IsPost(http.Request.Method)
                : !http.Request.Path.StartsWithSegments("/api/agent", StringComparison.OrdinalIgnoreCase);
            if (!allowed)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next();
        });

        app.UseDefaultFiles();
        app.UseStaticFiles();

        AgentApi.Map(app);
        PanelApi.Map(app);
        app.MapHub<LiveHub>("/hubs/live");

        // Bilinmeyen API yolları SPA'ya düşmez
        app.Map("/api/{**rest}", () => Results.NotFound());
        app.MapFallbackToFile("index.html");
    }
}

public partial class Program;

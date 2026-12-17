using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using SahaNet.Core;
using SahaNet.Core.Contracts;
using SahaNet.Server.Services;

namespace SahaNet.Server.Api;

public static class AgentApi
{
    public const string SnapshotsPath = "/api/agent/v1/snapshots";

    public static void Map(WebApplication app)
    {
        app.MapPost(SnapshotsPath, async (HttpContext http, IngestService ingest, TimeProvider time) =>
        {
            var cert = http.Connection.ClientCertificate ?? await http.Connection.GetClientCertificateAsync(http.RequestAborted);
            if (cert is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var siteId = cert.GetNameInfo(X509NameType.SimpleName, false);

            SnapshotBatch? batch;
            try { batch = await JsonSerializer.DeserializeAsync<SnapshotBatch>(http.Request.Body, SahaNetJson.Options, http.RequestAborted); }
            catch (JsonException) { return Results.BadRequest(new { error = "Geçersiz JSON." }); }
            if (batch?.Agent is null || batch.Snapshots is null || string.IsNullOrEmpty(batch.SiteId))
                return Results.BadRequest(new { error = "Eksik alan." });

            var result = await ingest.IngestAsync(siteId, batch, http.Connection.RemoteIpAddress, http.RequestAborted);
            return result.Status == IngestStatus.Forbidden
                ? Results.Json(new { error = "Sertifika CN'i ile saha kimliği uyuşmuyor." }, statusCode: StatusCodes.Status403Forbidden)
                : Results.Json(new IngestResponse(result.Accepted, result.Duplicates, time.GetUtcNow()), SahaNetJson.Options);
        });
    }
}

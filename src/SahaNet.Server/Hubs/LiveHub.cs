using Microsoft.AspNetCore.SignalR;
using SahaNet.Server.Api;

namespace SahaNet.Server.Hubs;

/// <summary>Panel için canlı akış: sunucudan istemciye siteUpdated ve incidentChanged.</summary>
public sealed class LiveHub : Hub;

public interface ILiveNotifier
{
    Task SiteUpdatedAsync(SiteSummary site);
    Task IncidentChangedAsync(IncidentView incident);
}

public sealed class LiveNotifier(IHubContext<LiveHub> hub, ILogger<LiveNotifier> log) : ILiveNotifier
{
    public Task SiteUpdatedAsync(SiteSummary site) => SendAsync("siteUpdated", site);
    public Task IncidentChangedAsync(IncidentView incident) => SendAsync("incidentChanged", incident);

    // Panel erişilemese de ana akış bozulmaz
    private async Task SendAsync(string method, object payload)
    {
        try { await hub.Clients.All.SendAsync(method, payload); }
        catch (Exception ex) { log.LogWarning(ex, "SignalR bildirimi gönderilemedi ({Method})", method); }
    }
}

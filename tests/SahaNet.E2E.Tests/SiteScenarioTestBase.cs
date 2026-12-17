using System.Text.Json.Nodes;

namespace SahaNet.E2E.Tests;

/// <summary>
/// Her test: normal senaryo + sağlıklı bekle, gövde, sonda yine normal (try/finally).
/// </summary>
public abstract class SiteScenarioTestBase
{
    protected const int DetectSec = 90;
    protected const int RecoverSec = 90;

    protected static Task ScenarioAsync(string scenario, string site) => Lab.ScenarioAsync(scenario, site);

    protected static async Task EnsureNormalAsync(string site)
    {
        await Lab.ScenarioAsync("normal", site);
        await Lab.WaitSiteReadyAsync(site);
    }

    protected static async Task RunAsync(string site, Func<Task> body, Func<Task>? extraCleanup = null)
    {
        await EnsureNormalAsync(site);
        Exception? bodyFailure = null;
        try { await body(); }
        catch (Exception ex) { bodyFailure = ex; throw; }
        finally
        {
            try
            {
                if (extraCleanup is not null)
                {
                    try { await extraCleanup(); } catch { /* temizlik en iyi çabayla */ }
                }
                await EnsureNormalAsync(site);
            }
            catch when (bodyFailure is not null)
            {
                // asıl hata önde kalsın
            }
        }
    }

    /// <summary>Yeni (baseId sonrası) bir olay, koşulu sağlayana dek bekler ve düğümü döndürür.</summary>
    protected static async Task<JsonNode> WaitIncidentAsync(string site, long baseId, Func<JsonNode, bool> predicate, int timeoutSec, string describe)
    {
        JsonNode? found = null;
        await Lab.WaitUntilAsync(async () =>
        {
            var list = await Lab.NewIncidentsAsync(site, baseId);
            found = list.FirstOrDefault(predicate);
            return Probe.Of(found is not null, new JsonArray(list.Select(i => (JsonNode?)i.DeepClone()).ToArray()));
        }, TimeSpan.FromSeconds(timeoutSec), $"{site}: {describe}");
        return found!;
    }

    protected static bool OpenCode(JsonNode i, string code) => i.Str("code") == code && i.IsOpen();

    protected static async Task<JsonNode> WaitResolvedAsync(string site, long id, int timeoutSec, string describe)
    {
        JsonNode? found = null;
        await Lab.WaitUntilAsync(async () =>
        {
            found = (await Lab.IncidentsAsync(site)).FirstOrDefault(i => i.Id() == id);
            return Probe.Of(found is not null && !found.IsOpen(), found);
        }, TimeSpan.FromSeconds(timeoutSec), $"{site}: {describe}");
        return found!;
    }

    protected static string Dump(IEnumerable<JsonNode> nodes) =>
        new JsonArray(nodes.Select(n => (JsonNode?)n.DeepClone()).ToArray()).ToJsonString();
}

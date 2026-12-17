using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace SahaNet.E2E.Tests;

/// <summary>Bir yoklama sonucu: koşul sağlandı mı + zaman aşımında raporlanacak son gözlem.</summary>
public sealed record Probe(bool Ok, string Observed)
{
    public static Probe Of(bool ok, object? observed) =>
        new(ok, observed switch { null => "(yok)", JsonNode n => n.ToJsonString(), _ => observed.ToString() ?? "" });
}

/// <summary>Canlı Docker laboratuvarına (panel API, Mailpit, senaryo betiği) erişim yardımcıları.</summary>
public static class Lab
{
    public const string PanelUrl = "http://localhost:8088";
    public const string MailUrl = "http://localhost:8025";
    public static readonly string[] DockerSites = ["batman", "adiyaman", "karadeniz"];

    public static readonly string RepoRoot = FindRepoRoot();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SahaNet.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("SahaNet.slnx bulunamadı (depo kökü).");
    }

    private static string BashPath()
    {
        var env = Environment.GetEnvironmentVariable("SAHANET_BASH");
        if (!string.IsNullOrEmpty(env)) return env;
        if (OperatingSystem.IsWindows())
        {
            // PATH'te WSL'in bash.exe'si Git Bash'ten önce gelebilir; Git'inkini tercih et
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") })
            {
                if (root is null) continue;
                var p = Path.Combine(root, "Git", "bin", "bash.exe");
                if (File.Exists(p)) return p;
            }
        }
        return "bash";
    }

    // ---- senaryo betiği ----

    public static async Task<string> ScenarioAsync(string scenario, string site, bool allowFailure = false)
    {
        var psi = new ProcessStartInfo(BashPath())
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("scripts/senaryo.sh");
        psi.ArgumentList.Add(scenario);
        psi.ArgumentList.Add(site);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("bash başlatılamadı");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            proc.Kill(true);
            throw new TimeoutException($"senaryo.sh {scenario} {site} 4 dk içinde bitmedi");
        }
        var text = await outTask + await errTask;
        if (proc.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException($"senaryo.sh {scenario} {site} çıkış kodu {proc.ExitCode}:\n{text}");
        return text;
    }

    // ---- panel API ----

    public static async Task<JsonNode> GetJsonAsync(string baseUrl, string path)
    {
        var text = await Http.GetStringAsync(baseUrl + path);
        return JsonNode.Parse(text) ?? throw new InvalidOperationException($"boş JSON: {path}");
    }

    public static async Task<JsonNode> SiteAsync(string id) => await GetJsonAsync(PanelUrl, $"/api/sites/{id}");

    public static async Task<JsonArray> SitesAsync() => (await GetJsonAsync(PanelUrl, "/api/sites")).AsArray();

    public static async Task<List<JsonNode>> IncidentsAsync(string? siteId = null, bool openOnly = false)
    {
        var q = $"/api/incidents?status={(openOnly ? "open" : "all")}&limit=500";
        if (siteId is not null) q += $"&siteId={siteId}";
        return (await GetJsonAsync(PanelUrl, q)).AsArray().Select(n => n!).ToList();
    }

    /// <summary>Şu ana kadarki en büyük olay kimliği; sonradan açılanları ayırt etmek için.</summary>
    public static async Task<long> MaxIncidentIdAsync()
    {
        var all = await IncidentsAsync();
        return all.Count == 0 ? 0 : all.Max(i => i.Id());
    }

    public static async Task<List<JsonNode>> NewIncidentsAsync(string siteId, long baseId) =>
        (await IncidentsAsync(siteId)).Where(i => i.Id() > baseId).OrderBy(i => i.Id()).ToList();

    public static async Task<JsonArray> MetricsAsync(string siteId, int minutes) =>
        (await GetJsonAsync(PanelUrl, $"/api/sites/{siteId}/metrics?minutes={minutes}")).AsArray();

    // ---- bekleme ----

    /// <summary>Koşul sağlanana dek saniyede bir yoklar; süre dolarsa son gözlenen JSON ile başarısız olur.</summary>
    public static async Task<string> WaitUntilAsync(Func<Task<Probe>> condition, TimeSpan timeout, string describe)
    {
        var deadline = DateTime.UtcNow + timeout;
        var last = "(hiç gözlem yok)";
        while (true)
        {
            try
            {
                var p = await condition();
                last = p.Observed;
                if (p.Ok) return last;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                last = $"yoklama hatası: {ex.GetType().Name}: {ex.Message}";
            }
            if (DateTime.UtcNow >= deadline)
                Assert.Fail($"Zaman aşımı ({timeout.TotalSeconds:0} sn): {describe}\nSon gözlem: {last}");
            await Task.Delay(1000);
        }
    }

    /// <summary>Saha sağlıklı (Ok) ve açık olayların hepsi Info.</summary>
    public static async Task<Probe> SiteReadyAsync(string id)
    {
        var site = await SiteAsync(id);
        var open = await IncidentsAsync(id, openOnly: true);
        var ok = site["health"]?.GetValue<string>() == "Ok" && open.All(i => i.Str("severity") == "Info");
        return Probe.Of(ok, new JsonObject { ["health"] = site["health"]?.DeepClone(), ["headline"] = site["headline"]?.DeepClone(), ["open"] = new JsonArray(open.Select(i => (JsonNode?)i.DeepClone()).ToArray()) });
    }

    public static Task WaitSiteReadyAsync(string id, int timeoutSec = 150) =>
        WaitUntilAsync(() => SiteReadyAsync(id), TimeSpan.FromSeconds(timeoutSec), $"{id} sağlıklı (Ok) ve açık olay yok (Info hariç)");

    // ---- Mailpit ----

    public static async Task DeleteMailsAsync()
    {
        using var resp = await Http.DeleteAsync(MailUrl + "/api/v1/messages");
        resp.EnsureSuccessStatusCode();
    }

    public static async Task<List<JsonNode>> MailsAsync() =>
        (await GetJsonAsync(MailUrl, "/api/v1/messages?limit=500"))["messages"]!.AsArray().Select(m => m!).ToList();

    public static async Task<string> MailBodyAsync(string id) =>
        (await GetJsonAsync(MailUrl, $"/api/v1/message/{id}"))["Text"]?.GetValue<string>() ?? "";
}

public static class JsonExt
{
    public static long Id(this JsonNode n) => n["id"]!.GetValue<long>();
    public static string? Str(this JsonNode n, string key) => n[key]?.GetValue<string>();
    public static bool IsOpen(this JsonNode n) => n["resolvedAt"] is null;
    public static IEnumerable<string> Strings(this JsonNode n, string key) =>
        n[key]?.AsArray().Select(x => x!.GetValue<string>()) ?? [];
}

using System.Globalization;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;
using SahaNet.Server.Data;

namespace SahaNet.Server.Services;

public enum AlertKind { Opened, Resolved, Confirmed }

/// <summary>Gönderilmeyi bekleyen bildirim; alıcılar ekip kodlarından çözülür.</summary>
public sealed record AlertMessage(int IncidentId, AlertKind Kind, IReadOnlyList<string> Teams, string Subject, string Body);

/// <summary>Bildirim kuyruğu: ingest yalnız yazar, arka plan gönderici okur (ana akış bloklanmaz).</summary>
public sealed class AlertQueue
{
    private readonly Channel<AlertMessage> channel = Channel.CreateUnbounded<AlertMessage>();
    public ChannelReader<AlertMessage> Reader => channel.Reader;
    public void Enqueue(AlertMessage message) => channel.Writer.TryWrite(message);
}

/// <summary>Bildirim konusu ve gövdesini üretir (TASARIM.md bölüm 8).</summary>
public sealed class AlertComposer(IOptions<ServerOptions> options)
{
    private static readonly TimeZoneInfo Istanbul = FindIstanbul();

    public AlertMessage Compose(AlertKind kind, IncidentEntity inc, string siteName, DateTime nowUtc)
    {
        var teams = new List<string> { inc.Team };
        string subject;
        switch (kind)
        {
            case AlertKind.Opened:
                subject = $"[SahaNet] {SeverityLabel(inc.Severity)} | {siteName} | {inc.Title}";
                break;
            case AlertKind.Resolved:
                subject = $"[SahaNet] ÇÖZÜLDÜ | {siteName} | {inc.Title} (süre {FormatDuration(DurationOf(inc, nowUtc))})";
                break;
            default:
                subject = $"[SahaNet] ÇÖZÜLDÜ | {siteName} | {inc.Title} | Kök neden: {inc.ConfirmedTitle}";
                if (Enum.TryParse<OutageCause>(inc.ConfirmedCause, out var cause) && Enum.IsDefined(cause))
                {
                    var causeTeam = Playbook.TeamFor(cause);
                    if (!teams.Contains(causeTeam)) teams.Add(causeTeam);
                }
                break;
        }
        return new AlertMessage(inc.Id, kind, teams, subject, Body(kind, inc, siteName, nowUtc));
    }

    private string Body(AlertKind kind, IncidentEntity inc, string siteName, DateTime nowUtc)
    {
        var lines = new List<string>
        {
            $"Saha: {siteName} ({inc.SiteId})",
            $"Olay: {inc.Title}",
            $"Ayrıntı: {inc.Detail}",
        };
        string action;
        if (kind == AlertKind.Confirmed && Enum.TryParse<OutageCause>(inc.ConfirmedCause, out var cause) && Enum.IsDefined(cause))
        {
            lines.Add($"Doğrulanan kök neden: {inc.ConfirmedTitle}");
            lines.Add($"Doğrulama ayrıntısı: {inc.ConfirmedExplanation}");
            lines.Add($"Kesinti süresi: {FormatDuration(DurationOf(inc, nowUtc))}");
            action = Playbook.ActionFor(cause);
        }
        else
        {
            if (kind == AlertKind.Resolved) lines.Add($"Süre: {FormatDuration(DurationOf(inc, nowUtc))}");
            action = Playbook.ActionFor(inc.Code);
        }
        lines.Add($"Sorumlu ekip: {Playbook.TeamName(inc.Team)}");
        lines.Add($"Önerilen aksiyon: {action}");
        lines.Add($"Zaman: {FormatLocal(nowUtc)} (Europe/Istanbul)");
        lines.Add($"Panel: {options.Value.PublicPanelUrl.TrimEnd('/')}/#/saha/{inc.SiteId}");
        return string.Join("\n", lines);
    }

    public static string SeverityLabel(Severity s) => s switch
    {
        Severity.Critical => "KRİTİK",
        Severity.Warning => "UYARI",
        _ => "BİLGİ",
    };

    private static TimeSpan DurationOf(IncidentEntity inc, DateTime nowUtc)
        => (inc.ResolvedAt ?? nowUtc) - inc.OpenedAt;

    public static string FormatDuration(TimeSpan span)
    {
        var total = (long)Math.Round(Math.Max(span.TotalSeconds, 0), MidpointRounding.AwayFromZero);
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        if (h > 0) return $"{h.ToString(CultureInfo.InvariantCulture)} sa {m.ToString(CultureInfo.InvariantCulture)} dk";
        if (m > 0) return $"{m.ToString(CultureInfo.InvariantCulture)} dk {s.ToString(CultureInfo.InvariantCulture)} sn";
        return $"{s.ToString(CultureInfo.InvariantCulture)} sn";
    }

    public static string FormatLocal(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), Istanbul);
        return local.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
    }

    // Saat dilimi veritabanı yoksa (ör. küçük konteyner imajı) sabit +03:00 kullanılır; Türkiye'de yaz saati yok
    private static TimeZoneInfo FindIstanbul()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("Europe/Istanbul", TimeSpan.FromHours(3), "Türkiye", "Türkiye");
        }
    }
}

/// <summary>Ekip kodlarından alıcıları çözer (Alerting:Teams, Alerting:Telegram:ChatIds).</summary>
public static class AlertRouting
{
    public static IReadOnlyList<string> Emails(AlertingOptions alerting, IEnumerable<string> teams)
        => teams.SelectMany(t => alerting.Teams.TryGetValue(t, out var list) ? list : [])
            .Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static IReadOnlyList<string> ChatIds(AlertingOptions alerting, IEnumerable<string> teams)
        => teams.SelectMany(t => alerting.Telegram.ChatIds.TryGetValue(t, out var ids)
                ? ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [])
            .Distinct(StringComparer.Ordinal).ToList();
}

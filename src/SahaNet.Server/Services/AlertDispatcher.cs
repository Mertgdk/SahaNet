using System.Net.Http.Json;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using SahaNet.Server.Data;

namespace SahaNet.Server.Services;

/// <summary>
/// Kuyruktaki bildirimleri SMTP ve Telegram ile gönderir. Hatalar günlüğe ve alert_log'a yazılır;
/// ana akış (ingest) asla beklemez ya da bozulmaz.
/// </summary>
public sealed class AlertDispatcher(
    AlertQueue queue, IOptions<ServerOptions> options, IServiceScopeFactory scopes,
    IHttpClientFactory httpFactory, TimeProvider time, ILogger<AlertDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try { await SendAsync(message, stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Bildirim işlenemedi: {Subject}", message.Subject);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Bir bildirimi tüm kanallara gönderir ve sonucu alert_log'a yazar.</summary>
    public async Task SendAsync(AlertMessage message, CancellationToken ct)
    {
        var alerting = options.Value.Alerting;
        var results = new List<(string Channel, string Recipient, string? Error)>();

        var emails = AlertRouting.Emails(alerting, message.Teams);
        if (alerting.Smtp.Enabled && emails.Count > 0)
        {
            var error = await TrySendMailAsync(alerting.Smtp, emails, message, ct);
            results.AddRange(emails.Select(e => ("smtp", e, error)));
        }

        if (!string.IsNullOrWhiteSpace(alerting.Telegram.BotToken))
        {
            foreach (var chatId in AlertRouting.ChatIds(alerting, message.Teams))
                results.Add(("telegram", chatId, await TrySendTelegramAsync(alerting.Telegram.BotToken, chatId, message, ct)));
        }

        if (results.Count == 0)
        {
            log.LogWarning("Bildirim için alıcı yok ya da kanal kapalı: {Subject}", message.Subject);
            return;
        }

        foreach (var r in results.Where(r => r.Error is not null))
            log.LogWarning("Bildirim gönderilemedi ({Channel} {Recipient}): {Error}", r.Channel, r.Recipient, r.Error);

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SahaNetDb>();
            var now = time.GetUtcNow().UtcDateTime;
            foreach (var (channel, recipient, error) in results)
                db.AlertLog.Add(new AlertLogEntity
                {
                    IncidentId = message.IncidentId,
                    Kind = message.Kind.ToString().ToLowerInvariant(),
                    Channel = channel,
                    Recipient = recipient,
                    SentAt = now,
                    Success = error is null,
                    Error = error,
                });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "alert_log yazılamadı");
        }
    }

    private async Task<string?> TrySendMailAsync(SmtpOptions smtp, IReadOnlyList<string> recipients, AlertMessage message, CancellationToken ct)
    {
        try
        {
            var mime = new MimeMessage();
            mime.From.Add(MailboxAddress.Parse(smtp.From));
            foreach (var r in recipients) mime.To.Add(MailboxAddress.Parse(r));
            mime.Subject = message.Subject;
            mime.Body = new TextPart("plain") { Text = message.Body };

            using var client = new SmtpClient { Timeout = 10_000 };
            await client.ConnectAsync(smtp.Host, smtp.Port, smtp.UseSsl ? SecureSocketOptions.Auto : SecureSocketOptions.None, ct);
            if (!string.IsNullOrEmpty(smtp.User)) await client.AuthenticateAsync(smtp.User, smtp.Password ?? "", ct);
            await client.SendAsync(mime, ct);
            await client.DisconnectAsync(true, ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ex.Message;
        }
    }

    private async Task<string?> TrySendTelegramAsync(string token, string chatId, AlertMessage message, CancellationToken ct)
    {
        try
        {
            using var http = httpFactory.CreateClient("telegram");
            using var response = await http.PostAsJsonAsync($"https://api.telegram.org/bot{token}/sendMessage",
                new { chat_id = chatId, text = $"{message.Subject}\n\n{message.Body}" }, ct);
            return response.IsSuccessStatusCode ? null : $"HTTP {(int)response.StatusCode}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // İstisna iletisi istek adresini (bot belirteci) içerebilir; yalnız türü yazılır
            return ex.GetType().Name;
        }
    }
}

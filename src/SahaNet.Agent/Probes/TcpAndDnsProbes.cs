using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Probes;

public static class TcpProbe
{
    public static async Task<TcpResult> RunAsync(string ip, int port, int timeoutMs, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Parse(ip), port, timeout.Token);
            return new TcpResult(port, true, Math.Round(sw.Elapsed.TotalMilliseconds, 2), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new TcpResult(port, false, null, "Zaman aşımı");
        }
        catch (SocketException ex)
        {
            return new TcpResult(port, false, null, ex.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => "Bağlantı reddedildi",
                SocketError.TimedOut => "Zaman aşımı",
                SocketError.HostUnreachable or SocketError.NetworkUnreachable => "Ağa ulaşılamıyor",
                _ => "Bağlantı kurulamadı",
            });
        }
    }
}

public static class DnsProbe
{
    public static async Task<DnsResult> RunAsync(string name, int timeoutMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(name, ct).WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct);
            var list = addresses.Select(a => a.ToString()).ToList();
            return list.Count == 0
                ? new DnsResult(name, false, Math.Round(sw.Elapsed.TotalMilliseconds, 2), [], "Kayıt bulunamadı")
                : new DnsResult(name, true, Math.Round(sw.Elapsed.TotalMilliseconds, 2), list, null);
        }
        catch (TimeoutException)
        {
            return new DnsResult(name, false, null, [], "Zaman aşımı");
        }
        catch (SocketException ex)
        {
            return new DnsResult(name, false, null, [],
                ex.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData ? "Ad bulunamadı" : "DNS sorgusu başarısız");
        }
    }
}

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SahaNet.Agent.Probes;

public interface IGatewayResolver
{
    /// <summary>Varsayılan IPv4 ağ geçidi; bulunamazsa null.</summary>
    string? Resolve();
}

public sealed class SystemGatewayResolver : IGatewayResolver
{
    public string? Resolve()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .OrderBy(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 ? 0 : 1)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))
                ?.ToString();
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }
}

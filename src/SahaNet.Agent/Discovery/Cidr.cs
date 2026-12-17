using System.Buffers.Binary;
using System.Globalization;
using System.Net;

namespace SahaNet.Agent.Discovery;

/// <summary>IPv4 CIDR bloğu: ayrıştırma, kapsama kontrolü ve host adreslerini genişletme.</summary>
public readonly record struct Cidr(uint Network, int Prefix)
{
    /// <summary>Çok büyük ağların yanlışlıkla taranmasını önler.</summary>
    public const int MinPrefix = 16;

    public uint Mask => Prefix == 0 ? 0 : uint.MaxValue << (32 - Prefix);
    public uint Broadcast => Network | ~Mask;

    public static bool TryParse(string? text, out Cidr cidr)
    {
        cidr = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('/');
        if (parts.Length != 2) return false;
        if (!IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
            || parts[0].Count(c => c == '.') != 3) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix)
            || prefix < MinPrefix || prefix > 32) return false;
        var mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        cidr = new Cidr(ToUInt(ip) & mask, prefix);
        return true;
    }

    public static Cidr Parse(string text) =>
        TryParse(text, out var c) ? c : throw new FormatException($"Geçersiz CIDR: \"{text}\".");

    public bool Contains(IPAddress ip) =>
        ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && (ToUInt(ip) & Mask) == Network;

    /// <summary>Kullanılabilir host adresleri: /31 ve /32 hariç ağ ve yayın adresi çıkarılır.</summary>
    public IEnumerable<IPAddress> Hosts()
    {
        if (Prefix >= 31)
        {
            for (var a = (ulong)Network; a <= Broadcast; a++) yield return FromUInt((uint)a);
            yield break;
        }
        for (var a = (ulong)Network + 1; a < Broadcast; a++) yield return FromUInt((uint)a);
    }

    public static List<IPAddress> Expand(string cidr) => [.. Parse(cidr).Hosts()];

    public static uint ToUInt(IPAddress ip) => BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());

    public static IPAddress FromUInt(uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        return new IPAddress(b);
    }
}

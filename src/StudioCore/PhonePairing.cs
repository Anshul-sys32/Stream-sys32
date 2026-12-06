using System.Net;
using System.Net.Sockets;

namespace StreamSys32.Studio;

/// <summary>Validates the three-line Android pairing payload without retaining or logging it.</summary>
public static class PhonePairing
{
    public static bool TryParse(string? payload, out string address, out string fingerprint, out string token)
    {
        address = fingerprint = token = "";
        if (payload is null || payload.Length > 512) return false;
        var lines = payload.Replace("\r\n", "\n").Trim().Split('\n');
        if (lines.Length != 3) return false;
        var endpoint = lines[0].Trim();
        var host = endpoint.Split(':');
        if (host.Length != 2 || host[1] != "9443") return false;
        var octets = host[0].Split('.');
        if (octets.Length != 4 || octets.Any(o => o.Length is < 1 or > 3 || o.Any(c => !char.IsAsciiDigit(c)) ||
            !byte.TryParse(o, out _) || (o.Length > 1 && o[0] == '0'))) return false;
        if (!IPAddress.TryParse(host[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        if (!(b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168))) return false;
        var pin = lines[1].Trim().Replace(":", "");
        var secret = lines[2].Trim();
        if (pin.Length != 64 || pin.Any(c => !Uri.IsHexDigit(c))) return false;
        if (secret.Length is < 40 or > 64 || secret.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_' && c != '=')) return false;
        address = endpoint; fingerprint = pin; token = secret;
        return true;
    }
}

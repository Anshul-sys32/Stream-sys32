using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace StreamSys32.Desktop;

internal static class GameProtection
{
    [DllImport("iphlpapi.dll", ExactSpelling=true)]
    private static extern uint GetBestInterfaceEx(byte[] destination, out uint bestIndex);
    private static NetworkInterface? Find(AdapterChoice choice) =>
        NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.GetIPProperties().GetIPv4Properties()?.Index == choice.Index &&
            n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(choice.Address)));
    internal static (bool Up,long Tx,long Rx) Read(AdapterChoice choice)
    {
        var nic=Find(choice);
        if(nic is null || nic.OperationalStatus!=OperationalStatus.Up) return (false,0,0);
        var stats=nic.GetIPStatistics();
        return (true,stats.BytesSent,stats.BytesReceived);
    }
    private static uint Best(IPAddress ip,out uint index)
    {
        // Native SOCKADDR_IN and SOCKADDR_IN6: address family is host order; address bytes are network order.
        bool v6=ip.AddressFamily==AddressFamily.InterNetworkV6;
        byte[] address=new byte[v6?28:16];
        BitConverter.GetBytes((ushort)ip.AddressFamily).CopyTo(address,0);
        ip.GetAddressBytes().CopyTo(address,v6?8:4);
        return GetBestInterfaceEx(address,out index);
    }
    internal static bool IsSampleDefaultRoute(AdapterChoice game)
    {
        var nic=Find(game);
        if(nic is null || nic.OperationalStatus!=OperationalStatus.Up) return false;
        // Route-table lookup only: no ICMP or UDP packets are emitted.
        if(Best(IPAddress.Parse("1.1.1.1"),out uint v4)!=0 || v4!=(uint)game.Index) return false;
        uint result=Best(IPAddress.Parse("2606:4700:4700::1111"),out uint v6);
        if(result==0 && nic.GetIPProperties().GetIPv6Properties()?.Index != (long)v6) return false;
        // A missing IPv6 route does not prevent an IPv4-only gaming connection.
        return true;
    }
}

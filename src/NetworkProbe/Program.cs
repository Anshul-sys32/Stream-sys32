using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This probe requires Windows.");
    return 2;
}

var adapters = NetworkInterface.GetAllNetworkInterfaces()
    .Where(n => n.OperationalStatus == OperationalStatus.Up)
    .Select(n => (Nic: n, Props: n.GetIPProperties()))
    .Where(n => n.Nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
    .Select(n => (n.Nic, n.Props, Index: n.Props.GetIPv4Properties()?.Index))
    .Where(n => n.Index.HasValue)
    .ToArray();

if (args.Length == 1 && args[0] == "list")
{
    foreach (var n in adapters)
    {
        var addresses = n.Props.UnicastAddresses
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString());
        Console.WriteLine($"{n.Index} | {n.Nic.Name} | {n.Nic.NetworkInterfaceType} | {string.Join(", ", addresses)}");
    }
    return 0;
}

if (args.Length != 5 || args[0] != "probe" ||
    !int.TryParse(args[1], out var index) ||
    !IPAddress.TryParse(args[2], out var source) ||
    !IPAddress.TryParse(args[3], out var destination) ||
    source.AddressFamily != AddressFamily.InterNetwork ||
    destination.AddressFamily != AddressFamily.InterNetwork ||
    !int.TryParse(args[4], out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: list | probe <interface-index> <source-ipv4> <destination-ipv4> <port>");
    return 2;
}

var adapter = adapters.FirstOrDefault(n => n.Index == index &&
    n.Props.UnicastAddresses.Any(a => a.Address.Equals(source)));
if (adapter.Nic is null || IPAddress.IsLoopback(destination) ||
    destination.Equals(IPAddress.Any) || destination.Equals(IPAddress.Broadcast))
{
    Console.Error.WriteLine("Invalid adapter/source or destination. No fallback attempted.");
    return 2;
}

try
{
    using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    // Windows Winsock IP_UNICAST_IF = 31; IPv4 index must be in network byte order.
    socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31,
        IPAddress.HostToNetworkOrder(index));
    socket.Bind(new IPEndPoint(source, 0));
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await socket.ConnectAsync(new IPEndPoint(destination, port), timeout.Token);
    Console.WriteLine($"TCP connected: {socket.LocalEndPoint} -> {socket.RemoteEndPoint}; requested interface {index}");
    Console.WriteLine("Verify actual adapter traffic with packet capture. This probe does not send media.");
    return 0;
}
catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
{
    Console.Error.WriteLine($"Selected path failed: {e.Message}. No fallback attempted.");
    return 1;
}

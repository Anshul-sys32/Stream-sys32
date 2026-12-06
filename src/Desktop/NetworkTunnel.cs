using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace StreamSys32.Desktop;

internal enum RouteMode { Android, Interface, Default, AndroidFanout }
internal sealed record AdapterChoice(int Index, IPAddress Address, string Label) {
    public override string ToString() => Label;
}
internal sealed record RouteConfig(RouteMode Mode, AdapterChoice? Adapter, IPEndPoint? Phone, string Fingerprint, string Token);
internal sealed record Target(string Label, Uri Server, string Key, bool Vertical, IPAddress? RemoteIp);

internal sealed class NetworkTunnel : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly RouteConfig route;
    private readonly Target target;
    private readonly CancellationTokenSource lifetime;
    private readonly Task run;
    public int Port { get; }
    public Task Completion => run;
    public NetworkTunnel(RouteConfig route, Target target, CancellationToken cancellation)
    {
        this.route = route; this.target = target;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        listener.Start(1);
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        run = RunAsync(lifetime.Token);
    }
    private async Task RunAsync(CancellationToken ct)
    {
        using var local = await listener.AcceptTcpClientAsync(ct);
        using var cancelLocal = ct.Register(local.Dispose);
        listener.Stop();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var remote = await OpenAsync(timeout.Token);
        using var cancelRemote = ct.Register(remote.Dispose);
        Stream transport = remote.GetStream();
        SslStream? relay = null, tls = null;
        try
        {
            if (route.Mode == RouteMode.Android)
            {
                byte[] expected = Convert.FromHexString(route.Fingerprint);
                relay = new SslStream(transport, false, (_, cert, _, _) => cert != null &&
                    CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(cert.GetRawCertData())));
                await relay.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "Stream-sys32 Relay" }, timeout.Token);
                var request = Encoding.ASCII.GetBytes($"SS32/1\n{route.Token}\n{target.Server.IdnHost}\n{RemotePort(target.Server)}\n");
                await relay.WriteAsync(request, timeout.Token);
                await relay.FlushAsync(timeout.Token);
                var reply = new byte[3];
                await relay.ReadExactlyAsync(reply, timeout.Token);
                if (!reply.AsSpan().SequenceEqual("OK\n"u8)) throw new IOException("Relay rejected connection.");
                transport = relay;
            }
            if (target.Server.Scheme == "rtmps")
            {
                tls = new SslStream(transport, true);
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
                    TargetHost = target.Server.IdnHost
                }, timeout.Token);
                transport = tls;
            }
            timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var downstream = transport.CopyToAsync(local.GetStream(), 32768, stop.Token);
            var upstream = local.GetStream().CopyToAsync(transport, 32768, stop.Token);
            var first = await Task.WhenAny(downstream, upstream);
            stop.Cancel();
            try { await first; } finally { try { await Task.WhenAll(downstream, upstream); } catch when (stop.IsCancellationRequested) {} }
        }
        finally { if (tls != null) await tls.DisposeAsync(); if (relay != null) await relay.DisposeAsync(); }
    }
    public static int RemotePort(Uri uri) => uri.IsDefaultPort || uri.Port < 0 ? (uri.Scheme == "rtmps" ? 443 : 1935) : uri.Port;

    private async Task<TcpClient> OpenAsync(CancellationToken ct)
    {
        if (route.Mode == RouteMode.Default)
        {
            var client = new TcpClient();
            try { await client.ConnectAsync(target.Server.IdnHost, RemotePort(target.Server), ct); return client; }
            catch { client.Dispose(); throw; }
        }
        // Protected modes require an explicit IPv4 source and use no OS-default DNS.
        // Android resolves provider names on cellular; dedicated adapter requires a pre-resolved IPv4.
        var adapter = route.Adapter ?? throw new InvalidOperationException("No protected adapter selected.");
        var endpoint = route.Mode == RouteMode.Android
            ? route.Phone ?? throw new InvalidOperationException("Phone endpoint missing.")
            : new IPEndPoint(target.RemoteIp ?? throw new InvalidOperationException("Explicit remote IP required."), RemotePort(target.Server));
        if (endpoint.AddressFamily != AddressFamily.InterNetwork) throw new InvalidOperationException("IPv4 required for protected path.");
        var bound = new TcpClient(AddressFamily.InterNetwork);
        try {
            bound.Client.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(adapter.Index));
            bound.Client.Bind(new IPEndPoint(adapter.Address, 0));
            await bound.ConnectAsync(endpoint.Address, endpoint.Port, ct);
            return bound;
        } catch { bound.Dispose(); throw; }
    }
    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel(); listener.Stop();
        try { await run; } catch { }
        lifetime.Dispose();
    }
}

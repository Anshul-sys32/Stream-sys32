using System.IO;
using StreamSys32.Studio;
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
internal sealed record RouteConfig(RouteMode Mode, AdapterChoice? Adapter, IPEndPoint? Phone, string Fingerprint, string Token,bool RelayTest=false);
internal sealed record Target(string Label, Uri Server, string Key, bool Vertical, IPAddress? RemoteIp,int? BitrateOverride=null)
{
    public int EffectiveKbps(int fallback)=>BitrateOverride??fallback;
    public static Target LocalTest(BitrateFeed feed,int defaultKbps)=>new($"Local test · {(feed.Vertical?"Vertical":"Horizontal")}",new Uri("rtmps://local-test.invalid/discard"),"",feed.Vertical,null,feed.Kbps==defaultKbps?null:feed.Kbps);
    public bool IsLocalTest=>Server.IdnHost=="local-test.invalid"&&Key.Length==0;
}

internal sealed class NetworkTunnel : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly RouteConfig route;
    private readonly Target target;
    private readonly CancellationTokenSource lifetime;
    private readonly Task run;
    private long uploadBytes;
    public long UploadBytes=>Interlocked.Read(ref uploadBytes);
    public int Port { get; }
    public Task Completion => run;
    public NetworkTunnel(RouteConfig route, Target target, CancellationToken cancellation)
    {
        if(route.RelayTest||target.IsLocalTest)throw new InvalidOperationException("Test media cannot enter a publishing tunnel.");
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
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        using var connection=route.Mode==RouteMode.Android?await PhoneRelayConnection.OpenAsync(route.Adapter??throw new InvalidOperationException(),route.Phone??throw new InvalidOperationException(),route.Fingerprint,timeout.Token):null;
        using var remote = connection==null?await OpenAsync(timeout.Token):null;
        using var cancelRemote = ct.Register((connection?.Client??remote!).Dispose);
        Stream transport = connection?.Stream as Stream ?? remote!.GetStream();
        SslStream? tls = null;
        try
        {
            if (route.Mode == RouteMode.Android)
            {
                var relay=connection!.Stream;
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
            var upstream = UploadAsync(local.GetStream(),transport,stop.Token);
            var first = await Task.WhenAny(downstream, upstream);
            stop.Cancel();
            try { await first; } finally { try { await Task.WhenAll(downstream, upstream); } catch when (stop.IsCancellationRequested) {} }
        }
        finally { if (tls != null) await tls.DisposeAsync(); }
    }
    private async Task UploadAsync(Stream source,Stream destination,CancellationToken ct)
    {
        var buffer=new byte[32768];
        while(await source.ReadAsync(buffer,ct) is var count && count>0)
        {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await destination.WriteAsync(buffer.AsMemory(0,count),deadline.Token);
            Interlocked.Add(ref uploadBytes,count);
        }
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
        // Protected modes bind every socket to the selected IPv4 adapter, including DNS.
        var adapter = route.Adapter ?? throw new InvalidOperationException("No protected adapter selected.");
        var endpoints = route.Mode == RouteMode.Android
            ? new[]{route.Phone ?? throw new InvalidOperationException("Phone endpoint missing.")}
            : (target.RemoteIp is {} ip ? new[]{ip} : await DedicatedDns.ResolveAsync(adapter,target.Server.IdnHost,ct)).Select(a=>new IPEndPoint(a,RemotePort(target.Server))).ToArray();
        foreach(var endpoint in endpoints)
        {
            ct.ThrowIfCancellationRequested();
            if(endpoint.AddressFamily!=AddressFamily.InterNetwork)continue;
            var bound=new TcpClient(AddressFamily.InterNetwork);
            try
            {
                DedicatedDns.Bind(bound.Client,adapter);
                using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);
                attempt.CancelAfter(TimeSpan.FromSeconds(4));
                await bound.ConnectAsync(endpoint.Address,endpoint.Port,attempt.Token);
                return bound;
            }
            catch{bound.Dispose();if(ct.IsCancellationRequested)throw;}
        }
        throw new IOException("Selected network could not connect to ingest.");
    }
    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel(); listener.Stop();
        try { await run; } catch { }
        lifetime.Dispose();
    }
}

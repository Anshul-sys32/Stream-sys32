using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace StreamSys32.Desktop;

internal static class PhoneFanout
{
    public static async Task PublishAsync(RouteConfig route, Target[] targets, ChannelReader<byte[]> reader, Action<string> status, CancellationToken ct)
    {
        var adapter = route.Adapter ?? throw new InvalidOperationException("Streaming adapter required.");
        var phone = route.Phone ?? throw new InvalidOperationException("Phone address required.");
        using var client = new TcpClient(AddressFamily.InterNetwork);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var close = stop.Token.Register(client.Dispose);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        client.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(adapter.Index));
        client.Client.Bind(new IPEndPoint(adapter.Address,0));
        await client.ConnectAsync(phone.Address,phone.Port,timeout.Token);
        byte[] expected = Convert.FromHexString(route.Fingerprint);
        using var tls = new SslStream(client.GetStream(),false,(_,cert,_,_)=>cert != null &&
            CryptographicOperations.FixedTimeEquals(expected,SHA256.HashData(cert.GetRawCertData())));
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost="Stream-sys32 Relay" },timeout.Token);
        var lines = new List<string> { "SS32/FANOUT/1",route.Token,targets.Length.ToString() };
        foreach (var target in targets)
        {
            lines.Add(target.Server.Scheme); lines.Add(target.Server.IdnHost);
            lines.Add(NetworkTunnel.RemotePort(target.Server).ToString());
            lines.Add(target.Server.AbsolutePath.Trim('/')); lines.Add(target.Key);
        }
        if (lines.Any(s => s.Length > 512 || s.Any(c=>c<32 || c>126))) throw new ArgumentException("Invalid relay configuration.");
        await tls.WriteAsync(Encoding.ASCII.GetBytes(string.Join("\n",lines)+"\n"),timeout.Token);
        await tls.FlushAsync(timeout.Token);
        var response = new byte[3]; await tls.ReadExactlyAsync(response,timeout.Token);
        if (!response.AsSpan().SequenceEqual("OK\n"u8)) throw new IOException("Relay rejected the configuration.");
        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
        status("Paired phone accepted media feed.");
        async Task Monitor()
        {
            using var lineReader = new StreamReader(tls,Encoding.ASCII,false,1024,true);
            while (!stop.IsCancellationRequested)
            {
                var line = await lineReader.ReadLineAsync(stop.Token);
                if (line == null) throw new IOException("Phone relay disconnected.");
                var parts = line.Split(' ',3);
                if (parts.Length == 3 && parts[0]=="S" && int.TryParse(parts[1],out int i) && i>=0 && i<targets.Length &&
                    parts[2] is "connecting" or "publishing" or "ended" or "failed" or "buffer-full" or "reconnecting")
                    status(targets[i].Label + ": " + parts[2]);
            }
        }
        async Task Send()
        {
            await foreach (var bytes in reader.ReadAllAsync(stop.Token))
                await tls.WriteAsync(bytes,stop.Token);
            await tls.FlushAsync(stop.Token);
        }
        var monitor = Monitor(); var sending = Send();
        try { await await Task.WhenAny(monitor,sending); }
        finally { stop.Cancel(); try { await Task.WhenAll(monitor,sending); } catch when (stop.IsCancellationRequested) {} }
    }
}

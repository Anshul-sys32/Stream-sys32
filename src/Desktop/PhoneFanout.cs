using System.IO;
using StreamSys32.Studio;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace StreamSys32.Desktop;

internal static class PhoneFanout
{
    public static async Task PublishAsync(RouteConfig route, Target[] targets, RecoveryMediaQueue reader, Action<string> status, Action<int,RelayMetrics> metrics, CancellationToken ct)
    {
        var adapter = route.Adapter ?? throw new InvalidOperationException("Streaming adapter required.");
        var phone = route.Phone ?? throw new InvalidOperationException("Phone address required.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        using var connection=await PhoneRelayConnection.OpenAsync(adapter,phone,route.Fingerprint,timeout.Token);
        var client=connection.Client;var tls=connection.Stream;
        void CloseSocket(){try{client.Client.Shutdown(SocketShutdown.Both);}catch{}try{client.Dispose();}catch{}}
        using var close=stop.Token.Register(CloseSocket);
        if(route.RelayTest&&(targets.Length!=1||!targets[0].IsLocalTest)||!route.RelayTest&&targets.Any(t=>t.IsLocalTest))throw new InvalidOperationException("Invalid local test feed.");
        var lines = route.RelayTest?new List<string>{"SS32/DISCARD/1",route.Token}:new List<string>{"SS32/FANOUT/2",route.Token,targets.Length.ToString()};
        foreach (var target in targets.Where(_=>!route.RelayTest))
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
        status(route.RelayTest?"Paired phone accepted local discard feed (no publishing).":"Paired phone accepted media feed.");
        reader.Ready();
        async Task Monitor()
        {
            using var lineReader = new StreamReader(tls,Encoding.ASCII,false,1024,true);
            while (!stop.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(7));
                var line = await lineReader.ReadLineAsync(deadline.Token);
                if (line == null) throw new IOException("Phone relay disconnected.");
                if(line.Length>512)throw new IOException("Invalid relay telemetry.");
                if(RelayMetrics.TryParse(line,targets.Length,out int index,out var report)) {if((report!.State=="discarding"&&!route.RelayTest)||(report.State=="publishing"&&route.RelayTest))throw new IOException("Unexpected relay mode.");metrics(index,report);continue;}
                var parts = line.Split(' ',3);
                if (parts.Length == 3 && parts[0]=="S" && int.TryParse(parts[1],out int i) && i>=0 && i<targets.Length &&
                    parts[2] is "connecting" or "publishing" or "ended" or "failed" or "buffer-full" or "reconnecting")
                    status(targets[i].Label + ": " + parts[2]);
            }
        }
        async Task Send()
        {
            await foreach (var bytes in reader.ReadAll(stop.Token))
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                using var abort=deadline.Token.Register(client.Dispose);
                await tls.WriteAsync(bytes,deadline.Token);
            }
            await tls.FlushAsync(stop.Token);
        }
        var monitor = Monitor(); var sending = Send();
        try { await await Task.WhenAny(monitor,sending); }
        finally { stop.Cancel(); CloseSocket(); try { await Task.WhenAll(monitor,sending); } catch when (stop.IsCancellationRequested) {} }
    }
}

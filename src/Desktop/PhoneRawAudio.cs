using System.IO;
using System.Net.Sockets;
using System.Text;

namespace StreamSys32.Desktop;

internal static class PhoneRawAudio
{
    internal static async Task RunAsync(RouteConfig route,TcpListener listener,Action<int,int> report,Action<string> status,CancellationToken ct)
    {
        if(!route.RelayTest||route.Mode!=RouteMode.AndroidFanout||route.Adapter==null||route.Phone==null)
            throw new ArgumentException("Raw audio requires the local phone test.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var setup=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        setup.CancelAfter(TimeSpan.FromSeconds(45));
        using var connection=await PhoneRelayConnection.OpenAsync(route.Adapter,route.Phone,route.Fingerprint,setup.Token);
        using var cancel=stop.Token.Register(connection.Client.Dispose);
        var tls=connection.Stream;
        await tls.WriteAsync(Encoding.ASCII.GetBytes($"SS32/RAWAUDIO/1\n{route.Token}\n"),setup.Token);
        await tls.FlushAsync(setup.Token);
        var response=new byte[3];await tls.ReadExactlyAsync(response,setup.Token);
        if(!response.AsSpan().SequenceEqual("OK\n"u8))throw new IOException("Phone AAC encoder unavailable.");
        status("Phone AAC encoder accepted 48 kHz stereo PCM.");
        using var peer=await listener.AcceptTcpClientAsync(setup.Token);
        listener.Stop();
        using var close=stop.Token.Register(peer.Dispose);
        using var reader=new StreamReader(tls,Encoding.ASCII,false,1024,true);
        var source=peer.GetStream();
        var block=new byte[4096]; // 1024 stereo PCM samples per AAC access unit
        async Task Send()
        {
            bool first=true;
            while(!stop.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(first?20:8));
                try{await source.ReadExactlyAsync(block,deadline.Token);}
                catch(OperationCanceledException) when(!stop.IsCancellationRequested){throw new TimeoutException("FFmpeg PCM output stalled before a complete audio block.");}
                if(first)status("First complete PCM block received from FFmpeg.");
                using var sendDeadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                sendDeadline.CancelAfter(TimeSpan.FromSeconds(5));
                try{await tls.WriteAsync(block,sendDeadline.Token);}
                catch(OperationCanceledException) when(!stop.IsCancellationRequested){throw new TimeoutException("Raw audio TLS write stalled.");}
                if(first){status("First complete PCM block sent to phone.");first=false;}
            }
        }
        async Task Monitor()
        {
            while(!stop.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                var line=await reader.ReadLineAsync(deadline.Token);
                if(line==null||line.Length>100)throw new IOException("Phone audio telemetry ended.");
                var p=line.Split(' ');
                if(p.Length!=3||p[0]!="A"||!int.TryParse(p[1],out var kbps)||!int.TryParse(p[2],out var peak)||kbps is <0 or >1000||peak is <0 or >32768)
                    throw new IOException("Invalid phone audio report.");
                report(kbps,peak);
            }
        }
        var sending=Send();var monitoring=Monitor();
        try{await await Task.WhenAny(sending,monitoring);}
        catch(TimeoutException e) when(!ct.IsCancellationRequested){status(e.Message);throw;}
        finally{stop.Cancel();try{await Task.WhenAll(sending,monitoring);}catch when(stop.IsCancellationRequested){}}
    }
}

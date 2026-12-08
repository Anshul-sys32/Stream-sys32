using System.IO;
using System.Net.Sockets;
using System.Text;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class PhoneRawVideo
{
    internal static async Task RunAsync(RouteConfig route,TcpListener listener,int width,int height,int fps,int kbps,
        Action<string> status,Action<int,int,int> report,CancellationToken ct)
    {
        if(!route.RelayTest||route.Mode!=RouteMode.AndroidFanout||route.Adapter==null||route.Phone==null)
            throw new ArgumentException("Raw phone encoding currently requires the local relay stress test.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var setup=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        setup.CancelAfter(TimeSpan.FromSeconds(30));
        using var connection=await PhoneRelayConnection.OpenAsync(route.Adapter,route.Phone,route.Fingerprint,setup.Token);
        using var cancel=stop.Token.Register(connection.Client.Dispose);
        var tls=connection.Stream;
        var header=Encoding.ASCII.GetBytes($"SS32/RAWTEST/1\n{route.Token}\n{width}\n{height}\n{fps}\n{kbps}\n");
        await tls.WriteAsync(header,setup.Token);
        await tls.FlushAsync(setup.Token);
        var response=new byte[3];
        await tls.ReadExactlyAsync(response,setup.Token);
        if(!response.AsSpan().SequenceEqual("OK\n"u8))throw new IOException("Phone hardware encoder unavailable.");
        status("Phone hardware H.264 encoder accepted raw video; no PC H.264 encode.");
        using var peer=await listener.AcceptTcpClientAsync(setup.Token);
        listener.Stop();
        using var closePeer=stop.Token.Register(peer.Dispose);
        using var reader=new StreamReader(tls,Encoding.ASCII,false,1024,true);
        var raw=peer.GetStream();
        var frame=new byte[checked(width*height*3/2)];
        async Task Send()
        {
            while(!stop.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                await raw.ReadExactlyAsync(frame,deadline.Token);
                await tls.WriteAsync(frame,deadline.Token);
            }
        }
        async Task Monitor()
        {
            while(!stop.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                var line=await reader.ReadLineAsync(deadline.Token);
                if(line==null)throw new IOException("Phone hardware encoder disconnected.");
                if(line.Length>100)throw new IOException("Invalid raw encoder report.");
                var parts=line.Split(' ');
                if(parts.Length!=4||parts[0]!="R"||!int.TryParse(parts[1],out var rawRate)||
                    !int.TryParse(parts[2],out var encodedRate)||!int.TryParse(parts[3],out var encodedFps)||
                    rawRate is <0 or >3000000||encodedRate is <0 or >1000000||encodedFps is <0 or >240)
                    throw new IOException("Invalid raw encoder report.");
                report(rawRate,encodedRate,encodedFps);
            }
        }
        var send=Send();var monitor=Monitor();
        try{await await Task.WhenAny(send,monitor);}
        finally
        {
            stop.Cancel();
            try{await Task.WhenAll(send,monitor);}catch when(stop.IsCancellationRequested){}
        }
    }
}

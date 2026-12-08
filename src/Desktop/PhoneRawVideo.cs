using System.IO;
using System.Buffers;
using System.Threading.Channels;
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
        int size=checked(width*height*3/2);
        var pool=ArrayPool<byte>.Shared;
        long captured=0,dropped=0,sent=0;
        // Keep at most one complete waiting frame; the capture engine never waits
        // on a slow phone socket. This is a local-only experiment, not publishing.
        var frames=Channel.CreateBounded<(byte[] Data,long At)>(new BoundedChannelOptions(1){
            SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.DropOldest
        },old=>{pool.Return(old.Data);Interlocked.Increment(ref dropped);});
        async Task ReadFrames()
        {
            long last=Environment.TickCount64,previousCaptured=0,previousDropped=0,previousSent=0;
            while(!stop.IsCancellationRequested)
            {
                var frame=pool.Rent(size);
                bool queued=false;
                try
                {
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(captured==0?20:5));
                    try{await raw.ReadExactlyAsync(frame.AsMemory(0,size),deadline.Token);}
                    catch(OperationCanceledException) when(!stop.IsCancellationRequested)
                    {throw new TimeoutException("FFmpeg raw video output stopped delivering complete frames.");}
                    if(Interlocked.Increment(ref captured)==1)status("First complete I420 frame received from FFmpeg.");
                    queued=frames.Writer.TryWrite((frame,Environment.TickCount64));
                }
                finally{if(!queued)pool.Return(frame);}
                long now=Environment.TickCount64;
                if(now-last>=5000)
                {
                    long c=Interlocked.Read(ref captured),d=Interlocked.Read(ref dropped),n=Interlocked.Read(ref sent);
                    double seconds=(now-last)/1000.0;
                    status($"Raw PC video: {(c-previousCaptured)/seconds:F1} FPS produced · {(n-previousSent)/seconds:F1} FPS sent · {d-previousDropped} complete frames dropped.");
                    last=now;previousCaptured=c;previousDropped=d;previousSent=n;
                }
            }
        }
        async Task Send()
        {
            await foreach(var item in frames.Reader.ReadAllAsync(stop.Token))
            {
                try
                {
                    // Never send old queued pixels after a congested write.
                    if(Environment.TickCount64-item.At>150){Interlocked.Increment(ref dropped);continue;}
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(5));
                    try{await tls.WriteAsync(item.Data.AsMemory(0,size),deadline.Token);}
                    catch(OperationCanceledException) when(!stop.IsCancellationRequested)
                    {throw new TimeoutException("Raw video TLS write stalled; local link or phone receiver cannot keep up.");}
                    if(Interlocked.Increment(ref sent)==1)status("First complete raw video frame sent to phone.");
                }
                finally{pool.Return(item.Data);}
            }
        }
        async Task Monitor()
        {
            bool first=true;
            while(!stop.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(first?35:12));
                string? line;
                try{line=await reader.ReadLineAsync(deadline.Token);}
                catch(OperationCanceledException) when(!stop.IsCancellationRequested){throw new TimeoutException("Phone video encoder telemetry timed out.");}
                if(line==null)throw new IOException("Phone hardware encoder disconnected.");
                if(line.Length>100)throw new IOException("Invalid raw encoder report.");
                var parts=line.Split(' ');
                if(parts.Length!=4||parts[0]!="R"||!int.TryParse(parts[1],out var rawRate)||
                    !int.TryParse(parts[2],out var encodedRate)||!int.TryParse(parts[3],out var encodedFps)||
                    rawRate is <0 or >3000000||encodedRate is <0 or >1000000||encodedFps is <0 or >240)
                    throw new IOException("Invalid raw encoder report.");
                if(first){status($"First Android video report: {encodedFps} encoded FPS, {rawRate} kbps raw input.");first=false;}
                report(rawRate,encodedRate,encodedFps);
            }
        }
        var read=ReadFrames();var send=Send();var monitor=Monitor();
        try{await await Task.WhenAny(read,send,monitor);}
        catch(TimeoutException e) when(!ct.IsCancellationRequested){status(e.Message);throw;}
        finally
        {
            stop.Cancel();frames.Writer.TryComplete();
            try{await Task.WhenAll(read,send,monitor);}catch when(stop.IsCancellationRequested){}
            while(frames.Reader.TryRead(out var item))pool.Return(item.Data);
        }
    }
}

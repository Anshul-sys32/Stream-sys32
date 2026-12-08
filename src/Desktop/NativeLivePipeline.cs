using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed record NativeVideoStart(long Origin,AppWindowIdentity Identity,byte[] Sps,byte[] Pps);

internal sealed partial class NativeEngineModule
{
    internal void RunApprovedVideo(CaptureConfig config,AppWindowCapture.Approval approval,
        TaskCompletionSource<NativeVideoStart> started,Action<FlvPacket> emit,Action<string> state,CancellationToken ct)
    {
        int w=config.OutputHeight==720?1280:1920,h=config.OutputHeight;
        var openCapture=Export<TextureCaptureOpen>("ss32_gpu_texture_open");
        var readTexture=Export<TextureRead>("ss32_gpu_texture_read");
        var openEncoder=Export<TextureEncoderOpen>("ss32_nvenc_texture_open");
        var encode=Export<SyntheticFrame>("ss32_nvenc_texture_frame");
        var closeEncoder=Export<CloseCall>("ss32_nvenc_texture_close");
        IntPtr source=IntPtr.Zero,encoder=IntPtr.Zero;
        var encoded=new byte[4*1024*1024];
        int stage=0,error=0,frames=0,misses=0;
        long bytes=0;double elapsed=0,max=0;
        try
        {
            var wait=Stopwatch.StartNew();
            AppWindowIdentity? selected=null;
            while(wait.ElapsedMilliseconds<15000&&!ct.IsCancellationRequested)
            {
                selected=AppWindowCapture.Foreground(approval);
                if(selected.HasValue)break;
                ct.WaitHandle.WaitOne(30);
            }
            ct.ThrowIfCancellationRequested();
            if(selected is not {} id)throw new IOException("No approved foreground window.");
            source=openCapture(new IntPtr(id.Handle),w,h,config.BorderlessCapture?1:0);
            if(source==IntPtr.Zero){stage=1;error=Error();throw new IOException("GPU capture initialization failed.");}
            long origin=0,lastFresh=Stopwatch.GetTimestamp(),lastReport=lastFresh,next=lastFresh;
            long interval=Stopwatch.Frequency/config.Fps;
            uint? previous=null;
            byte[]? sps=null,pps=null;
            while(!ct.IsCancellationRequested)
            {
                if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus; native session stopped.");
                int r=readTexture(source,out IntPtr texture,out int age);
                long now=Stopwatch.GetTimestamp();
                if(r<0){stage=2;error=Error();throw new IOException("GPU frame capture failed.");}
                if(r==1&&texture!=IntPtr.Zero&&age is >=0 and <=180)
                {
                    if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus.");
                    if(encoder==IntPtr.Zero)
                    {
                        encoder=openEncoder(texture,w,h,config.Fps,config.Bitrate,out stage,out error);
                        if(encoder==IntPtr.Zero)throw new IOException("NVENC initialization failed.");
                    }
                    if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus.");
                    long frameAt=now-age*Stopwatch.Frequency/1000;
                    if(origin==0)origin=frameAt;
                    var clock=new NativeMediaClock(origin,Stopwatch.Frequency);
                    uint timestamp=clock.VideoMilliseconds(Math.Max(origin,frameAt));
                    if(!previous.HasValue||timestamp>previous.Value)
                    {
                        long began=Stopwatch.GetTimestamp();
                        if(encode(encoder,encoded,encoded.Length,out int length,out stage,out error)!=1||length<=0||length>encoded.Length)
                            throw new IOException("Native video encode failed.");
                        double ms=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                        if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus; encoded media discarded.");
                        var units=NativeAnnexB.Parse(encoded.AsSpan(0,length));
                        foreach(var nal in units)
                        {
                            if((nal[0]&31)==7){if(sps!=null&&!sps.SequenceEqual(nal))throw new IOException("AVC configuration changed.");sps=nal;}
                            if((nal[0]&31)==8){if(pps!=null&&!pps.SequenceEqual(nal))throw new IOException("AVC configuration changed.");pps=nal;}
                        }
                        var packet=NativeFlvMuxer.AvcAccessUnit(units,timestamp);
                        if(!started.Task.IsCompleted)
                        {
                            if(!packet.IsKeyframe||sps==null||pps==null)throw new IOException("Missing native IDR configuration.");
                            started.TrySetResult(new(origin,id,sps,pps));
                            state("Native zero-copy GPU capture · approved foreground app");
                        }
                        emit(packet);previous=timestamp;frames++;bytes+=length;elapsed+=ms;max=Math.Max(max,ms);
                    }
                    lastFresh=Stopwatch.GetTimestamp();
                }
                else misses++;
                now=Stopwatch.GetTimestamp();
                if(Stopwatch.GetElapsedTime(lastFresh,now)>TimeSpan.FromSeconds(2))throw new IOException("Native video frames unavailable.");
                if(Stopwatch.GetElapsedTime(lastReport,now)>=TimeSpan.FromSeconds(5))
                {
                    double seconds=Stopwatch.GetElapsedTime(lastReport,now).TotalSeconds;
                    NativeDiagnosticLog.Write("video.live.timing",frames/seconds,misses,bytes*8/seconds/1000,frames>0?elapsed/frames:0,max);
                    frames=misses=0;bytes=0;elapsed=max=0;lastReport=now;
                }
                next+=interval;
                if(next<now-interval)next=now;
                long remaining=next-Stopwatch.GetTimestamp();
                if(remaining>0)ct.WaitHandle.WaitOne(TimeSpan.FromSeconds((double)remaining/Stopwatch.Frequency));
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){started.TrySetCanceled(ct);}
        catch(Exception e)
        {
            started.TrySetException(e);
            NativeDiagnosticLog.Write("video.live.failure",stage,error,e.HResult);
            throw;
        }
        finally
        {
            if(encoder!=IntPtr.Zero)closeEncoder(encoder);
            if(source!=IntPtr.Zero)close(source);
            Array.Clear(encoded);
            started.TrySetCanceled(ct);
        }
    }

    internal void RunLiveAac(Stream pcm,NativeVideoStart start,Action<FlvPacket> emit,CancellationToken ct)
    {
        var open=Export<AudioOpen>("ss32_aac_open");
        var push=Export<AacPush>("ss32_aac_push");
        var pull=Export<AacPull>("ss32_aac_pull");
        var closeAudio=Export<CloseCall>("ss32_aac_close");
        IntPtr handle=open();if(handle==IntPtr.Zero)throw new IOException("Native AAC initialization failed.");
        var clock=new NativeMediaClock(start.Origin,Stopwatch.Frequency);
        var input=new byte[3840];var block=new short[2048];var encoded=new byte[65536];
        int pending=0;long submitted=0,received=0,firstTick=0,lastReport=0;long? firstTimestamp=null;
        double filtered=0;int corrected=0,packets=0;
        void Pull()
        {
            for(int i=0;i<32;i++)
            {
                int result=pull(handle,encoded,encoded.Length,out int length,out long timestamp);
                if(result==0)return;
                if(result!=1||length<=0||length>encoded.Length)throw new IOException("Native AAC output failed.");
                firstTimestamp??=timestamp;
                long delta=timestamp-firstTimestamp.Value;
                if(delta<0)throw new IOException("Native AAC timestamp moved backwards.");
                long offset=(long)((Int128)delta*Stopwatch.Frequency/10_000_000);
                uint ts=clock.VideoMilliseconds(firstTick+offset);
                emit(NativeFlvMuxer.AacAccessUnit(encoded.AsSpan(0,length),ts));packets++;
            }
            throw new IOException("Native AAC output did not settle.");
        }
        try
        {
            while(!ct.IsCancellationRequested)
            {
                pcm.ReadExactly(input);
                ct.ThrowIfCancellationRequested();
                long now=Stopwatch.GetTimestamp();
                if(firstTick==0){firstTick=Math.Max(start.Origin,now-Stopwatch.Frequency/50);lastReport=now;}
                received+=960;
                // Bounded rate correction against the monotonic session clock. Smooth
                // scheduling jitter; adjust at most two stereo samples per 20 ms block.
                double expected=(now-firstTick)*(48000.0/Stopwatch.Frequency);
                double error=expected-(submitted+pending+960);
                if(Math.Abs(error)>4800)throw new IOException("Native audio clock discontinuity exceeds 100 ms.");
                filtered=filtered*0.98+error*0.02;
                int adjustment=Math.Abs(filtered)<60?0:Math.Clamp((int)Math.Round(filtered/120),-2,2);
                int samples=960+adjustment;corrected+=adjustment;
                for(int j=0;j<samples;j++)
                {
                    double source=j*959.0/Math.Max(1,samples-1);
                    int a=(int)source,b=Math.Min(959,a+1);double frac=source-a;
                    for(int ch=0;ch<2;ch++)
                    {
                        short x=BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(a*4+ch*2,2));
                        short y=BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(b*4+ch*2,2));
                        block[pending*2+ch]=(short)Math.Round(x+(y-x)*frac);
                    }
                    if(++pending==1024)
                    {
                        int result=push(handle,block,1024,submitted);
                        if(result==0){Pull();result=push(handle,block,1024,submitted);}
                        if(result!=1)throw new IOException("Native AAC input failed.");
                        submitted+=1024;pending=0;Pull();
                    }
                }
                if(Stopwatch.GetElapsedTime(lastReport,now)>=TimeSpan.FromSeconds(5))
                {
                    NativeDiagnosticLog.Write("audio.live.clock",filtered,corrected,received,submitted,packets);
                    corrected=packets=0;lastReport=now;
                }
            }
        }
        finally{closeAudio(handle);Array.Clear(input);Array.Clear(block);Array.Clear(encoded);}
    }
}

internal static class NativeLivePipeline
{
    // Prevent repeated starts if a broken GPU driver blocks a native worker.
    private static int busy;
    internal static bool Busy=>Volatile.Read(ref busy)!=0;
    private static Task Worker(Action run)=>Task.Factory.StartNew(run,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);

    internal static async Task RunAsync(CaptureConfig config,int feedPort,Func<bool> muted,Func<int> gameDb,Func<int> micDb,
        Action<string> appState,Action<string> audioState,Action<string> status,CancellationToken ct)
    {
        var install=config.NativeEngine??throw new ArgumentException("Native extension missing.");
        var approval=AppWindowCapture.CreateApproval(config.ApprovedApps??throw new ArgumentException("Approved window required."));
        if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new IOException("Previous native GPU session is still releasing resources.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);var token=stop.Token;
        var tasks=new List<Task>();
        var start=new TaskCompletionSource<NativeVideoStart>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue=Channel.CreateBounded<FlvPacket>(new BoundedChannelOptions(64){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
        long pendingBytes=0;
        void Emit(FlvPacket packet)
        {
            token.ThrowIfCancellationRequested();
            if(Interlocked.Add(ref pendingBytes,packet.Raw.Length)>8*1024*1024||!queue.Writer.TryWrite(packet))
            {Interlocked.Add(ref pendingBytes,-packet.Raw.Length);throw new IOException("Native encoded media queue overflow.");}
        }
        using var feed=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
        using var close=token.Register(feed.Dispose);
        try
        {
            await feed.ConnectAsync(IPAddress.Loopback,feedPort,token);
            var video=Worker(()=>{using var module=new NativeEngineModule(install);module.RunApprovedVideo(config,approval,start,Emit,appState,token);});
            tasks.Add(video);
            async Task Audio()
            {
                var begin=await start.Task.WaitAsync(token);
                using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start(1);
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                var mixer=GpuAudioPipeline.RunAsync(config,listener,null,()=>true,muted,gameDb,micDb,audioState,status,token);
                using var peer=new TcpClient(AddressFamily.InterNetwork){NoDelay=true,ReceiveTimeout=2500};
                using var dispose=token.Register(peer.Dispose);
                try
                {
                    await peer.ConnectAsync(IPAddress.Loopback,port,token);
                    var aac=Worker(()=>{using var module=new NativeEngineModule(install);module.RunLiveAac(peer.GetStream(),begin,Emit,token);});
                    try{await await Task.WhenAny(mixer,aac);}
                    finally{stop.Cancel();peer.Dispose();try{await Task.WhenAll(mixer,aac);}catch{}}
                }
                finally{stop.Cancel();listener.Stop();try{await mixer;}catch{}}
            }
            tasks.Add(Audio());
            async Task Mux()
            {
                var begin=await start.Task.WaitAsync(token);
                var output=feed.GetStream();var interleave=new NativePacketInterleaver();
                async Task Write(byte[] data)
                {
                    token.ThrowIfCancellationRequested();
                    if(AppWindowCapture.Foreground(approval)!=begin.Identity)throw new IOException("Approved window lost focus; native media output stopped.");
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(3));
                    await output.WriteAsync(data,deadline.Token);
                }
                await Write(NativeFlvMuxer.Header());await Write(NativeFlvMuxer.AvcConfig(begin.Sps,begin.Pps).Raw);
                await Write(NativeFlvMuxer.AacConfig().Raw);
                await foreach(var packet in queue.Reader.ReadAllAsync(token))
                {
                    Interlocked.Add(ref pendingBytes,-packet.Raw.Length);
                    foreach(var item in interleave.Offer(packet))await Write(item.Raw);
                }
            }
            tasks.Add(Mux());
            await await Task.WhenAny(tasks);
            if(!ct.IsCancellationRequested)throw new IOException("Native media worker ended unexpectedly.");
        }
        finally
        {
            stop.Cancel();feed.Dispose();queue.Writer.TryComplete();
            var all=Task.WhenAll(tasks);
            try{await all.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            if(all.IsCompleted)Interlocked.Exchange(ref busy,0);
            else _=all.ContinueWith(t=>{_ = t.Exception;Interlocked.Exchange(ref busy,0);},TaskScheduler.Default);
        }
    }
}

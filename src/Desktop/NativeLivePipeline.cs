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
        TaskCompletionSource<NativeVideoStart> started,Task audioReady,Action<FlvPacket> emit,Action<string> state,CancellationToken ct)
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
        long startup=Stopwatch.GetTimestamp();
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
            if(selected is not {} id){stage=12;throw new IOException("No approved foreground window.");}
            NativeDiagnosticLog.Write("native.video.window",Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
            stage=1;source=openCapture(new IntPtr(id.Handle),w,h,config.BorderlessCapture?1:0);
            if(source==IntPtr.Zero){stage=1;error=Error();throw new IOException("GPU capture initialization failed.");}
            NativeDiagnosticLog.Write("native.video.capture.ready",Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
            long origin=0,lastFresh=Stopwatch.GetTimestamp(),lastReport=lastFresh,next=lastFresh;
            long interval=Stopwatch.Frequency/config.Fps;
            uint? previous=null;
            byte[]? sps=null,pps=null;
            while(!ct.IsCancellationRequested)
            {
                if(AppWindowCapture.Foreground(approval)!=id){stage=10;throw new IOException("Approved window lost focus; native session stopped.");}
                stage=2;int r=readTexture(source,out IntPtr texture,out int age);
                long now=Stopwatch.GetTimestamp();
                if(r<0){stage=2;error=Error();throw new IOException("GPU frame capture failed.");}
                if(r==1&&texture!=IntPtr.Zero&&age is >=0 and <=180)
                {
                    if(AppWindowCapture.Foreground(approval)!=id){stage=10;throw new IOException("Approved window lost focus.");}
                    if(encoder==IntPtr.Zero)
                    {
                        encoder=openEncoder(texture,w,h,config.Fps,config.Bitrate,out stage,out error);
                        if(encoder==IntPtr.Zero)throw new IOException("NVENC initialization failed.");
                        NativeDiagnosticLog.Write("native.video.encoder.ready",Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
                    }
                    if(AppWindowCapture.Foreground(approval)!=id){stage=10;throw new IOException("Approved window lost focus.");}
                    // Keep capture fresh while audio warms up; do not encode or queue pre-roll.
                    if(!audioReady.IsCompletedSuccessfully){lastFresh=Stopwatch.GetTimestamp();ct.WaitHandle.WaitOne(10);next=lastFresh;continue;}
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
                        if(AppWindowCapture.Foreground(approval)!=id){stage=10;throw new IOException("Approved window lost focus; encoded media discarded.");}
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
                            // Queue the initial IDR before releasing audio and mux consumers.
                            emit(packet);
                            started.TrySetResult(new(origin,id,sps,pps));
                            NativeDiagnosticLog.Write("native.video.first",Stopwatch.GetElapsedTime(startup).TotalMilliseconds,timestamp,length);
                            state("Native zero-copy GPU capture · approved foreground app");
                        }
                        else emit(packet);previous=timestamp;frames++;bytes+=length;elapsed+=ms;max=Math.Max(max,ms);
                    }
                    lastFresh=Stopwatch.GetTimestamp();
                }
                else misses++;
                now=Stopwatch.GetTimestamp();
                if(Stopwatch.GetElapsedTime(lastFresh,now)>TimeSpan.FromSeconds(2)){stage=11;throw new IOException("Native video frames unavailable.");}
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
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception e)
        {
            NativeDiagnosticLog.Write("video.live.failure",stage,error,e.HResult);
            throw;
        }
        finally
        {
            if(encoder!=IntPtr.Zero)closeEncoder(encoder);
            if(source!=IntPtr.Zero)close(source);
            Array.Clear(encoded);
        }
    }

    internal void RunLiveAac(Stream pcm,Task<NativeVideoStart> videoStart,NativeStartupBarrier startupBarrier,Action<FlvPacket> emit,CancellationToken ct,bool resilient=false)
    {
        var open=Export<AudioOpen>("ss32_aac_open");
        var push=Export<AacPush>("ss32_aac_push");
        var pull=Export<AacPull>("ss32_aac_pull");
        var closeAudio=Export<CloseCall>("ss32_aac_close");
        long startup=Stopwatch.GetTimestamp();int stage=1;
        IntPtr handle=open();if(handle==IntPtr.Zero){NativeDiagnosticLog.Write("native.audio.failure",stage,Error());throw new IOException("Native AAC initialization failed.");}
        NativeDiagnosticLog.Write("native.audio.encoder.ready",Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
        NativeVideoStart? start=null;NativeMediaClock? clock=null;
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
                uint ts=clock!.VideoMilliseconds(firstTick+offset);
                if(firstTimestamp==timestamp&&packets==0)NativeDiagnosticLog.Write("native.audio.first",Stopwatch.GetElapsedTime(startup).TotalMilliseconds,ts,length);
                emit(NativeFlvMuxer.AacAccessUnit(encoded.AsSpan(0,length),ts));packets++;
            }
            throw new IOException("Native AAC output did not settle.");
        }
        void CommitSample(short left,short right)
        {
            block[pending*2]=left;block[pending*2+1]=right;
            if(++pending!=1024)return;
            ct.ThrowIfCancellationRequested();
            stage=4;int result=push(handle,block,1024,submitted);
            if(result==0){Pull();result=push(handle,block,1024,submitted);}
            if(result!=1)throw new IOException("Native AAC input failed.");
            submitted+=1024;pending=0;Pull();
        }
        try
        {
            while(!ct.IsCancellationRequested)
            {
                stage=2;pcm.ReadExactly(input);
                ct.ThrowIfCancellationRequested();
                long now=Stopwatch.GetTimestamp();
                if(startupBarrier.MarkAudioReady())
                {
                    pcm.ReadTimeout=2500; // normal runtime bound starts only after the first PCM block
                    NativeDiagnosticLog.Write("native.audio.pcm.ready",Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
                }
                // Drain and discard warm-up PCM instead of buffering stale samples.
                if(!videoStart.IsCompletedSuccessfully)continue;
                if(start==null){start=videoStart.GetAwaiter().GetResult();clock=new NativeMediaClock(start.Origin,Stopwatch.Frequency);}
                if(firstTick==0){firstTick=Math.Max(start.Origin,now-Stopwatch.Frequency/50);lastReport=now;}
                stage=3;
                received+=960;
                // Bounded rate correction against the monotonic session clock. Smooth
                // scheduling jitter; adjust at most two stereo samples per 20 ms block.
                double expected=(now-firstTick)*(48000.0/Stopwatch.Frequency);
                double error=expected-(submitted+pending+960);
                var gap=NativeAudioGap.Plan(error,resilient);
                if(gap.Fatal){NativeDiagnosticLog.Write("native.audio.discontinuity",error,received,submitted,pending);throw new IOException("Native audio clock discontinuity exceeds the bounded recovery limit.");}
                if(gap.SilenceFrames!=0||gap.DropInput)
                {
                    NativeDiagnosticLog.Write("native.audio.recovery",error,gap.SilenceFrames,gap.DropInput?1:0,received,submitted,pending);
                    filtered=0;
                    if(gap.DropInput){Array.Clear(input);continue;}
                    // Replace the delayed block as well: it may contain pre-stall capture.
                    // Preserve the continuous AAC sample clock, with no timestamp jump.
                    Array.Clear(input);
                    for(int i=0;i<gap.SilenceFrames;i++)CommitSample(0,0);
                    error=0;
                }
                filtered=filtered*0.98+error*0.02;
                int adjustment=Math.Abs(filtered)<60?0:Math.Clamp((int)Math.Round(filtered/120),-2,2);
                int samples=960+adjustment;corrected+=adjustment;
                for(int j=0;j<samples;j++)
                {
                    double source=j*959.0/Math.Max(1,samples-1);
                    int a=(int)source,b=Math.Min(959,a+1);double frac=source-a;
                    short Interpolate(int ch)
                    {
                        short x=BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(a*4+ch*2,2));
                        short y=BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(b*4+ch*2,2));
                        return (short)Math.Round(x+(y-x)*frac);
                    }
                    CommitSample(Interpolate(0),Interpolate(1));
                }
                if(Stopwatch.GetElapsedTime(lastReport,now)>=TimeSpan.FromSeconds(5))
                {
                    NativeDiagnosticLog.Write("audio.live.clock",filtered,corrected,received,submitted,packets);
                    corrected=packets=0;lastReport=now;
                }
            }
        }
        catch(Exception e) when(!ct.IsCancellationRequested){NativeDiagnosticLog.Write("native.audio.failure",stage,e.HResult);throw;}
        finally{closeAudio(handle);Array.Clear(input);Array.Clear(block);Array.Clear(encoded);}
    }
}

internal static partial class NativeLivePipeline
{
    // Prevent repeated starts if a broken GPU driver blocks a native worker.
    private static int busy;
    internal static bool Busy=>Volatile.Read(ref busy)!=0;
    private static Task Worker(Action run)=>Task.Factory.StartNew(run,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);

    internal static async Task RunAsync(CaptureConfig config,int feedPort,Func<bool> muted,Func<int> gameDb,Func<int> micDb,
        Action<string> appState,Action<string> audioState,Action<string> status,Action mediaReady,CancellationToken ct)
    {
        var install=config.NativeEngine??throw new ArgumentException("Native extension missing.");
        var approval=AppWindowCapture.CreateApproval(config.ApprovedApps??throw new ArgumentException("Approved window required."));
        if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new IOException("Previous native GPU session is still releasing resources.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);var token=stop.Token;
        var tasks=new List<Task>();
        var start=new TaskCompletionSource<NativeVideoStart>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startupBarrier=new NativeStartupBarrier();
        var failure=new NativeWorkerFailure();
        long startup=Stopwatch.GetTimestamp();
        void Report(int worker,Exception e)
        {
            if(!token.IsCancellationRequested&&failure.TryReport(worker,e))
            {
                NativeDiagnosticLog.Write("native.worker.failure",worker,e.HResult,e is OperationCanceledException?1:0,Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
                string label=worker switch{1=>"video capture/encode",2=>"GPU audio mixer",3=>"AAC encoder",4=>"FLV mux",5=>"startup timeout",_=>"session setup"};
                status($"Native {label} failed (HRESULT 0x{e.HResult:X8}).");
            }
        }
        async Task Observe(int worker,Func<Task> run)
        {
            try{await run();if(!token.IsCancellationRequested)throw new IOException("Native worker ended unexpectedly.");}
            catch(Exception e){Report(worker,e);throw;}
        }
        var queue=Channel.CreateBounded<FlvPacket>(new BoundedChannelOptions(64){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
        long pendingBytes=0;int pendingPackets=0;
        void Emit(FlvPacket packet)
        {
            token.ThrowIfCancellationRequested();
            int count=Interlocked.Increment(ref pendingPackets);
            long bytes=Interlocked.Add(ref pendingBytes,packet.Raw.Length);
            if(bytes>8*1024*1024||!queue.Writer.TryWrite(packet))
            {Interlocked.Decrement(ref pendingPackets);Interlocked.Add(ref pendingBytes,-packet.Raw.Length);NativeDiagnosticLog.Write("native.queue.failure",count,bytes);throw new IOException("Native encoded media queue overflow.");}
        }
        using var feed=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
        using var close=token.Register(feed.Dispose);
        try
        {
            await feed.ConnectAsync(IPAddress.Loopback,feedPort,token);
            var video=Observe(1,()=>Worker(()=>{using var module=new NativeEngineModule(install);module.RunApprovedVideo(config,approval,start,startupBarrier.AudioReady,Emit,appState,token);}));
            tasks.Add(video);
            async Task Audio()
            {
                using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start(1);
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                var mixer=Observe(2,()=>Task.Run(()=>GpuAudioPipeline.RunAsync(config,listener,null,()=>true,muted,gameDb,micDb,audioState,status,token)));
                using var peer=new TcpClient(AddressFamily.InterNetwork){NoDelay=true,ReceiveTimeout=25000};
                using var dispose=token.Register(peer.Dispose);
                try
                {
                    await peer.ConnectAsync(IPAddress.Loopback,port,token);
                    var aac=Observe(3,()=>Worker(()=>{using var module=new NativeEngineModule(install);module.RunLiveAac(peer.GetStream(),start.Task,startupBarrier,Emit,token);}));
                    try{await await Task.WhenAny(mixer,aac);}
                    catch(Exception e){Report(3,e);throw;}
                    finally{stop.Cancel();peer.Dispose();try{await Task.WhenAll(mixer,aac);}catch{}}
                }
                catch(Exception e){Report(2,e);throw;}
                finally{stop.Cancel();listener.Stop();try{await mixer;}catch{}}
            }
            tasks.Add(Observe(2,Audio));
            async Task Mux()
            {
                var begin=await start.Task.WaitAsync(token);
                var output=feed.GetStream();var interleave=new NativePacketInterleaver();
                async Task Write(byte[] data)
                {
                    token.ThrowIfCancellationRequested();
                    if(AppWindowCapture.Foreground(approval)!=begin.Identity){NativeDiagnosticLog.Write("privacy.stop");throw new IOException("Approved window lost focus; native media output stopped.");}
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(3));
                    await output.WriteAsync(data,deadline.Token);
                }
                await Write(NativeFlvMuxer.Header());await Write(NativeFlvMuxer.AvcConfig(begin.Sps,begin.Pps).Raw);
                await Write(NativeFlvMuxer.AacConfig().Raw);
                long lastReport=Stopwatch.GetTimestamp();
                await foreach(var packet in queue.Reader.ReadAllAsync(token))
                {
                    Interlocked.Decrement(ref pendingPackets);Interlocked.Add(ref pendingBytes,-packet.Raw.Length);
                    IReadOnlyList<FlvPacket> outputPackets;
                    try{outputPackets=interleave.Offer(packet);}
                    catch{NativeDiagnosticLog.Write("native.mux.failure",packet.Type,packet.Timestamp,interleave.PendingPackets,interleave.PendingBytes);throw;}
                    foreach(var item in outputPackets)
                    {
                        await Write(item.Raw);
                        if(startupBarrier.MarkWritten(item.Type))
                        {
                            NativeDiagnosticLog.Write("native.session.ready",Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
                            mediaReady();status("Native video and audio ready; opening outputs.");
                        }
                    }
                    if(Stopwatch.GetElapsedTime(lastReport).TotalSeconds>=1){NativeDiagnosticLog.Write("native.queue.sample",Volatile.Read(ref pendingPackets),Interlocked.Read(ref pendingBytes),interleave.PendingPackets,interleave.PendingBytes,packet.Timestamp);lastReport=Stopwatch.GetTimestamp();}
                }
            }
            tasks.Add(Observe(4,Mux));
            async Task StartupWatchdog(){await startupBarrier.MediaReady.WaitAsync(TimeSpan.FromSeconds(25),token);await Task.Delay(Timeout.InfiniteTimeSpan,token);}
            tasks.Add(Observe(5,StartupWatchdog));
            await Task.WhenAny(tasks.Append((Task)failure.Signal));
            ct.ThrowIfCancellationRequested();
            failure.ThrowIfReported();
            throw new IOException("Native media worker ended unexpectedly.");
        }
        catch(Exception e) when(!ct.IsCancellationRequested){Report(6,e);failure.ThrowIfReported();throw;}
        finally
        {
            NativeDiagnosticLog.Write("native.session.stop",ct.IsCancellationRequested?1:0,failure.Worker,Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
            stop.Cancel();feed.Dispose();queue.Writer.TryComplete();
            var all=Task.WhenAll(tasks);
            try{await all.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            if(all.IsCompleted)Interlocked.Exchange(ref busy,0);
            else _=all.ContinueWith(t=>{_ = t.Exception;Interlocked.Exchange(ref busy,0);},TaskScheduler.Default);
        }
    }
}

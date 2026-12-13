using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class GpuAudioPipeline
{
    private const int Bytes=3840; // 20 ms stereo s16 at 48 kHz
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    private static bool Held(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
    [DllImport("avrt.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr AvSetMmThreadCharacteristics(string taskName,out uint taskIndex);
    [DllImport("avrt.dll")]private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr CreateWaitableTimerEx(IntPtr attributes,string? name,uint flags,uint access);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool SetWaitableTimer(IntPtr timer,ref long due,int period,IntPtr completion,IntPtr arg,bool resume);
    private sealed class AudioTimer:WaitHandle
    {
        internal AudioTimer(IntPtr handle){SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(handle,true);}
        internal static AudioTimer? TryOpen()
        {
            var handle=CreateWaitableTimerEx(IntPtr.Zero,null,2,0x00100002);
            if(handle==IntPtr.Zero)return null;
            return new AudioTimer(handle);
        }
        internal bool Arm(long remainingTicks)
        {
            // Windows timers accept relative 100 ns units. Round up; never spin.
            long due=-Math.Max(1L,(long)Math.Ceiling(remainingTicks*(10_000_000.0/Stopwatch.Frequency)));
            return SetWaitableTimer(SafeWaitHandle.DangerousGetHandle(),ref due,0,IntPtr.Zero,IntPtr.Zero,false);
        }
    }
    private readonly record struct PendingAudio(long Sequence,long At,AppWindowIdentity? Identity,bool Game,bool Mic,long GameRevision,long MicRevision,bool Submitted,bool Quiet);
    // A 60 ms startup reservoir absorbs producer bursts and scheduling jitter.
    private sealed class Mailbox
    {
        private readonly PcmBlockQueue<AppWindowIdentity?> queue=new(Bytes,3,8,240);
        internal void Offer(byte[] block,AppWindowIdentity? id=null)=>queue.Offer(block,id,Environment.TickCount64);
        internal AppWindowIdentity? Take(byte[] output)=>queue.Take(output,Environment.TickCount64,out var identity)?identity:null;
        internal void Clear()=>queue.Clear();
        internal (long Underflows,long Overflows,long Expired) Counters=>queue.Counters;
    }
    // DirectShow is still the CPU device capture/format adapter, not the mixer.
    // Selected-app capture bypasses FFmpeg completely and uses approved WASAPI blocks.
    private static async Task Device(string ffmpeg,string device,Mailbox box,PushToTalkGate? ptt,int key,Func<bool> ready,CancellationToken ct,Func<bool>? allowed=null)
    {
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-hide_banner","-nostdin","-loglevel","error","-f","dshow","-i","audio="+device,"-vn","-ac","2","-ar","48000","-c:a","pcm_s16le","-f","s16le","pipe:1"})info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new IOException("PCM device capture could not start.");
        void Kill(){try{if(!p.HasExited)p.Kill(true);}catch{}}
        using var registration=ct.Register(Kill);
        p.ErrorDataReceived+=(_,_)=>{};p.BeginErrorReadLine();
        var block=new byte[Bytes];
        try
        {
            while(!ct.IsCancellationRequested)
            {
                bool before=(ptt?.Observe(Held(key),ready())??true)&&(allowed?.Invoke()??true);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                await p.StandardOutput.BaseStream.ReadExactlyAsync(block,deadline.Token);
                bool captured=ptt?.FilterBlock(block,before,Held(key),ready())??before;
                if(!captured||!(allowed?.Invoke()??true)){Array.Clear(block);box.Clear();}
                else box.Offer(block);
            }
        }
        finally{Array.Clear(block);Kill();try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}}
    }
    internal static async Task RunAsync(CaptureConfig config,TcpListener listener,PushToTalkGate? ptt,Func<bool> ready,
        Func<bool> muted,Func<int> gameDb,Func<int> micDb,Action<string> appState,Action<string> status,CancellationToken ct)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=stop.Token;
        using var module=new NativeEngineModule(config.NativeEngine??throw new ArgumentException("GPU audio extension missing."));
        module.OpenAudio(config.NativeAudioBackend,config.NativeAudioAdapter);
        var gameBox=new Mailbox();var micBox=new Mailbox();
        bool MicAllowed()=>ptt!=null?ptt.IsOpen&&ptt.Armed&&Held(config.PushToTalkKey)&&ready():!muted();
        bool selected=config.SelectedAppAudioEnabled&&config.ApprovedApps!=null;
        var approved=selected?AppWindowCapture.CreateApproval(config.ApprovedApps!):null;
        var workers=new List<Task>();
        int micBlocks=0,micNonzero=0;
        void OfferMic(byte[] block){Interlocked.Increment(ref micBlocks);if(Array.Exists(block,b=>b!=0))Interlocked.Increment(ref micNonzero);micBox.Offer(block);}
        if(selected)workers.Add(Task.Run(()=>SelectedAppAudio.CaptureBlocksAsync(config.ApprovedApps!,appState,token,(block,id)=>{gameBox.Offer(block,id);return Task.CompletedTask;},status)));
        else if(config.NativeGameEndpoint!=null)workers.Add(Task.Run(()=>NativeWasapiInput.Capture(config.NativeGameEndpoint,block=>gameBox.Offer(block),token)));
        else if(!string.IsNullOrWhiteSpace(config.AudioDevice))workers.Add(Task.Run(()=>Device(config.Ffmpeg,config.AudioDevice,gameBox,null,0,ready,token)));
        if(config.NativeMicEndpoint!=null)
        {
            if(ptt!=null&&!(config.NativeFull&&config.NativeEngine?.Version is "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))throw new InvalidOperationException("WASAPI PTT requires native v0.1.3.");
            workers.Add(Task.Run(()=>NativeWasapiInput.Capture(config.NativeMicEndpoint,OfferMic,token,ptt==null?()=>!muted():()=>ptt.Observe(Held(config.PushToTalkKey),ready()),()=>status("WASAPI microphone endpoint opened; capture gate follows mute/PTT."))));
        }
        else if(config.MicrophoneDevice!=null)workers.Add(Task.Run(()=>Device(config.Ffmpeg,config.MicrophoneDevice,micBox,ptt,config.PushToTalkKey,ready,token,()=>ptt!=null||!muted())));
        if(config.NativeMicEndpoint==null&&config.MicrophoneDevice==null)status("Microphone: no separate input selected.");
        bool GameAllowed(AppWindowIdentity? id)=>!selected||id.HasValue&&AppWindowCapture.Foreground(approved!)==id;
        void Output()
        {
            using var client=listener.AcceptTcpClientAsync(token).AsTask().GetAwaiter().GetResult();listener.Stop();
            using var close=token.Register(client.Dispose);
            var stream=client.GetStream();
            var g=new byte[Bytes];var m=new byte[Bytes];var output=new byte[Bytes];
            using var highTimer=AudioTimer.TryOpen();
            var waits=highTimer!=null?new WaitHandle[]{token.WaitHandle,highTimer}:null;
            var clock=new PcmSampleClock(Stopwatch.Frequency,Stopwatch.GetTimestamp());
            double wakeMax=0,writeTotal=0,writeMax=0;int clockResets=0,lateTicks=0;
            bool NextTick(out bool reset)
            {
                long target=clock.Next(Stopwatch.GetTimestamp(),out reset);
                while(!token.IsCancellationRequested)
                {
                    long remaining=target-Stopwatch.GetTimestamp();
                    if(remaining<=0)
                    {
                        double late=-remaining*1000.0/Stopwatch.Frequency;
                        wakeMax=Math.Max(wakeMax,late);if(late>=20)lateTicks++;
                        return true;
                    }
                    if(highTimer!=null&&waits!=null&&highTimer.Arm(remaining))
                    {
                        if(WaitHandle.WaitAny(waits)==0)return false;
                    }
                    else if(token.WaitHandle.WaitOne(Math.Max(1,(int)Math.Ceiling(remaining*1000.0/Stopwatch.Frequency))))return false;
                }
                return false;
            }
            var mmcss=module.HasBufferedAudio?AvSetMmThreadCharacteristics("Audio",out _):IntPtr.Zero;
            var pending=new PendingAudio[2];long sequence=0,gameRevision=0,lastMicRevision=-1;int privacyDrops=0;
            AppWindowIdentity? lastForeground=null;
            void ObserveForeground(){if(!selected)return;var current=AppWindowCapture.Foreground(approved!);if(current!=lastForeground){lastForeground=current;gameRevision++;gameBox.Clear();}}
            long MicRevision()=>ptt?.Revision??config.MicrophoneRevision?.Invoke()??0;
            if(module.HasBufferedAudio)status($"GPU audio: sequence-numbered mixer · 40 ms pipeline · MMCSS {(mmcss!=IntPtr.Zero?"active":"unavailable")}.");
            status($"Audio pacing: sample-count QPC deadlines · {(highTimer!=null?"high-resolution one-shot timer":"cancellable timed wait")}.");
            long start=Environment.TickCount64,last=start;int count=0,contention=0,quiet=0;double total=0,max=0;
            status($"Native audio active: CPU PCM capture -> {(config.NativeAudioBackend==1?"D3D12 compute":config.NativeAudioBackend==3?"SSE2":"D3D11 compute")} resample/mix/gain/limit -> 48 kHz stereo PCM.");
            try
            {
                bool reset=false;
                do
                {
                    if(reset)
                    {
                        // Large stall: discard stale captured/pending samples, not an unbounded burst.
                        gameBox.Clear();micBox.Clear();Array.Clear(pending);gameRevision++;clockResets++;
                    }
                    if(module.HasBufferedAudio)ObserveForeground();
                    long capturedAt=Environment.TickCount64,capturedMicRevision=MicRevision();
                    if(module.HasBufferedAudio&&capturedMicRevision!=lastMicRevision){micBox.Clear();lastMicRevision=capturedMicRevision;}
                    var id=gameBox.Take(g);micBox.Take(m);
                    bool gameAllowed=GameAllowed(id),micAllowed=MicAllowed();
                    if(!gameAllowed){Array.Clear(g);if(selected&&(id.HasValue||AppWindowCapture.Foreground(approved!)==null))gameBox.Clear();}
                    if(!micAllowed){Array.Clear(m);micBox.Clear();}
                    float gg=(float)Math.Pow(10,gameDb()/20.0),mg=(float)Math.Pow(10,micDb()/20.0);
                    long began=Stopwatch.GetTimestamp();
                    bool gameSignal=Array.Exists(g,b=>b!=0),micSignal=Array.Exists(m,b=>b!=0);
                    if(module.HasBufferedAudio)
                    {
                        // Read the exact block scheduled two ticks ago, not the newest result.
                        // A rejected/late block is silence; never replay older PCM or bypass the gate.
                        long rev=capturedMicRevision;var prior=pending[(int)(sequence%2)];Array.Clear(output);
                        if(sequence>=2&&prior.Sequence==sequence-2)
                        {
                            if(prior.Quiet)quiet++;
                            else if(!prior.Submitted)contention++;
                            else if(!module.ReadAudio(prior.Sequence,output))contention++;
                            else if(Environment.TickCount64-prior.At>100||prior.Game&&(prior.GameRevision!=gameRevision||!GameAllowed(prior.Identity))||prior.Mic&&(!MicAllowed()||prior.MicRevision!=MicRevision())){Array.Clear(output);privacyDrops++;}
                        }
                        else quiet++;
                        if(!MicAllowed()||rev!=MicRevision()){Array.Clear(m);micSignal=false;micBox.Clear();}
                        if(!GameAllowed(id)){Array.Clear(g);gameSignal=false;}
                        bool silent=!gameSignal&&!micSignal;
                        bool submitted=!silent&&module.SubmitAudio(g,m,selected?882:960,gg,mg,sequence);
                        pending[(int)(sequence%2)]=new(sequence,capturedAt,id,gameSignal,micSignal,gameRevision,rev,submitted,silent);
                        sequence++;
                        ObserveForeground();
                        // Recheck the delayed block immediately before exposing it to AAC.
                        if(sequence>2&&(prior.Game&&!GameAllowed(prior.Identity)||prior.Mic&&(!MicAllowed()||prior.MicRevision!=MicRevision())))Array.Clear(output);
                    }
                    else if(!gameSignal&&!micSignal){Array.Clear(output);quiet++;}
                    else if(!module.MixAudio(g,m,output,selected?882:960,gg,mg))contention++;
                    double elapsed=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                    count++;total+=elapsed;max=Math.Max(max,elapsed);
                    if(elapsed>60){NativeDiagnosticLog.Write("native.audio.mixer.stall",elapsed);Array.Clear(output);contention++;}
                    // Fail closed if approval or mute changes while the GPU is processing.
                    if(!module.HasBufferedAudio&&(gameAllowed&&!GameAllowed(id)||micAllowed&&!MicAllowed()))Array.Clear(output);
                    if(!MicAllowed())micBox.Clear();
                    // The independently authorized short cue contains no captured audio.
                    config.TransitionCue?.Mix(output);
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(Environment.TickCount64-start<15000&&Array.TrueForAll(output,b=>b==0)?15:3));
                    long writeBegan=Stopwatch.GetTimestamp();
                    stream.WriteAsync(output.AsMemory(),deadline.Token).AsTask().GetAwaiter().GetResult();
                    double writeMs=Stopwatch.GetElapsedTime(writeBegan).TotalMilliseconds;
                    writeTotal+=writeMs;writeMax=Math.Max(writeMax,writeMs);
                    long now=Environment.TickCount64;
                    if(now-last>=5000){NativeDiagnosticLog.Write("audio.timing",count*1000.0/(now-last),total/count,max);var q=micBox.Counters;var gq=gameBox.Counters;NativeDiagnosticLog.Write("audio.pcm.queue",q.Underflows,q.Overflows,q.Expired,gq.Underflows,gq.Overflows,gq.Expired);status($"GPU audio: {count*1000.0/(now-last):F1} blocks/s · dispatch + readback {total/count:F2} ms avg / {max:F2} ms max · mic queue underrun/overflow/expired {q.Underflows}/{q.Overflows}/{q.Expired}.");NativeDiagnosticLog.Write("native.audio.contention",contention,quiet,count);if(contention>0)status($"GPU audio contention: {contention} late blocks replaced by silence.");if(status!=null)status($"Audio inputs: game queue underrun/overflow/expired {gq.Underflows}/{gq.Overflows}/{gq.Expired} · microphone {(ptt!=null?(ptt.Armed?(MicAllowed()?"PTT held":"PTT armed; silent"):"PTT disabled"):(MicAllowed()?"enabled":"muted"))} · quiet blocks {quiet}/{count}.");if(config.NativeMicEndpoint!=null){int accepted=Interlocked.Exchange(ref micBlocks,0),signal=Interlocked.Exchange(ref micNonzero,0);status($"WASAPI mic: {accepted} gate-approved blocks · {signal} nonzero · {(MicAllowed()?"gate open":"gate closed")}");NativeDiagnosticLog.Write("native.mic.signal",accepted,signal,MicAllowed()?1:0);}if(module.HasBufferedAudio)NativeDiagnosticLog.Write("native.audio.buffered",privacyDrops,40);NativeDiagnosticLog.Write("audio.clock",wakeMax,lateTicks,clockResets,writeTotal/count,writeMax);status($"Audio clock: wake lateness {wakeMax:F2} ms max · late ticks {lateTicks} · clock resets {clockResets} · TCP write {writeTotal/count:F2} ms avg / {writeMax:F2} ms max.");last=now;count=0;contention=quiet=privacyDrops=0;total=0;max=0;wakeMax=writeTotal=writeMax=0;lateTicks=clockResets=0;}
                }while(NextTick(out reset)&&!token.IsCancellationRequested);
            }
            finally{if(mmcss!=IntPtr.Zero)AvRevertMmThreadCharacteristics(mmcss);Array.Clear(g);Array.Clear(m);Array.Clear(output);}
        }
        var outputTask=Task.Factory.StartNew(Output,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);workers.Add(outputTask);
        try
        {
            var first=await Task.WhenAny(workers);await first;
            if(!ct.IsCancellationRequested)throw new IOException("GPU audio worker ended unexpectedly.");
        }
        finally
        {
            stop.Cancel();listener.Stop();
            try{await Task.WhenAll(workers);}catch{}
            finally{gameBox.Clear();micBox.Clear();}
        }
    }
}

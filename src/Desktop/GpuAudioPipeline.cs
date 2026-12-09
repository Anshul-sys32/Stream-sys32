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
    private sealed class Mailbox
    {
        private readonly object gate=new();
        private readonly byte[] data=new byte[Bytes];
        private long at;
        private bool available;
        private AppWindowIdentity? identity;
        internal void Offer(byte[] block,AppWindowIdentity? id=null)
        {
            lock(gate){Array.Clear(data);Buffer.BlockCopy(block,0,data,0,block.Length);identity=id;at=Environment.TickCount64;available=true;}
        }
        internal AppWindowIdentity? Take(byte[] output)
        {
            lock(gate)
            {
                Array.Clear(output);
                if(!available||Environment.TickCount64-at>60){available=false;return null;}
                available=false;Buffer.BlockCopy(data,0,output,0,Bytes);return identity;
            }
        }
    }
    // DirectShow is still the CPU device capture/format adapter, not the mixer.
    // Selected-app capture bypasses FFmpeg completely and uses approved WASAPI blocks.
    private static async Task Device(string ffmpeg,string device,Mailbox box,PushToTalkGate? ptt,int key,Func<bool> ready,CancellationToken ct)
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
                bool before=ptt?.Observe(Held(key),ready())??true;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                await p.StandardOutput.BaseStream.ReadExactlyAsync(block,deadline.Token);
                if(ptt!=null)ptt.FilterBlock(block,before,Held(key),ready());
                box.Offer(block);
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
        module.OpenAudio();
        var gameBox=new Mailbox();var micBox=new Mailbox();
        bool selected=config.SelectedAppAudioEnabled&&config.ApprovedApps!=null;
        var approved=selected?AppWindowCapture.CreateApproval(config.ApprovedApps!):null;
        var workers=new List<Task>();
        if(selected)workers.Add(Task.Run(()=>SelectedAppAudio.CaptureBlocksAsync(config.ApprovedApps!,appState,token,(block,id)=>{gameBox.Offer(block,id);return Task.CompletedTask;},status)));
        else if(config.NativeGameEndpoint!=null)workers.Add(Task.Run(()=>NativeWasapiInput.Capture(config.NativeGameEndpoint,block=>gameBox.Offer(block),token)));
        else if(!string.IsNullOrWhiteSpace(config.AudioDevice))workers.Add(Task.Run(()=>Device(config.Ffmpeg,config.AudioDevice,gameBox,null,0,ready,token)));
        if(config.NativeMicEndpoint!=null)
        {
            if(ptt!=null&&!(config.NativeFull&&config.NativeEngine?.Version is "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1"))throw new InvalidOperationException("WASAPI PTT requires native v0.1.3.");
            workers.Add(Task.Run(()=>NativeWasapiInput.Capture(config.NativeMicEndpoint,block=>micBox.Offer(block),token,ptt==null?null:()=>ptt.Observe(Held(config.PushToTalkKey),ready()))));
        }
        else if(config.MicrophoneDevice!=null)workers.Add(Task.Run(()=>Device(config.Ffmpeg,config.MicrophoneDevice,micBox,ptt,config.PushToTalkKey,ready,token)));
        bool MicAllowed()=>ptt!=null?ptt.IsOpen&&ptt.Armed&&Held(config.PushToTalkKey)&&ready():!muted();
        bool GameAllowed(AppWindowIdentity? id)=>!selected||id.HasValue&&AppWindowCapture.Foreground(approved!)==id;
        async Task Output()
        {
            using var client=await listener.AcceptTcpClientAsync(token);listener.Stop();
            using var close=token.Register(client.Dispose);
            var stream=client.GetStream();
            var g=new byte[Bytes];var m=new byte[Bytes];var output=new byte[Bytes];
            using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            long start=Environment.TickCount64,last=start;int count=0;double total=0,max=0;
            status("Native GPU audio active: CPU PCM capture -> D3D11 compute resample/mix/gain/limit -> 48 kHz stereo PCM.");
            try
            {
                do
                {
                    var id=gameBox.Take(g);micBox.Take(m);
                    bool gameAllowed=GameAllowed(id),micAllowed=MicAllowed();
                    if(!gameAllowed)Array.Clear(g);
                    if(!micAllowed)Array.Clear(m);
                    float gg=(float)Math.Pow(10,gameDb()/20.0),mg=(float)Math.Pow(10,micDb()/20.0);
                    long began=Stopwatch.GetTimestamp();
                    module.MixAudio(g,m,output,selected?882:960,gg,mg);
                    double elapsed=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                    count++;total+=elapsed;max=Math.Max(max,elapsed);
                    if(config.NativeFull&&elapsed>60){Array.Clear(output);NativeDiagnosticLog.Write("native.audio.mixer.stall",elapsed);}
                    // Fail closed if approval or mute changes while the GPU is processing.
                    if(gameAllowed&&!GameAllowed(id)||micAllowed&&!MicAllowed())Array.Clear(output);
                    // The independently authorized short cue contains no captured audio.
                    config.TransitionCue?.Mix(output);
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(Environment.TickCount64-start<15000&&Array.TrueForAll(output,b=>b==0)?15:3));
                    await stream.WriteAsync(output,deadline.Token);
                    long now=Environment.TickCount64;
                    if(now-last>=5000){NativeDiagnosticLog.Write("audio.timing",count*1000.0/(now-last),total/count,max);status($"GPU audio: {count*1000.0/(now-last):F1} blocks/s · dispatch + readback {total/count:F2} ms avg / {max:F2} ms max.");last=now;count=0;total=0;max=0;}
                }while(await timer.WaitForNextTickAsync(token));
            }
            finally{Array.Clear(g);Array.Clear(m);Array.Clear(output);}
        }
        var outputTask=Output();workers.Add(outputTask);
        try
        {
            var first=await Task.WhenAny(workers);await first;
            if(!ct.IsCancellationRequested)throw new IOException("GPU audio worker ended unexpectedly.");
        }
        finally
        {
            stop.Cancel();listener.Stop();
            try{await Task.WhenAll(workers);}catch{}
        }
    }
}

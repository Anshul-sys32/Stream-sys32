using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

/// <summary>Local PCM microphone feed. The encoder never receives raw microphone
/// audio in PTT mode unless the hold gate authorizes the block. No hook, key
/// interception, remote transport, or fallback to an ungated input.</summary>
internal static class PushToTalkSource
{
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int virtualKey);
    private static bool Held(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
    internal const int BlockBytes=48000*2*2/100; // 10 ms, stereo signed 16-bit PCM
    internal static async Task PublishAsync(string ffmpeg,string device,int key,PushToTalkGate gate,Func<bool> ready,TcpListener listener,CancellationToken ct)
    {
        if(!PushToTalkGate.ValidKey(key))throw new ArgumentException("Invalid PTT key.");
        using var client=await listener.AcceptTcpClientAsync(ct);listener.Stop();
        using var close=ct.Register(client.Dispose);
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // Optional thread_queue_size deliberately omitted in this single-input worker.
        foreach(var arg in new[]{"-hide_banner","-nostdin","-loglevel","error","-f","dshow","-i","audio="+device,"-vn","-ac","2","-ar","48000","-c:a","pcm_s16le","-f","s16le","pipe:1"})info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Microphone capture could not start.");
        void Kill(){try{if(!process.HasExited)process.Kill(true);}catch{}}
        using var kill=ct.Register(Kill);
        process.ErrorDataReceived+=(_,_)=>{};process.BeginErrorReadLine();
        var input=process.StandardOutput.BaseStream;
        var output=client.GetStream();
        var block=new byte[BlockBytes];
        try
        {
            while(!ct.IsCancellationRequested)
            {
                // Check both ends of the block. Never pass audio from a block
                // spanning a transition into speech. Driver and encoder buffering
                // may still delay previously authorized samples.
                bool beganOpen=gate.Observe(Held(key),ready());
                using var readDeadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                readDeadline.CancelAfter(TimeSpan.FromSeconds(3));
                await input.ReadExactlyAsync(block,readDeadline.Token);
                bool endedOpen=gate.Observe(Held(key),ready());
                if(!beganOpen||!endedOpen)Array.Clear(block);
                using var writeDeadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                writeDeadline.CancelAfter(TimeSpan.FromSeconds(3));
                await output.WriteAsync(block,writeDeadline.Token);
            }
        }
        finally
        {
            gate.SetArmed(false);
            Array.Clear(block);Kill();
            try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}
        }
    }
}

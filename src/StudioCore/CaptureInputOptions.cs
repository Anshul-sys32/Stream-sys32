using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace StreamSys32.Studio;

public static class CaptureInputOptions
{
    // Queue size is an optional optimization, not a requirement for input.
    // Some FFmpeg versions accept it only on muxer outputs. Never move an
    // input queue setting to an output or infer support from version strings.
    public static string[] Queue(bool supported,int packets)
        =>supported&&packets>0?new[]{"-thread_queue_size",packets.ToString(CultureInfo.InvariantCulture)}:Array.Empty<string>();

    public static string[] RawVideo(bool supported,int packets,int width,int height,int fps,string pixelFormat,string endpoint)
        =>Queue(supported,packets).Concat(new[]{"-f","rawvideo","-pixel_format",pixelFormat,"-video_size",$"{width}x{height}","-framerate",fps.ToString(CultureInfo.InvariantCulture),"-i",endpoint}).ToArray();

    // Open a genuine local TCP rawvideo source and a second synthetic input,
    // just as the desktop capture process does. The optional queue flag is
    // tested before the input. No devices, platform servers or private data.
    public static async Task<bool> ProbeTcpAsync(string executable,bool queue,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var token=timeout.Token;
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start(1);
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var a in new[]{"-hide_banner","-nostdin","-loglevel","error"}.Concat(
            RawVideo(queue,2,32,32,30,"bgr0",$"tcp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}")).Concat(
            new[]{"-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000","-map","0:v:0","-map","1:a:0","-t","0.1","-f","null","-"}))
            info.ArgumentList.Add(a);
        using var p=Process.Start(info)??throw new InvalidOperationException("Could not open FFmpeg.");
        using var kill=token.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});
        async Task Supply()
        {
            try
            {
                using var peer=await listener.AcceptTcpClientAsync(token);
                var stream=peer.GetStream();
                await stream.WriteAsync(new byte[32*32*4*8],token);
                peer.Client.Shutdown(SocketShutdown.Send);
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){}
            catch(SocketException){}
            catch(System.IO.IOException){}
        }
        var supply=Supply();
        try
        {
            var err=p.StandardError.ReadToEndAsync(token);var output=p.StandardOutput.ReadToEndAsync(token);
            await p.WaitForExitAsync(token);
            await err;await output;
            return p.ExitCode==0;
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return false;}
        finally
        {
            timeout.Cancel();listener.Stop();
            try{await supply;}catch{}
            try{if(!p.HasExited)p.Kill(true);}catch{}
        }
    }
}

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed class RemoteCameraEffects : IDisposable
{
    private const int MaxFrame=256*1024;
    private readonly TcpClient client;
    private readonly SslStream tls;
    private int disposed;
    private RemoteCameraEffects(TcpClient client,SslStream tls){this.client=client;this.tls=tls;}

    public static bool UsePhone(RouteMode mode,bool publishing,bool experimentalEnabled)=>experimentalEnabled&&publishing&&(mode is RouteMode.Android or RouteMode.AndroidFanout);

    public static async Task<RemoteCameraEffects> OpenAsync(RouteConfig route,CameraEffect effect,int strength,CancellationToken ct)
    {
        if(route.Mode is not (RouteMode.Android or RouteMode.AndroidFanout)||route.Adapter==null||route.Phone==null||
           effect==CameraEffect.None||strength is <1 or >5)throw new ArgumentException("Phone AI requires a paired relay and an enabled background effect.");
        // Only checksum verification on the PC; no desktop inference session is created.
        var model=await Task.Run(()=>CameraEffects.VerifiedModel(CameraEffects.ModelPath),ct);
        var client=new TcpClient(AddressFamily.InterNetwork);
        SslStream? tls=null;
        try
        {
            client.NoDelay=true;
            client.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(route.Adapter.Index));
            client.Client.Bind(new IPEndPoint(route.Adapter.Address,0));
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(40));
            using var cancel=deadline.Token.Register(client.Dispose);
            await client.ConnectAsync(route.Phone.Address,route.Phone.Port,deadline.Token);
            var pin=Convert.FromHexString(route.Fingerprint);
            tls=new SslStream(client.GetStream(),false,(_,cert,_,_)=>PairingCertificate.Matches(cert,pin));
            await tls.AuthenticateAsClientAsync(RelayTls.Options(route.Phone.Address),deadline.Token);
            var header=Encoding.ASCII.GetBytes($"SS32/AI/1\n{route.Token}\n{(effect==CameraEffect.Blur?"blur":"remove")}\n{strength}\n");
            await tls.WriteAsync(header,deadline.Token);
            await WritePacket(tls,model,deadline.Token);
            var ack=new byte[3];
            await tls.ReadExactlyAsync(ack,deadline.Token);
            if(!ack.AsSpan().SequenceEqual("OK\n"u8))throw new IOException("Phone AI did not acknowledge readiness.");
            return new RemoteCameraEffects(client,tls);
        }
        catch
        {
            tls?.Dispose();client.Dispose();throw;
        }
    }
    private static async Task WritePacket(Stream stream,byte[] bytes,CancellationToken ct)
    {
        var prefix=new byte[4];BinaryPrimitives.WriteInt32BigEndian(prefix,bytes.Length);
        await stream.WriteAsync(prefix,ct);await stream.WriteAsync(bytes,ct);await stream.FlushAsync(ct);
    }
    private async Task<byte[]> ProcessFrame(byte[] jpeg,CancellationToken ct)
    {
        if(jpeg.Length is <4 or >MaxFrame)throw new IOException("Camera frame too large.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        using var close=deadline.Token.Register(Dispose);
        await WritePacket(tls,jpeg,deadline.Token);
        var prefix=new byte[4];await tls.ReadExactlyAsync(prefix,deadline.Token);
        int size=BinaryPrimitives.ReadInt32BigEndian(prefix);
        if(size is <4 or >MaxFrame)throw new IOException("Invalid phone AI response size.");
        var result=new byte[size];await tls.ReadExactlyAsync(result,deadline.Token);
        if(result[0]!=255||result[1]!=216||result[^2]!=255||result[^1]!=217)
            throw new IOException("Phone did not return a JPEG frame.");
        return result;
    }
    private static byte[] EncodeJpeg(byte[] rgb)
    {
        var bitmap=BitmapSource.Create(CameraEffects.Width,CameraEffects.Height,96,96,PixelFormats.Rgb24,null,rgb,CameraEffects.Width*3);
        var encoder=new JpegBitmapEncoder{QualityLevel=75};
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=new MemoryStream();
        encoder.Save(stream);return stream.ToArray();
    }

    public async Task PublishAsync(string ffmpeg,string device,TcpListener listener,CancellationToken ct)
    {
        using var stop=ct.Register(Dispose);
        using var local=await listener.AcceptTcpClientAsync(ct);
        listener.Stop();
        using var close=ct.Register(local.Dispose);
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-hide_banner","-nostdin","-loglevel","error","-thread_queue_size","8","-f","dshow","-i","video="+device,
            "-an","-vf",$"fps={CameraEffects.Fps},scale={CameraEffects.Width}:{CameraEffects.Height}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={CameraEffects.Width}:{CameraEffects.Height}:(ow-iw)/2:(oh-ih)/2",
            "-pix_fmt","rgb24","-threads","1","-f","rawvideo","pipe:1"})info.ArgumentList.Add(arg);
        using var capture=Process.Start(info)??throw new IOException("Camera capture failed.");
        void Kill(){try{if(!capture.HasExited)capture.Kill(true);}catch{}}
        using var cancel=ct.Register(Kill);
        capture.ErrorDataReceived+=(_,_)=>{};capture.BeginErrorReadLine();
        try
        {
            // Continuously drain camera capture; retain only the most recent full frame.
            // This bounds latency when inference is slower than camera capture.
            var latest=System.Threading.Channels.Channel.CreateBounded<byte[]>(new System.Threading.Channels.BoundedChannelOptions(1){
                SingleReader=true,SingleWriter=true,FullMode=System.Threading.Channels.BoundedChannelFullMode.DropOldest
            });
            using var pumpStop=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pump=Task.Run(async ()=>{
                try{
                    while(!pumpStop.IsCancellationRequested)
                    {
                        var rgb=new byte[CameraEffects.Width*CameraEffects.Height*3];
                        await capture.StandardOutput.BaseStream.ReadExactlyAsync(rgb,pumpStop.Token);
                        if(!latest.Writer.TryWrite(rgb))break;
                    }
                    latest.Writer.TryComplete();
                }catch(Exception ex){latest.Writer.TryComplete(ex);}
            });
            byte[]? latestProcessed=null;
            var processing=Task.Run(async ()=>{
                await foreach(var rgb in latest.Reader.ReadAllAsync(pumpStop.Token))
                {
                    // Android performs the inference and compositing; the PC only encodes JPEG.
                    var processed=await ProcessFrame(EncodeJpeg(rgb),pumpStop.Token);
                    Volatile.Write(ref latestProcessed,processed);
                }
                if(!pumpStop.IsCancellationRequested)throw new IOException("Camera feed ended.");
            });
            async Task WriteFrames()
            {
                using var stream=local.GetStream();
                using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1.0/CameraEffects.Fps));
                // Pace the compositor independently of inference. Repeat the most recent
                // processed frame if Android is slow, never a raw camera frame.
                while(await timer.WaitForNextTickAsync(pumpStop.Token))
                {
                    var frame=Volatile.Read(ref latestProcessed);
                    if(frame!=null)await stream.WriteAsync(frame,pumpStop.Token);
                }
            }
            var writing=WriteFrames();
            try {await await Task.WhenAny(processing,writing);}
            finally
            {
                pumpStop.Cancel();Dispose();local.Dispose();Kill();
                try{await Task.WhenAll(pump,processing,writing);}catch{}
            }
        }
        finally {Kill();try{await capture.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}}
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        // Close the socket first to interrupt any pending read/write.
        client.Dispose();try{tls.Dispose();}catch{}
    }
}

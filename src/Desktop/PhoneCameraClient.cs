using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StreamSys32.Desktop;

internal static class PhoneCameraClient
{
    internal const string DeviceName="Paired phone camera (SYS32 relay)";
    internal const int MaxAgeMs=250,MaxJpeg=512*1024;
    internal sealed record Frame(byte[] Pixels,long CapturedAt,int AgeMs);
    private static async Task RunConnection(RouteConfig route,Func<Frame,bool> consume,Action<string> status,CancellationToken ct,int noFrameTimeoutMs=0,Action? clear=null)
    {
        if(route.Mode!=RouteMode.AndroidFanout||route.Adapter==null||route.Phone==null)throw new ArgumentException("Phone camera requires standard paired Phone relay.");
        using var handshake=CancellationTokenSource.CreateLinkedTokenSource(ct);
        handshake.CancelAfter(TimeSpan.FromSeconds(8));
        using var connection=await PhoneRelayConnection.OpenAsync(route.Adapter,route.Phone,route.Fingerprint,handshake.Token);
        var tls=connection.Stream;
        using var close=ct.Register(connection.Client.Dispose);
        await tls.WriteAsync(Encoding.ASCII.GetBytes("SS32/CAMERA/1\n"+route.Token+"\n"),handshake.Token);
        await tls.FlushAsync(handshake.Token);
        byte[] ack=new byte[3];await tls.ReadExactlyAsync(ack,handshake.Token);
        if(!ack.AsSpan().SequenceEqual("OK\n"u8))throw new IOException("Phone camera protocol unavailable.");
        handshake.CancelAfter(Timeout.InfiniteTimeSpan);
        status("Phone camera connected; enable camera in the Android relay app.");
        byte[] header=new byte[12],request=new byte[]{1};long last=Environment.TickCount64,lastFrame=last;
        int count=0,dropped=0,maxAge=0;long totalAge=0;
        while(!ct.IsCancellationRequested)
        {
            long started=Environment.TickCount64;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            await tls.WriteAsync(request,deadline.Token);await tls.FlushAsync(deadline.Token);
            await tls.ReadExactlyAsync(header.AsMemory(0,4),deadline.Token);
            int size=BinaryPrimitives.ReadInt32BigEndian(header);
            if(size==-1){clear?.Invoke();}
            else if(size!=0)
            {
                if(size is <4 or >MaxJpeg)throw new IOException("Invalid camera packet size.");
                await tls.ReadExactlyAsync(header.AsMemory(4,8),deadline.Token);
                int age=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4,4)),rotation=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8,4));
                if(age is <0 or >MaxAgeMs||rotation is not (0 or 90 or 180 or 270 or 360 or 450 or 540 or 630))throw new IOException("Invalid camera packet metadata.");
                byte[] jpeg=new byte[size];await tls.ReadExactlyAsync(jpeg,deadline.Token);
                // The full request/response elapsed time is a conservative transport bound.
                long captured=started-age;
                if(Environment.TickCount64-captured<=MaxAgeMs)
                {
                    byte[] pixels=Decode(jpeg,rotation%360,rotation>=360);
                    long ageNow=Environment.TickCount64-captured;
                    if(ageNow<=MaxAgeMs)
                    {
                        count++;totalAge+=ageNow;maxAge=Math.Max(maxAge,(int)ageNow);
                        lastFrame=Environment.TickCount64;
                        if(!consume(new Frame(pixels,captured,(int)ageNow)))return;
                    }
                    else dropped++;
                }
                else dropped++;
            }
            long now=Environment.TickCount64;
            if(noFrameTimeoutMs>0&&now-lastFrame>=noFrameTimeoutMs)throw new IOException("No fresh phone camera frames.");
            if(now-last>=5000)
            {
                status($"Phone camera: {count*1000.0/(now-last):F1} frames/s · estimated age {(count==0?0:totalAge/(double)count):F0} ms avg / {maxAge} ms max · stale drops {dropped}.");
                count=dropped=maxAge=0;totalAge=0;last=now;
            }
            await Task.Delay((int)Math.Max(5,66-(Environment.TickCount64-started)),ct);
        }
    }
    internal static async Task RunAsync(RouteConfig route,NativeCameraMailbox mailbox,CameraEffect effect,Action<string> status,CancellationToken ct)
    {
        using var model=effect==CameraEffect.None?null:new CameraEffects(CameraEffects.ModelPath);
        var rgb=new byte[NativeCameraMailbox.Width*NativeCameraMailbox.Height*3];var mask=new byte[NativeCameraMailbox.MaskBytes];
        bool first=false;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                await RunConnection(route,frame=>{
                    if(model!=null)model.BuildNativeMask(frame.Pixels,rgb,mask);else Array.Fill(mask,(byte)255);
                    if(ct.IsCancellationRequested)return false;
                    if(Environment.TickCount64-frame.CapturedAt<=MaxAgeMs)
                    {
                        mailbox.Offer(frame.Pixels,mask,frame.CapturedAt);
                        if(!first){status("Phone camera first frame ready for native composition.");first=true;}
                    }
                    return true;
                },status,ct,clear:mailbox.Clear);
            }
            catch when(ct.IsCancellationRequested){break;}
            catch(Exception e){status($"Phone camera unavailable ({e.GetType().Name}); camera layer will clear, stream continues. Retrying paired connection.");}
            finally{mailbox.Clear();first=false;}
            try{await Task.Delay(2000,ct);}catch(OperationCanceledException){break;}
        }
    }
    internal static Task PreviewLiveAsync(RouteConfig route,Func<Frame,bool> consume,CancellationToken ct)
        =>RunConnection(route,consume,_=>{},ct,12000);
    internal static async Task<Frame> PreviewAsync(RouteConfig route,CancellationToken ct)
    {
        Frame? frame=null;
        await RunConnection(route,value=>{frame=value;return false;},_=>{},ct);
        return frame??throw new IOException("No camera frame received.");
    }
    private static byte[] Decode(byte[] jpeg,int rotation,bool mirror)
    {
        if(jpeg[0]!=255||jpeg[1]!=216||jpeg[^2]!=255||jpeg[^1]!=217)throw new IOException("Invalid JPEG camera frame.");
        using var stream=new MemoryStream(jpeg,false);
        var decoder=new JpegBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var input=decoder.Frames[0];int sw=input.PixelWidth,sh=input.PixelHeight;
        if(sw is <120 or >1280||sh is <120 or >1280||(long)sw*sh>1280L*720)throw new IOException("Invalid camera dimensions.");
        var bgra=new FormatConvertedBitmap(input,PixelFormats.Bgra32,null,0);
        var raw=new byte[sw*sh*4];bgra.CopyPixels(raw,sw*4,0);
        int rw=rotation is 90 or 270?sh:sw,rh=rotation is 90 or 270?sw:sh;
        int w=NativeCameraMailbox.Width,h=NativeCameraMailbox.Height;
        int dw=Math.Min(w,h*rw/rh),dh=Math.Min(h,w*rh/rw),left=(w-dw)/2,top=(h-dh)/2;
        byte[] result=new byte[NativeCameraMailbox.Bytes];for(int i=3;i<result.Length;i+=4)result[i]=255;
        for(int y=0;y<dh;y++)for(int x=0;x<dw;x++)
        {
            int rx=(mirror?dw-1-x:x)*rw/dw,ry=y*rh/dh;
            int sx=rotation switch {90=>ry,180=>sw-1-rx,270=>sw-1-ry,_=>rx};
            int sy=rotation switch {90=>sh-1-rx,180=>sh-1-ry,270=>rx,_=>ry};
            int from=(sy*sw+sx)*4,to=((top+y)*w+left+x)*4;
            result[to]=raw[from];result[to+1]=raw[from+1];result[to+2]=raw[from+2];
        }
        return result;
    }
}

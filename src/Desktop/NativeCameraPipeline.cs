using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace StreamSys32.Desktop;

// One camera owner per session. Bounded latest-frame mailbox shared across encoder groups.
internal sealed class NativeCameraMailbox
{
    internal const int Width=640,Height=360,Bytes=Width*Height*4,MaskBytes=192*192;
    private readonly object gate=new();
    private readonly byte[] pixels=new byte[Bytes],mask=new byte[MaskBytes];
    private long at,receivedAt,sequence;private bool remote;
    internal void Offer(byte[] frame,byte[] alpha,long? capturedAt=null)
    {
        lock(gate){Buffer.BlockCopy(frame,0,pixels,0,Bytes);Buffer.BlockCopy(alpha,0,mask,0,MaskBytes);receivedAt=Environment.TickCount64;remote=capturedAt.HasValue;at=capturedAt??receivedAt;sequence++;}
    }
    internal bool Copy(byte[] frame,byte[] alpha,ref long seen,out bool changed)
    {
        lock(gate){
            changed=false;long now=Environment.TickCount64;
            if(at==0||now-at>(remote?450:300)||now-receivedAt>(remote?180:300))return false;
            if(seen==sequence)return true;
            Buffer.BlockCopy(pixels,0,frame,0,Bytes);Buffer.BlockCopy(mask,0,alpha,0,MaskBytes);seen=sequence;changed=true;return true;
        }
    }
    internal void Clear(){lock(gate){at=receivedAt=0;Array.Clear(pixels);Array.Clear(mask);}}
}
internal sealed partial class NativeEngineModule
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode)]private delegate int CameraNamesCall([Out]char[] names,int capacity,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode)]private delegate IntPtr CameraOpenCall([MarshalAs(UnmanagedType.LPWStr)]string name,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int CameraReadCall(IntPtr camera,[Out]byte[] frame,int length,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int CameraLayerCall(IntPtr source,int slot,[In]byte[] pixels,int length,[In]byte[] mask,int maskLength,int mode,int strength,float x,float y,float w,float h,float sx,float sy,float cw,float ch);
    internal string[] NativeCameraNames()
    {
        var names=new char[32768];int n=Export<CameraNamesCall>("ss32_camera_names")(names,names.Length,out int error);
        if(n<0||n>=names.Length){NativeDiagnosticLog.Write("native.camera.failure",1,error);throw new IOException("Native camera enumeration failed.");}
        return new string(names,0,n).Split('\n',StringSplitOptions.RemoveEmptyEntries);
    }
    internal void RunNativeCamera(CaptureConfig config,NativeCameraMailbox mailbox,Action<string> status,CancellationToken token)
    {
        var open=Export<CameraOpenCall>("ss32_camera_open");var read=Export<CameraReadCall>("ss32_camera_read");var close=Export<CloseCall>("ss32_camera_close");
        CameraEffects? model=null;
        var frame=new byte[NativeCameraMailbox.Bytes];var mask=new byte[NativeCameraMailbox.MaskBytes];var rgb=new byte[640*360*3];
        int error=0,stage=2;IntPtr camera=IntPtr.Zero;long last=Stopwatch.GetTimestamp(),next=0;int count=0;double total=0,max=0;bool first=false;long lastFrame=0;bool waitingReported=false;
        try{
            stage=1;if(config.CameraBackground!=CameraEffect.None)model=new CameraEffects(CameraEffects.ModelPath);
            status("Native camera: opening selected Media Foundation device.");
            stage=2;camera=open(config.CameraDevice!,out error);if(camera==IntPtr.Zero)throw new IOException("Native camera open failed.");
            NativeDiagnosticLog.Write("native.camera.ready",640,360,(int)config.CameraBackground);
            status("Native camera opened; waiting for first frame.");lastFrame=Environment.TickCount64;
            while(!token.IsCancellationRequested){
                stage=3;int r=read(camera,frame,frame.Length,out error);if(r<0)throw new IOException("Native camera read failed.");if(r==0){if(!waitingReported&&Environment.TickCount64-lastFrame>=2000){status("Native camera: no new sample for 2 seconds. Check virtual camera output.");waitingReported=true;}token.WaitHandle.WaitOne(5);continue;}
                if(Environment.TickCount64<next)continue;next=Environment.TickCount64+(config.CameraBackground==CameraEffect.None?33:67);
                long begin=Stopwatch.GetTimestamp();stage=4;
                if(model!=null)model.BuildNativeMask(frame,rgb,mask);else Array.Fill(mask,(byte)255);
                token.ThrowIfCancellationRequested();mailbox.Offer(frame,mask);lastFrame=Environment.TickCount64;
                if(!first||waitingReported){status(first?"Native camera: frame delivery resumed.":"Native camera: first 640×360 BGRA frame received.");first=true;waitingReported=false;}
                double elapsed=Stopwatch.GetElapsedTime(begin).TotalMilliseconds;count++;total+=elapsed;max=Math.Max(max,elapsed);
                if(Stopwatch.GetElapsedTime(last).TotalSeconds>=5){NativeDiagnosticLog.Write("native.camera.timing",count/Stopwatch.GetElapsedTime(last).TotalSeconds,total/count,max,(int)config.CameraBackground);count=0;total=max=0;last=Stopwatch.GetTimestamp();}
            }
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception e){NativeDiagnosticLog.Write("native.camera.failure",stage,error,e.HResult);status($"Native camera failure: stage {stage}, camera HRESULT 0x{error:X8}, managed HRESULT 0x{e.HResult:X8}.");throw;}
        finally{model?.Dispose();mailbox.Clear();Array.Clear(frame);Array.Clear(mask);Array.Clear(rgb);if(camera!=IntPtr.Zero)close(camera);NativeDiagnosticLog.Write("native.camera.stop");}
    }
}

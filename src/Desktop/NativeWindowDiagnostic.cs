using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed partial class NativeEngineModule
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TextureCaptureOpen(IntPtr hwnd,int width,int height,int borderless);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TextureRead(IntPtr capture,out IntPtr texture,out int age);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TextureEncoderOpen(IntPtr texture,int width,int height,int fps,int bitrate,out int stage,out int error);

    // A bounded local hardware test. Encoded bytes are discarded, never written,
    // previewed or sent to the network. Fail closed on focus/identity loss.
    internal string TestApprovedWindowGpu(IReadOnlyList<AppWindowChoice> choices)
    {
        const int w=1280,h=720,fps=30,kbps=3000;
        var approval=AppWindowCapture.CreateApproval(choices);
        var openCapture=Export<TextureCaptureOpen>(MultiVendor?"ss32_gpu_texture_open_auto":"ss32_gpu_texture_open");
        var readTexture=Export<TextureRead>("ss32_gpu_texture_read");
        var openEncoder=Export<TextureEncoderOpen>(MultiVendor?"ss32_encoder_texture_open":"ss32_nvenc_texture_open");
        var encode=Export<SyntheticFrame>(MultiVendor?"ss32_encoder_texture_frame_basic":"ss32_nvenc_texture_frame");
        var closeEncoder=Export<CloseCall>(MultiVendor?"ss32_encoder_texture_close":"ss32_nvenc_texture_close");
        IntPtr localCapture=IntPtr.Zero,encoder=IntPtr.Zero;
        var encoded=new byte[4*1024*1024];
        var clock=Stopwatch.StartNew();int stage=0,error=0,count=0,missed=0,firstAge=0;
        long bytes=0;double encodeMs=0,maxEncodeMs=0;
        try
        {
            AppWindowIdentity? selected=null;
            while(clock.Elapsed<TimeSpan.FromSeconds(12))
            {
                selected=AppWindowCapture.Foreground(approval);
                if(selected.HasValue)break;
                Thread.Sleep(40);
            }
            if(selected is not {} id)throw new IOException("No approved foreground window.");
            localCapture=openCapture(new IntPtr(id.Handle),w,h,0);
            if(localCapture==IntPtr.Zero){stage=1;error=Error();throw new IOException("Capture open failed.");}
            if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus.");
            var test=Stopwatch.StartNew();
            long next=0;
            while(test.Elapsed<TimeSpan.FromSeconds(5))
            {
                if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus.");
                int r=readTexture(localCapture,out IntPtr texture,out int age);
                if(r<0){stage=2;error=Error();throw new IOException("GPU capture failed.");}
                if(r==1&&texture!=IntPtr.Zero&&age>=0&&age<=180&&AppWindowCapture.Foreground(approval)==id)
                {
                    if(encoder==IntPtr.Zero)
                    {
                        encoder=openEncoder(texture,w,h,fps,kbps,out stage,out error);
                        if(encoder==IntPtr.Zero)throw new IOException("Hardware encoder texture registration failed.");
                        firstAge=age;
                    }
                    if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus.");
                    long began=Stopwatch.GetTimestamp();
                    if(encode(encoder,encoded,encoded.Length,out int length,out stage,out error)!=1||length<=0||length>encoded.Length)
                        throw new IOException("Native texture encoding failed.");
                    double elapsed=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                    if(AppWindowCapture.Foreground(approval)!=id)throw new IOException("Approved window lost focus.");
                    count++;bytes+=length;encodeMs+=elapsed;maxEncodeMs=Math.Max(maxEncodeMs,elapsed);
                }
                else missed++;
                next+=1000/fps;
                int delay=(int)Math.Clamp(next-test.ElapsedMilliseconds,1,100);
                if(next<test.ElapsedMilliseconds-100)next=test.ElapsedMilliseconds;
                Thread.Sleep(delay);
            }
            if(count==0)throw new IOException("No approved fresh GPU frames were encoded.");
            NativeDiagnosticLog.Write("video.zero_copy",1,count,missed,bytes,firstAge,encodeMs/count,maxEncodeMs,test.Elapsed.TotalMilliseconds);
            return $"Approved-window GPU test: {count} encoded frames, {missed} unavailable ticks, {encodeMs/count:F2} ms average encode call. No media saved or transmitted.";
        }
        catch
        {
            NativeDiagnosticLog.Write("video.zero_copy",0,count,missed,stage,error,clock.Elapsed.TotalMilliseconds);
            throw new IOException($"GPU window test stopped: stage {stage}, status {error}. Verify focus and export diagnostics.");
        }
        finally
        {
            if(encoder!=IntPtr.Zero)closeEncoder(encoder);
            if(localCapture!=IntPtr.Zero)close(localCapture);
            Array.Clear(encoded);
        }
    }
}

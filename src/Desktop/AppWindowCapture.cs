using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed record AppWindowChoice(AppWindowIdentity? Identity,string Title,string Application,string? Executable=null)
{
    internal string Key=>Executable??("window:"+Identity?.ToString());
    internal bool Running {get;init;}
}

internal static class AppWindowCapture
{
    internal const int Width=1280,Height=720;
    private const int MaxWidth=4096,MaxHeight=4096;
    // PrintWindow is synchronous and can block indefinitely. One process-wide slot
    // prevents a hung application creating an unbounded number of workers.
    private static int captureBusy;
    private const uint Blackness=0x00000042,SrcCopy=0x00CC0020;
    [StructLayout(LayoutKind.Sequential)]private struct Rect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct BitmapInfo
    {
        public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,SizeImage;
        public int XPelsPerMeter,YPelsPerMeter;public uint ClrUsed,ClrImportant;
    }
    private delegate bool EnumProc(IntPtr hwnd,IntPtr param);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,IntPtr param);
    [DllImport("user32.dll")]private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")]private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint process);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassName(IntPtr hwnd,StringBuilder text,int max);
    [DllImport("user32.dll")]private static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")]private static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
    [DllImport("user32.dll")]private static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
    [DllImport("user32.dll")]private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("dwmapi.dll")]private static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
    [DllImport("gdi32.dll")]private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]private static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll")]private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")]private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]private static extern bool PatBlt(IntPtr dc,int x,int y,int width,int height,uint operation);
    [DllImport("gdi32.dll")]private static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,IntPtr source,int sx,int sy,int sw,int sh,uint operation);
    [DllImport("gdi32.dll")]private static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")]private static extern bool GdiFlush();

    private static AppWindowIdentity? Identify(IntPtr hwnd)
    {
        if(hwnd==IntPtr.Zero||!IsWindow(hwnd)||hwnd==GetShellWindow()||hwnd==GetDesktopWindow())return null;
        uint thread=GetWindowThreadProcessId(hwnd,out uint pid);
        if(thread==0||pid==0||pid==Environment.ProcessId||pid>int.MaxValue||thread>int.MaxValue)return null;
        var cls=new StringBuilder(256);
        if(GetClassName(hwnd,cls,cls.Capacity)==0)return null;
        try
        {
            using var process=Process.GetProcessById((int)pid);
            var start=process.StartTime.ToUniversalTime().Ticks;
            if(process.HasExited||GetWindowThreadProcessId(hwnd,out var again)!=thread||again!=pid)return null;
            return new(hwnd.ToInt64(),(int)pid,start,(int)thread,cls.ToString());
        }
        catch{return null;}
    }
    private static bool Available(IntPtr hwnd)
    {
        if(!IsWindow(hwnd)||!IsWindowVisible(hwnd)||IsIconic(hwnd))return false;
        if(DwmGetWindowAttribute(hwnd,14,out int cloaked,sizeof(int))==0&&cloaked!=0)return false;
        if(GetWindowDisplayAffinity(hwnd,out uint affinity)&&affinity!=0)return false;
        return true;
    }
    private static string? ProcessExecutable(AppWindowIdentity id)
    {
        try
        {
            using var process=Process.GetProcessById(id.ProcessId);
            if(process.StartTime.ToUniversalTime().Ticks!=id.ProcessStartedUtcTicks||process.HasExited)return null;
            var path=process.MainModule?.FileName;
            return path!=null&&Path.IsPathFullyQualified(path)&&Identify(new IntPtr(id.Handle))==id?Path.GetFullPath(path):null;
        }
        catch{return null;}
    }
    internal static IReadOnlyList<AppWindowChoice> Enumerate()
    {
        var list=new List<AppWindowChoice>();
        EnumProc callback=(hwnd,_)=>{
            try
            {
                if(!IsWindowVisible(hwnd)||hwnd==GetShellWindow()||hwnd==GetDesktopWindow()||
                   (DwmGetWindowAttribute(hwnd,14,out int cloaked,sizeof(int))==0&&cloaked!=0)||
                   (GetWindowDisplayAffinity(hwnd,out uint affinity)&&affinity!=0))return true;
                var title=new StringBuilder(256);
                if(GetWindowText(hwnd,title,title.Capacity)==0||string.IsNullOrWhiteSpace(title.ToString()))return true;
                if(Identify(hwnd) is not {} id)return true;
                using var process=Process.GetProcessById(id.ProcessId);
                string? executable=ProcessExecutable(id);
                list.Add(new AppWindowChoice(executable==null?id:null,title.ToString(),process.ProcessName,executable){Running=true});
            }
            catch{}
            return true;
        };
        if(!EnumWindows(callback,IntPtr.Zero))throw new IOException("App enumeration failed.");
        return list.OrderBy(a=>a.Application,StringComparer.OrdinalIgnoreCase).ThenBy(a=>a.Title,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal sealed record Approval(HashSet<AppWindowIdentity> Windows,HashSet<string> Executables);
    internal static Approval CreateApproval(IReadOnlyList<AppWindowChoice> choices)=>new(choices.Where(a=>a.Identity.HasValue).Select(a=>a.Identity!.Value).ToHashSet(),choices.Where(a=>a.Executable!=null).Select(a=>a.Executable!).ToHashSet(StringComparer.OrdinalIgnoreCase));
    internal static AppWindowIdentity? Foreground(Approval approved)
    {
        var hwnd=GetForegroundWindow();
        if(!Available(hwnd))return null;
        if(approved.Executables.Count==0&&!approved.Windows.Any(a=>a.Handle==hwnd.ToInt64()))return null;
        if(Identify(hwnd) is not {} id)return null;
        var path=approved.Executables.Count==0?null:ProcessExecutable(id);
        return AppPrivacyPolicy.IsApproved(id,path,approved.Windows,approved.Executables)&&GetForegroundWindow()==hwnd?id:null;
    }
    private sealed class Dib:IDisposable
    {
        internal readonly IntPtr Dc, Bits;
        private readonly IntPtr bitmap,old;
        internal Dib(int width,int height)
        {
            Dc=CreateCompatibleDC(IntPtr.Zero);
            if(Dc==IntPtr.Zero)throw new IOException("Memory DC unavailable.");
            var info=new BitmapInfo{Size=(uint)Marshal.SizeOf<BitmapInfo>(),Width=width,Height=-height,Planes=1,BitCount=32};
            bitmap=CreateDIBSection(Dc,ref info,0,out var bits,IntPtr.Zero,0);Bits=bits;
            if(bitmap==IntPtr.Zero||Bits==IntPtr.Zero){if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);DeleteDC(Dc);throw new IOException("Window buffer unavailable.");}
            old=SelectObject(Dc,bitmap);
            if(old==IntPtr.Zero||old==new IntPtr(-1)){DeleteObject(bitmap);DeleteDC(Dc);throw new IOException("Window buffer selection failed.");}
        }
        public void Dispose(){SelectObject(Dc,old);DeleteObject(bitmap);DeleteDC(Dc);}
    }
    private static bool TryCapture(AppWindowIdentity identity,Dib output,byte[] target,ref Dib? source,ref int lastW,ref int lastH)
    {
        var hwnd=new IntPtr(identity.Handle);
        if(!Available(hwnd)||Identify(hwnd)!=identity||GetForegroundWindow()!=hwnd||!GetWindowRect(hwnd,out var rect))return false;
        int w=rect.Right-rect.Left,h=rect.Bottom-rect.Top;
        if(w<16||h<16||w>MaxWidth||h>MaxHeight)return false;
        if(source==null||w!=lastW||h!=lastH)
        {
            source?.Dispose();source=null;
            source=new Dib(w,h);lastW=w;lastH=h;
        }
        if(!PatBlt(source.Dc,0,0,w,h,Blackness)||!GdiFlush()||!PrintWindow(hwnd,source.Dc,2))return false;
        // Never use desktop BitBlt/GetDC, even on failure. The only image input is
        // the explicitly approved HWND; clear all padding before every frame.
        if(GetForegroundWindow()!=hwnd||Identify(hwnd)!=identity||!Available(hwnd))return false;
        if(!PatBlt(output.Dc,0,0,Width,Height,Blackness))return false;
        double scale=Math.Min(Width/(double)w,Height/(double)h);
        int dw=Math.Max(1,(int)(w*scale)),dh=Math.Max(1,(int)(h*scale));
        SetStretchBltMode(output.Dc,4);
        if(!StretchBlt(output.Dc,(Width-dw)/2,(Height-dh)/2,dw,dh,source.Dc,0,0,w,h,SrcCopy))return false;
        if(!GdiFlush())return false;
        Marshal.Copy(output.Bits,target,0,target.Length);
        // Some accelerated applications report success but return only black.
        // Treat an entirely black sample as unavailable rather than exposing desktop.
        for(int i=0;i<target.Length-3;i+=4*97)if(target[i]!=0||target[i+1]!=0||target[i+2]!=0)return true;
        return false;
    }
    private static byte[] Slate(int width,int height)
    {
        // Synthetic, soft-focus color field. No captured pixels from any app or desktop.
        var bytes=new byte[width*height*4];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            double a=Math.Exp(-((x-330.0)*(x-330.0)/110000+(y-260.0)*(y-260.0)/90000));
            double b=Math.Exp(-((x-1030.0)*(x-1030.0)/150000+(y-540.0)*(y-540.0)/100000));
            int i=(y*width+x)*4;
            bytes[i]=(byte)(27+24*a+30*b);bytes[i+1]=(byte)(21+43*a+16*b);bytes[i+2]=(byte)(16+9*a+15*b);
        }
        return bytes;
    }
    private sealed class Mailbox
    {
        internal readonly object Gate=new();
        internal byte[] Pixels;
        internal Mailbox(int width,int height,bool planar=false)=>Pixels=new byte[planar?width*height*3/2:width*height*4];
        internal AppWindowIdentity? Id;
        internal long At;
    }
    private static void CaptureWorker(Approval approved,Mailbox mailbox,CancellationToken ct,int rate)
    {
        // A previous session may still be blocked in a native call. Wait without
        // entering another native capture and stop promptly on session cancellation.
        while(Interlocked.CompareExchange(ref captureBusy,1,0)!=0)
        {
            if(ct.IsCancellationRequested)return;
            Thread.Sleep(100);
        }
        Dib? source=null;int lastW=0,lastH=0;IntPtr previous=IntPtr.Zero;
        try
        {
            if(ct.IsCancellationRequested)return;
            try{previous=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
            using var output=new Dib(Width,Height);var frame=new byte[Width*Height*4];
            while(!ct.IsCancellationRequested)
            {
                long began=Environment.TickCount64;
                var foreground=Foreground(approved);
                bool ok=false;
                try{ok=foreground.HasValue&&TryCapture(foreground.Value,output,frame,ref source,ref lastW,ref lastH)&&Foreground(approved)==foreground&&Environment.TickCount64-began<=180;}catch{}
                lock(mailbox.Gate)
                {
                    mailbox.Id=ok?foreground:null;
                    if(ok){Buffer.BlockCopy(frame,0,mailbox.Pixels,0,frame.Length);mailbox.At=began;}
                }
                int delay=Math.Max(1,1000/rate-(int)Math.Min(1000,Environment.TickCount64-began));
                Thread.Sleep(delay);
            }
        }
        catch{}
        finally
        {
            try{source?.Dispose();if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);}
            finally{lock(mailbox.Gate)mailbox.Id=null;Interlocked.Exchange(ref captureBusy,0);}
        }
    }
    private static void GpuWorker(Approval approved,Mailbox mailbox,CancellationToken ct,int rate,int width,int height,bool swapBuffers,bool borderless,Action<string>? diagnostic,NativeEngineInstall? nativeEngine)
    {
        while(Interlocked.CompareExchange(ref captureBusy,1,0)!=0)
        {if(ct.IsCancellationRequested)return;Thread.Sleep(100);}
        GpuWindowCapture? capture=null;
        AppWindowIdentity? identity=null;
        var frame=new byte[mailbox.Pixels.Length];
        long retryAt=0,lastDiagnostic=-10000;
        bool firstFrameReported=false;
        void Report(string message){long now=Environment.TickCount64;if(now-lastDiagnostic<5000)return;lastDiagnostic=now;diagnostic?.Invoke(message);}
        void Clear(){lock(mailbox.Gate)mailbox.Id=null;}
        void Reset(){Clear();capture?.Dispose();capture=null;identity=null;}
        try
        {
            while(!ct.IsCancellationRequested)
            {
                long began=Environment.TickCount64;
                var foreground=Foreground(approved);
                if(identity!=foreground){Reset();retryAt=0;}
                if(foreground.HasValue&&capture==null&&began>=retryAt)
                {
                    identity=foreground;
                    try{capture=new GpuWindowCapture(new IntPtr(identity.Value.Handle),width,height,borderless,nativeEngine);}
                    catch(Exception e){Report(nativeEngine!=null?$"Native GPU capture open failed ({e.Message}, HRESULT 0x{e.HResult:X8}); retrying approved window only.":$"WGC open failed at {GpuWindowCapture.LastStage()} ({e.GetType().Name}, HRESULT 0x{e.HResult:X8}); retrying approved window only.");retryAt=began+2000;}
                }
                if(capture!=null&&identity.HasValue)
                {
                    try
                    {
                        int result=capture.Read(frame,out int age);
                        if(result<0){Report($"WGC frame read failed (native code {result}, HRESULT 0x{capture.ReadError():X8}); retrying approved window only.");Reset();identity=foreground;retryAt=Environment.TickCount64+2000;}
                        else if(result==1)
                        {
                            bool ok=age>=0&&age<=180&&Foreground(approved)==identity;
                            lock(mailbox.Gate)
                            {
                                mailbox.Id=ok?identity:null;
                                if(ok){if(swapBuffers)(frame,mailbox.Pixels)=(mailbox.Pixels,frame);else Buffer.BlockCopy(frame,0,mailbox.Pixels,0,frame.Length);mailbox.At=Environment.TickCount64-age;}
                            }
                        }
                        if(Foreground(approved)!=identity)Reset();
                        else if(result==1&&age>=0&&age<=180&&!firstFrameReported){firstFrameReported=true;diagnostic?.Invoke("WGC first approved frame received; capture is active.");}
                    }
                    catch(Exception e){Report($"WGC frame processing failed ({e.GetType().Name}, HRESULT 0x{e.HResult:X8}).");Reset();identity=foreground;retryAt=Environment.TickCount64+2000;}
                }
                Thread.Sleep(Math.Max(1,1000/rate-(int)Math.Min(1000,Environment.TickCount64-began)));
            }
        }
        catch{}
        finally{try{Reset();}finally{Interlocked.Exchange(ref captureBusy,0);}}
    }
    internal static async Task PublishAsync(IReadOnlyList<AppWindowChoice> choices,TcpListener listener,int rate,Action<string> state,CancellationToken ct,bool gpu=false,int width=Width,int height=Height,bool swapBuffers=false,bool borderless=false,Action<string>? diagnostic=null,NativeEngineInstall? nativeEngine=null)
    {
        if(choices.Count==0)throw new ArgumentException("No approved windows.");
        var approved=CreateApproval(choices);
        if(!gpu&&(width!=Width||height!=Height))throw new ArgumentException("Invalid compatibility capture size.");
        if(nativeEngine!=null&&!gpu)throw new ArgumentException("Native I420 requires approved GPU capture.");
        var mailbox=new Mailbox(width,height,nativeEngine!=null);
        byte[] slate;
        if(nativeEngine!=null){slate=new byte[width*height*3/2];Array.Fill(slate,(byte)16,0,width*height);Array.Fill(slate,(byte)128,width*height,slate.Length-width*height);}
        else slate=Slate(width,height);
        var send=new byte[slate.Length];
        using var workerStop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var client=await listener.AcceptTcpClientAsync(ct);listener.Stop();
        var stream=client.GetStream();
        var connectedAt=Environment.TickCount64;
        diagnostic?.Invoke($"Selected-app transport connected: {width}x{height} at {rate} source FPS ({(nativeEngine!=null?"native GPU I420":"BGRA")}).");
        // CaptureWorker may remain blocked inside PrintWindow after cancellation.
        // It never owns the network stream; the writer keeps sending privacy frames.
        var workerToken=workerStop.Token;
        var worker=new Thread(()=>{if(gpu)GpuWorker(approved,mailbox,workerToken,rate,width,height,swapBuffers,borderless,diagnostic,nativeEngine);else CaptureWorker(approved,mailbox,workerToken,rate);}){IsBackground=true,Name="Stream-sys32 approved window capture"};
        worker.Start();
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1.0/rate));
        try
        {
            do
            {
                var foreground=Foreground(approved);bool visible;
                lock(mailbox.Gate)
                {
                    visible=AppPrivacyPolicy.FreshMatch(foreground,mailbox.Id,Environment.TickCount64,mailbox.At);
                    if(visible)Buffer.BlockCopy(mailbox.Pixels,0,send,0,send.Length);
                }
                // Check focus again after copying. If it changed, discard the frame.
                if(visible&&Foreground(approved)!=foreground)visible=false;
                state(visible?(gpu?"GPU window capture · approved foreground app":"Compatible window capture · approved foreground app"):(gpu?"Privacy screen · waiting for approved GPU frame":"Privacy screen · no approved capture"));
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                // FFmpeg opens additional inputs after the video socket; allow bounded startup backpressure.
                bool starting=Environment.TickCount64-connectedAt<15000;
                // Never extend the lifetime of queued approved-app pixels; only a synthetic slate gets extra startup time.
                deadline.CancelAfter(TimeSpan.FromSeconds(starting&&!visible?15:3));
                try{await stream.WriteAsync((visible?send:slate).AsMemory(),deadline.Token);}
                catch(OperationCanceledException) when(!ct.IsCancellationRequested){diagnostic?.Invoke(starting?"Selected-app FFmpeg startup write timed out.":"Selected-app FFmpeg runtime write timed out.");throw new TimeoutException("Selected-window input backpressure.");}
            }while(await timer.WaitForNextTickAsync(ct));
        }
        finally{workerStop.Cancel();}
    }
}

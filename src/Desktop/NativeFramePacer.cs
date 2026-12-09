using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StreamSys32.Desktop;

// Per-worker high-resolution waitable timer, no process-wide timer-resolution change or busy spin.
internal sealed class NativeFramePacer:IDisposable
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes,string? name,uint flags,uint access);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern bool SetWaitableTimer(IntPtr timer,ref long due,int period,IntPtr callback,IntPtr arg,bool resume);
    private sealed class TimerHandle:WaitHandle
    {internal TimerHandle(IntPtr handle){SafeWaitHandle=new SafeWaitHandle(handle,true);}}
    private readonly TimerHandle? timer;
    private long next;
    internal NativeFramePacer()
    {
        try{var handle=CreateWaitableTimerExW(IntPtr.Zero,null,2,0x00100002);if(handle!=IntPtr.Zero)timer=new(handle);}catch{}
    }
    internal bool HighResolution=>timer!=null;
    internal int Wait(int fps,CancellationToken token)
    {
        long interval=Stopwatch.Frequency/fps,now=Stopwatch.GetTimestamp();
        if(next==0)next=now;
        int skipped=0;
        if(now-next>=interval){skipped=(int)Math.Min(10000,(now-next)/interval);next=now;}
        long remaining=next-now;next+=interval;
        if(remaining>0)
        {
            long due=-Math.Max(1,(long)((Int128)remaining*10_000_000/Stopwatch.Frequency));
            if(timer!=null&&SetWaitableTimer(timer.SafeWaitHandle.DangerousGetHandle(),ref due,0,IntPtr.Zero,IntPtr.Zero,false))
                WaitHandle.WaitAny(new WaitHandle[]{timer,token.WaitHandle});
            else token.WaitHandle.WaitOne(TimeSpan.FromSeconds((double)remaining/Stopwatch.Frequency));
        }
        token.ThrowIfCancellationRequested();return skipped;
    }
    public void Dispose()=>timer?.Dispose();
}

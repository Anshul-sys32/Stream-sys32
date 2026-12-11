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
    private readonly StreamSys32.Studio.NativeFrameSchedule schedule=new(Stopwatch.Frequency);
    private readonly StreamSys32.Studio.NativePhaseSchedule phase=new(Stopwatch.Frequency);
    private readonly bool phaseLocked;
    internal NativeFramePacer(bool phaseLocked=false)
    {
        this.phaseLocked=phaseLocked;
        try{var handle=CreateWaitableTimerExW(IntPtr.Zero,null,2,0x00100002);if(handle!=IntPtr.Zero)timer=new(handle);}catch{}
    }
    internal bool HighResolution=>timer!=null;
    internal int Wait(int fps,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var plan=phaseLocked?phase.Plan(Stopwatch.GetTimestamp(),fps):schedule.Plan(Stopwatch.GetTimestamp(),fps);
        while(true)
        {
            long remaining=plan.Due-Stopwatch.GetTimestamp();if(remaining<=0)break;
            long due=-Math.Max(1,(long)((Int128)remaining*10_000_000/Stopwatch.Frequency));
            if(timer!=null&&SetWaitableTimer(timer.SafeWaitHandle.DangerousGetHandle(),ref due,0,IntPtr.Zero,IntPtr.Zero,false))
                WaitHandle.WaitAny(new WaitHandle[]{timer,token.WaitHandle});
            else token.WaitHandle.WaitOne(Math.Max(1,(int)Math.Ceiling(remaining*1000.0/Stopwatch.Frequency)));
            token.ThrowIfCancellationRequested();
        }
        token.ThrowIfCancellationRequested();if(phaseLocked)phase.Started(Stopwatch.GetTimestamp(),plan.Due,fps);else schedule.Started(Stopwatch.GetTimestamp());return plan.Skipped;
    }
    public void Dispose()=>timer?.Dispose();
}

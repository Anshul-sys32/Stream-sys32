using System.Runtime.InteropServices;

namespace StreamSys32.Desktop;

/// <summary>While a stream is active: asks Windows not to enter automatic sleep (the display may still turn off) and opts this
/// process out of power throttling (EcoQoS), which on battery would otherwise slow a background streaming app while a game
/// has the foreground. Both are released when the guard is disposed, restoring normal Windows behaviour.
/// Closing a laptop lid, a user-initiated sleep, shutdown and critical-battery hibernation cannot be prevented.</summary>
internal sealed class SystemPowerGuard : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public IntPtr SimpleReasonString; // first member of the union; the rest of the union is unused for a simple string
        public uint UnusedA;
        public uint UnusedB;
        public IntPtr UnusedC;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version; public uint ControlMask; public uint StateMask; }
    private const uint ContextSimpleString=1;
    private const int RequestSystemRequired=1;
    private const int ProcessPowerThrottling=4;
    private const uint ThrottlingExecutionSpeed=1;
    [DllImport("kernel32.dll",SetLastError=true)]private static extern IntPtr PowerCreateRequest(ref ReasonContext context);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool PowerSetRequest(IntPtr request,int type);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool PowerClearRequest(IntPtr request,int type);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(IntPtr process,int information,ref PowerThrottlingState state,int size);

    private IntPtr request,reason;
    private bool throttlingChanged,disposed;
    /// <summary>True when Windows accepted the no-automatic-sleep request.</summary>
    internal bool PreventingSleep{get;private set;}
    /// <summary>True when this process was opted out of power throttling.</summary>
    internal bool ThrottlingDisabled=>throttlingChanged;
    internal int SleepError{get;private set;}
    internal int ThrottlingError{get;private set;}

    private SystemPowerGuard(){}
    internal static SystemPowerGuard Acquire()
    {
        var guard=new SystemPowerGuard();
        try
        {
            guard.reason=Marshal.StringToHGlobalUni("Stream-sys32 is streaming");
            var context=new ReasonContext{Version=0,Flags=ContextSimpleString,SimpleReasonString=guard.reason};
            guard.request=PowerCreateRequest(ref context);
            if(guard.request==IntPtr.Zero||guard.request==new IntPtr(-1)){guard.request=IntPtr.Zero;guard.SleepError=Marshal.GetLastWin32Error();}
            else if(PowerSetRequest(guard.request,RequestSystemRequired))guard.PreventingSleep=true;
            else{guard.SleepError=Marshal.GetLastWin32Error();CloseHandle(guard.request);guard.request=IntPtr.Zero;}
        }
        catch(Exception e) when(e is EntryPointNotFoundException or DllNotFoundException){guard.SleepError=e.HResult;}
        try
        {
            // Control mask set + state mask clear = "do not throttle execution speed". Dispose returns the process to system management.
            var state=new PowerThrottlingState{Version=1,ControlMask=ThrottlingExecutionSpeed,StateMask=0};
            if(SetProcessInformation(GetCurrentProcess(),ProcessPowerThrottling,ref state,Marshal.SizeOf<PowerThrottlingState>()))guard.throttlingChanged=true;
            else guard.ThrottlingError=Marshal.GetLastWin32Error();
        }
        catch(Exception e) when(e is EntryPointNotFoundException or DllNotFoundException){guard.ThrottlingError=e.HResult;}
        return guard;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(request!=IntPtr.Zero)
        {
            if(PreventingSleep)PowerClearRequest(request,RequestSystemRequired);
            CloseHandle(request);request=IntPtr.Zero;PreventingSleep=false;
        }
        if(reason!=IntPtr.Zero){Marshal.FreeHGlobal(reason);reason=IntPtr.Zero;}
        if(throttlingChanged)
        {
            var state=new PowerThrottlingState{Version=1,ControlMask=0,StateMask=0};
            try{SetProcessInformation(GetCurrentProcess(),ProcessPowerThrottling,ref state,Marshal.SizeOf<PowerThrottlingState>());}catch{}
            throttlingChanged=false;
        }
    }
}

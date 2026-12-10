using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

/// <summary>Observes AC/DC, suspend/resume, display, lid, session lock and network transitions on a private message-only
/// window, independent of the WPF window, and raises them as <see cref="PowerEventKind"/> values. Handlers run on the
/// monitor's thread (or a thread-pool thread for network changes) and must be thread-safe and quick.
/// This only observes: it never changes power policy.</summary>
internal sealed class PowerMonitor : IDisposable
{
    private const uint WmClose=0x0010,WmDestroy=0x0002,WmDisplayChange=0x007E,WmPowerBroadcast=0x0218,WmWtsSessionChange=0x02B1;
    private const int PbtApmSuspend=0x4,PbtApmResumeSuspend=0x7,PbtApmPowerStatusChange=0xA,PbtApmResumeAutomatic=0x12,PbtPowerSettingChange=0x8013;
    private const int WtsSessionLock=0x7,WtsSessionUnlock=0x8;
    private static readonly IntPtr HwndMessage=new(-3);
    private static readonly Guid AcDcPowerSource=new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");
    private static readonly Guid ConsoleDisplayState=new("6fe69556-704a-47a0-8f24-c28d936fda47");
    private static readonly Guid LidSwitchState=new("ba3e0f4d-b817-4094-a2d1-d56379e6a0f3");
    [StructLayout(LayoutKind.Sequential)]private struct Point{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct Msg{public IntPtr Hwnd;public uint Message;public IntPtr WParam,LParam;public uint Time;public Point Pt;}
    [StructLayout(LayoutKind.Sequential)]private struct SystemPowerStatus{public byte AcLineStatus,BatteryFlag,BatteryLifePercent,SystemStatusFlag;public int BatteryLifeTime,BatteryFullLifeTime;}
    [StructLayout(LayoutKind.Sequential)]private struct PowerBroadcastSetting{public Guid PowerSetting;public uint DataLength;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size,Style;public IntPtr WndProc;public int ClassExtra,WindowExtra;public IntPtr Instance,Icon,Cursor,Background;
        [MarshalAs(UnmanagedType.LPWStr)]public string? MenuName;
        [MarshalAs(UnmanagedType.LPWStr)]public string ClassName;
        public IntPtr SmallIcon;
    }
    private delegate IntPtr WndProcDelegate(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern ushort RegisterClassExW(ref WndClassEx cls);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern bool UnregisterClassW(string name,IntPtr instance);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr CreateWindowExW(uint exStyle,string className,string title,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr parameter);
    [DllImport("user32.dll")]private static extern IntPtr DefWindowProcW(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]private static extern int GetMessageW(out Msg message,IntPtr hwnd,uint min,uint max);
    [DllImport("user32.dll")]private static extern bool TranslateMessage(ref Msg message);
    [DllImport("user32.dll")]private static extern IntPtr DispatchMessageW(ref Msg message);
    [DllImport("user32.dll")]private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")]private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")]private static extern bool PostMessageW(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll",SetLastError=true)]private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient,ref Guid setting,uint flags);
    [DllImport("user32.dll")]private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
    [DllImport("wtsapi32.dll")]private static extern bool WTSRegisterSessionNotification(IntPtr hwnd,uint flags);
    [DllImport("wtsapi32.dll")]private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    [DllImport("kernel32.dll")]private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr GetModuleHandleW(string? name);

    private readonly Action<PowerEventKind> raise;
    private readonly WndProcDelegate procedure;
    private readonly string className="StreamSys32PowerMonitor"+Guid.NewGuid().ToString("N");
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready=new();
    private readonly List<IntPtr> notifications=new();
    private IntPtr window;
    private int lastAc=-1,lastDisplay=-1,lastLid=-1;
    private long networkAt;
    private volatile bool disposed;
    internal bool Available{get;private set;}

    internal PowerMonitor(Action<PowerEventKind> raise)
    {
        this.raise=raise;
        procedure=Handle;
        NetworkChange.NetworkAddressChanged+=NetworkMoved;
        NetworkChange.NetworkAvailabilityChanged+=NetworkAvailability;
        thread=new Thread(Run){IsBackground=true,Name="Power transition monitor"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(3));
    }
    private void Emit(PowerEventKind kind){if(disposed)return;try{raise(kind);}catch{}}
    private void NetworkMoved(object? sender,EventArgs e)=>Debounced();
    private void NetworkAvailability(object? sender,NetworkAvailabilityEventArgs e)=>Debounced();
    private void Debounced()
    {
        // Address and availability events arrive in bursts; one NetworkChanged per second is enough.
        long now=Environment.TickCount64;
        long previous=Interlocked.Read(ref networkAt);
        if(now-previous<1000||Interlocked.CompareExchange(ref networkAt,now,previous)!=previous)return;
        Emit(PowerEventKind.NetworkChanged);
    }
    private void Run()
    {
        try
        {
            var instance=GetModuleHandleW(null);
            var cls=new WndClassEx{Size=(uint)Marshal.SizeOf<WndClassEx>(),WndProc=Marshal.GetFunctionPointerForDelegate(procedure),Instance=instance,ClassName=className};
            if(RegisterClassExW(ref cls)==0)return;
            window=CreateWindowExW(0,className,"Stream-sys32 power monitor",0,0,0,0,0,HwndMessage,IntPtr.Zero,instance,IntPtr.Zero);
            if(window==IntPtr.Zero){UnregisterClassW(className,instance);return;}
            foreach(var setting in new[]{AcDcPowerSource,ConsoleDisplayState,LidSwitchState})
            {
                var guid=setting;
                var handle=RegisterPowerSettingNotification(window,ref guid,0); // DEVICE_NOTIFY_WINDOW_HANDLE
                if(handle!=IntPtr.Zero)notifications.Add(handle);
            }
            WTSRegisterSessionNotification(window,0); // NOTIFY_FOR_THIS_SESSION
            Available=true;
            ready.Set();
            while(GetMessageW(out var message,IntPtr.Zero,0,0)>0){TranslateMessage(ref message);DispatchMessageW(ref message);}
            UnregisterClassW(className,instance);
        }
        catch{}
        finally{Available=false;ready.Set();}
    }
    private void AcLine(bool? online)
    {
        if(online==null&&GetSystemPowerStatus(out var status)&&status.AcLineStatus!=255)online=status.AcLineStatus==1;
        if(online==null)return;
        int value=online.Value?1:0;
        if(Interlocked.Exchange(ref lastAc,value)==value)return; // PBT_APMPOWERSTATUSCHANGE and the AC/DC setting both report the same change
        Emit(online.Value?PowerEventKind.AcOnline:PowerEventKind.OnBattery);
    }
    private IntPtr Handle(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam)
    {
        switch(message)
        {
            case WmPowerBroadcast:
                switch(wParam.ToInt64())
                {
                    case PbtApmSuspend:Emit(PowerEventKind.Suspend);break;
                    case PbtApmResumeAutomatic:case PbtApmResumeSuspend:Interlocked.Exchange(ref lastAc,-1);Emit(PowerEventKind.Resume);AcLine(null);break;
                    case PbtApmPowerStatusChange:AcLine(null);break;
                    case PbtPowerSettingChange when lParam!=IntPtr.Zero:
                    {
                        var setting=Marshal.PtrToStructure<PowerBroadcastSetting>(lParam);
                        if(setting.DataLength<4)break;
                        int data=Marshal.ReadInt32(lParam,Marshal.SizeOf<PowerBroadcastSetting>());
                        if(setting.PowerSetting==AcDcPowerSource)AcLine(data==0?true:data==1?false:null); // 0 AC, 1 DC, 2 short-term (UPS): re-read
                        else if(setting.PowerSetting==ConsoleDisplayState&&Interlocked.Exchange(ref lastDisplay,data==0?0:1)!=(data==0?0:1))Emit(data==0?PowerEventKind.DisplayOff:PowerEventKind.DisplayOn);
                        else if(setting.PowerSetting==LidSwitchState&&Interlocked.Exchange(ref lastLid,data)!=data)Emit(data==0?PowerEventKind.LidClosed:PowerEventKind.LidOpened);
                        break;
                    }
                }
                return new IntPtr(1);
            case WmDisplayChange:Emit(PowerEventKind.DisplayChanged);break;
            case WmWtsSessionChange:
                if(wParam.ToInt64()==WtsSessionLock)Emit(PowerEventKind.SessionLocked);
                else if(wParam.ToInt64()==WtsSessionUnlock)Emit(PowerEventKind.SessionUnlocked);
                break;
            case WmClose:DestroyWindow(hwnd);return IntPtr.Zero;
            case WmDestroy:
                foreach(var handle in notifications)UnregisterPowerSettingNotification(handle);
                notifications.Clear();
                WTSUnRegisterSessionNotification(hwnd);
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd,message,wParam,lParam);
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        NetworkChange.NetworkAddressChanged-=NetworkMoved;
        NetworkChange.NetworkAvailabilityChanged-=NetworkAvailability;
        if(window!=IntPtr.Zero)PostMessageW(window,WmClose,IntPtr.Zero,IntPtr.Zero);
        thread.Join(TimeSpan.FromSeconds(2));
        ready.Dispose();
    }
}

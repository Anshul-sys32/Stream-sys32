using System.Runtime.InteropServices;

namespace StreamSys32.Desktop;

internal sealed record DisplayCapture(string Device,int X,int Y,int Width,int Height,bool Primary)
{
    public override string ToString()=>Device+" · "+Width+" × "+Height+(Primary?" · Primary":"");
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor,Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Device;
    }
    private delegate bool MonitorCallback(IntPtr monitor,IntPtr dc,IntPtr rect,IntPtr data);
    [DllImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,MonitorCallback callback,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="GetMonitorInfoW")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    public static IReadOnlyList<DisplayCapture> Enumerate()
    {
        var list=new List<DisplayCapture>();
        var old=IntPtr.Zero;
        try
        {
            try{old=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
            MonitorCallback callback=(monitor,_,__,___)=>{
                var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>(),Device=""};
                if(GetMonitorInfo(monitor,ref info))
                {
                    var r=info.Monitor;
                    if(r.Right>r.Left&&r.Bottom>r.Top)list.Add(new DisplayCapture(info.Device,r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top,(info.Flags&1)!=0));
                }
                return true;
            };
            if(!EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,callback,IntPtr.Zero))throw new InvalidOperationException("Unable to enumerate Windows monitors.");
        }
        finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
        return list.OrderByDescending(x=>x.Primary).ThenBy(x=>x.Device,StringComparer.Ordinal).ToArray();
    }
    internal IntPtr ResolveHandle()
    {
        IntPtr found=IntPtr.Zero;var old=IntPtr.Zero;
        try{
            try{old=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
            MonitorCallback callback=(monitor,_,__,___)=>{if(Matches(monitor)){found=monitor;return false;}return true;};
            EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,callback,IntPtr.Zero);
        }finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
        return found;
    }
    internal bool Matches(IntPtr handle)
    {
        if(handle==IntPtr.Zero)return false;
        var old=IntPtr.Zero;
        try{
            try{old=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
            var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>(),Device=""};
            if(!GetMonitorInfo(handle,ref info))return false;
            var r=info.Monitor;return info.Device==Device&&r.Left==X&&r.Top==Y&&r.Right-r.Left==Width&&r.Bottom-r.Top==Height&&((info.Flags&1)!=0)==Primary;
        }finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    }
    public IEnumerable<string> Arguments()=>new[]{"-offset_x",X.ToString(System.Globalization.CultureInfo.InvariantCulture),"-offset_y",Y.ToString(System.Globalization.CultureInfo.InvariantCulture),"-video_size",$"{Width}x{Height}"};
}

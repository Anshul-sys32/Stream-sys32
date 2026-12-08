using System.Runtime.InteropServices;

namespace StreamSys32.Desktop;

internal sealed class GpuWindowCapture : IDisposable
{
    private const string Library="StreamSys32.WindowCapture.dll";
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern int ss32_gpu_probe();
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern IntPtr ss32_gpu_open(IntPtr hwnd,int w,int h);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern IntPtr ss32_gpu_open_borderless(IntPtr hwnd,int w,int h);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern int ss32_gpu_request_borderless();
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern int ss32_gpu_read(IntPtr handle,[Out]byte[] bytes,int length,out int age);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern void ss32_gpu_close(IntPtr handle);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    private static extern int ss32_gpu_last_error();
    internal static int LastError(){try{return ss32_gpu_last_error();}catch(EntryPointNotFoundException){return unchecked((int)0x80004005);}}
    private IntPtr handle;
    // Run on a background thread; all open/read/close operations for a
    // capture instance must remain on its dedicated native worker thread.
    internal static bool Supported()
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,18362)||!Environment.Is64BitProcess)return false;
        try{return ss32_gpu_probe()==1;}catch{return false;}
    }
    internal static bool RequestBorderless()
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return false;
        try{return ss32_gpu_request_borderless()==1;}catch{return false;}
    }
    internal GpuWindowCapture(IntPtr hwnd,int width,int height,bool borderless=false)
    {
        handle=borderless?ss32_gpu_open_borderless(hwnd,width,height):ss32_gpu_open(hwnd,width,height);
        if(handle==IntPtr.Zero)throw new COMException("GPU window capture unavailable.",LastError());
    }
    internal int Read(byte[] bytes,out int age)=>ss32_gpu_read(handle,bytes,bytes.Length,out age);
    public void Dispose(){if(handle!=IntPtr.Zero){ss32_gpu_close(handle);handle=IntPtr.Zero;}}
}

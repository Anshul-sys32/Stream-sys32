using System.Runtime.InteropServices;

namespace StreamSys32.Desktop;

// Optional NVIDIA driver telemetry. Only a single visible NVIDIA device is attributed;
// unavailable readings are -1, never fabricated. No nvidia-smi subprocess.
internal sealed class NativeGpuTelemetry:IDisposable
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern IntPtr LoadLibraryExW(string path,IntPtr reserved,uint flags);
    [DllImport("kernel32.dll")]private static extern bool FreeLibrary(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int Simple();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int Count(out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int Device(uint index,out IntPtr device);
    [StructLayout(LayoutKind.Sequential)]private struct Util{public uint Gpu,Memory;}
    [StructLayout(LayoutKind.Sequential)]private struct Memory{public ulong Total,Free,Used;}
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int GetUtil(IntPtr device,out Util value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int GetMemory(IntPtr device,out Memory value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int GetEncoder(IntPtr device,out uint utilization,out uint period);
    private IntPtr module,device;private bool initialized;
    private Simple? shutdown;private GetUtil? utilization;private GetMemory? memory;private GetEncoder? encoder;
    private T? Find<T>(string name) where T:Delegate=>NativeLibrary.TryGetExport(module,name,out var ptr)?Marshal.GetDelegateForFunctionPointer<T>(ptr):null;
    internal NativeGpuTelemetry()
    {
        try{
            module=LoadLibraryExW("nvml.dll",IntPtr.Zero,0x800);if(module==IntPtr.Zero)return;
            var init=Find<Simple>("nvmlInit_v2");shutdown=Find<Simple>("nvmlShutdown");
            if(init==null||shutdown==null||init()!=0)return;initialized=true;
            var count=Find<Count>("nvmlDeviceGetCount_v2");var get=Find<Device>("nvmlDeviceGetHandleByIndex_v2");
            if(count==null||get==null||count(out uint n)!=0||n!=1||get(0,out device)!=0){device=IntPtr.Zero;return;}
            utilization=Find<GetUtil>("nvmlDeviceGetUtilizationRates");memory=Find<GetMemory>("nvmlDeviceGetMemoryInfo");encoder=Find<GetEncoder>("nvmlDeviceGetEncoderUtilization");
        }catch{device=IntPtr.Zero;}
    }
    internal (double Gpu,double Encoder,double UsedMiB,double TotalMiB) Sample()
    {
        double g=-1,e=-1,u=-1,t=-1;
        if(device!=IntPtr.Zero)try{
            if(utilization!=null&&utilization(device,out var v)==0)g=v.Gpu;
            if(encoder!=null&&encoder(device,out uint n,out _)==0)e=n;
            if(memory!=null&&memory(device,out var m)==0){u=m.Used/1048576.0;t=m.Total/1048576.0;}
        }catch{}
        return(g,e,u,t);
    }
    public void Dispose(){try{if(initialized)shutdown?.Invoke();}catch{}finally{if(module!=IntPtr.Zero)FreeLibrary(module);module=device=IntPtr.Zero;}}
}

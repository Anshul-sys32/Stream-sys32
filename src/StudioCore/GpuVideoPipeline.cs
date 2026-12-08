namespace StreamSys32.Studio;

public enum VideoPipeline { Compatible, CudaScale, D3D11Scale, DesktopDirect, DesktopD3D11Scale, NvencRgb }

public static class GpuVideoPipeline
{
    public static bool HardwareEncoder(string encoder)=>encoder is "h264_nvenc" or "h264_amf" or "h264_qsv";
    public static (int W,int H) Size(bool vertical,int height)
    {
        if(height is not (720 or 1080))throw new ArgumentException("Unsupported output resolution.");
        int width=height==720?1280:1920;
        return vertical?(height,width):(width,height);
    }
    // Only use a hardware resize when aspect ratio matches exactly. The
    // compatible filter retains fit/padding for every other geometry.
    public static bool SameAspect(int sw,int sh,int w,int h)=>sw>0&&sh>0&&w>0&&h>0&&(long)sw*h==(long)sh*w;
    public static bool DesktopEligible(bool selectedApps,bool hasScenes,bool horizontal,bool vertical,int monitors,int sw,int sh,int height)
    {
        var size=Size(false,height);
        return !selectedApps&&!hasScenes&&horizontal&&!vertical&&monitors==1&&SameAspect(sw,sh,size.W,size.H);
    }
    public static IReadOnlyList<VideoPipeline> Candidates(string encoder,bool desktop,bool softwareScale,bool nativeSize)
    {
        if(!HardwareEncoder(encoder))return new[]{VideoPipeline.Compatible};
        var result=new List<VideoPipeline>();
        if(desktop&&encoder is ("h264_nvenc" or "h264_amf"))
        {
            if(nativeSize)result.Add(VideoPipeline.DesktopDirect);
            result.Add(VideoPipeline.DesktopD3D11Scale);
        }
        if(softwareScale&&encoder=="h264_nvenc")result.Add(VideoPipeline.CudaScale);
        if(softwareScale&&encoder is ("h264_amf" or "h264_nvenc"))result.Add(VideoPipeline.D3D11Scale);
        result.Add(VideoPipeline.Compatible);
        return result;
    }
    public static bool Desktop(VideoPipeline p)=>p is VideoPipeline.DesktopDirect or VideoPipeline.DesktopD3D11Scale;
    public static bool HardwareFrames(VideoPipeline p)=>p is not (VideoPipeline.Compatible or VideoPipeline.NvencRgb);
    public static string[] Init(VideoPipeline p)=>p==VideoPipeline.D3D11Scale?new[]{"-init_hw_device","d3d11va=ss32gpu","-filter_hw_device","ss32gpu"}:Array.Empty<string>();
    public static string DesktopSource(int fps)=>"ddagrab=output_idx=0:framerate="+fps.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string Filter(VideoPipeline p,int w,int h,string encoder)=>p switch
    {
        VideoPipeline.CudaScale=>$"format=nv12,hwupload_cuda,scale_cuda={w}:{h}:format=nv12:interp_algo=bilinear",
        VideoPipeline.D3D11Scale=>$"format=nv12,hwupload,scale_d3d11=w={w}:h={h}:format=nv12",
        VideoPipeline.DesktopDirect or VideoPipeline.NvencRgb=>"",
        VideoPipeline.DesktopD3D11Scale=>$"scale_d3d11=w={w}:h={h}:format=nv12",
        _=>CaptureEncoding.Scale(w,h,encoder)
    };
    public static string Label(VideoPipeline p)=>p switch
    {
        VideoPipeline.CudaScale=>"CUDA scaling + hardware encode",
        VideoPipeline.D3D11Scale=>"D3D11 scaling + hardware encode",
        VideoPipeline.DesktopDirect=>"DXGI GPU capture + hardware encode",
        VideoPipeline.NvencRgb=>"NVENC RGB input (GPU color conversion; CPU transfer remains)",
        VideoPipeline.DesktopD3D11Scale=>"DXGI capture + D3D11 scaling + hardware encode",
        _=>"Compatible capture / scaling"
    };
}

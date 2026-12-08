using System.Globalization;

namespace StreamSys32.Studio;

public static class CaptureEncoding
{
    public static string PixelFormat(string encoder)=>encoder is "h264_amf" or "h264_nvenc" or "h264_qsv"?"nv12":"yuv420p";
    public static string[] Output(string encoder,int fps,int bitrate,bool hardwareFrames=false,bool experimental=false,bool rgbInput=false)
    {
        string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
        var options=new List<string>{"-c:v",encoder};
        if(rgbInput&&(encoder!="h264_nvenc"||hardwareFrames))throw new ArgumentException("RGB input requires software RGB frames and NVIDIA NVENC.");
        if(!hardwareFrames)options.AddRange(new[]{"-pix_fmt",rgbInput?"bgr0":PixelFormat(encoder)});
        if(experimental)
        {
            if(encoder!="h264_nvenc")throw new ArgumentException("Experimental GPU engine requires NVIDIA NVENC.");
            options.AddRange(new[]{"-preset","p2","-tune","ll","-multipass","0","-rc-lookahead","0","-bf","0","-spatial-aq","0","-temporal-aq","0"});
            if(rgbInput)options.AddRange(new[]{"-rgb_mode","yuv420"});
        }
        options.AddRange(new[]{"-r",N(fps),"-g",N(fps*2),
            "-b:v",N(bitrate)+"k","-maxrate",N(bitrate)+"k","-bufsize",N(bitrate*2)+"k",
            "-c:a","aac","-b:a","160k","-ar","48000","-ac","2","-flvflags","no_duration_filesize","-f","flv"});
        return options.ToArray();
    }
    public static string Scale(int width,int height,string encoder)=>
        $"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1,format={PixelFormat(encoder)}";
}

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace StreamSys32.Desktop;

internal enum CameraEffect { None, Blur, Remove }

// PP-HumanSeg preprocessing: RGB, 192x192, normalized to [-1,1], NCHW.
// Model source: OpenCV Zoo / human_segmentation_pphumanseg_2023mar.onnx.
// Only the known upstream model is accepted. No model or frame is sent over the internet.
internal sealed class CameraEffects : IDisposable
{
    internal const int Width=640, Height=360, Fps=15, Size=192;
    internal const string ModelHash="552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24";
    internal static string ModelPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","models","human_segmentation_pphumanseg_2023mar.onnx");
    private readonly InferenceSession inference;
    private readonly string inputName;
    private readonly DenseTensor<float> input=new(new[]{1,3,Size,Size});
    private readonly float[] mask=new float[Size*Size];
    private const int Bw=80,Bh=45;
    private readonly float[] small=new float[Bw*Bh*3],smooth=new float[Bw*Bh*3],scratch=new float[Bw*Bh*3];
    internal static byte[] VerifiedModel(string path)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length is <1_000_000 or >8_000_000)throw new ArgumentException("Select the official PP-HumanSeg ONNX model.");
        var bytes=new byte[(int)file.Length];file.ReadExactly(bytes);
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(ModelHash,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Model checksum mismatch. Use the official unquantized PP-HumanSeg model.");
        return bytes;
    }
    public CameraEffects(string path)
    {
        using var options=new SessionOptions{IntraOpNumThreads=2,InterOpNumThreads=1,ExecutionMode=ExecutionMode.ORT_SEQUENTIAL};
        inference=new InferenceSession(VerifiedModel(path),options);
        try
        {
            var metadata=inference.InputMetadata.Single();
            if(!metadata.Value.Dimensions.SequenceEqual(new[]{1,3,Size,Size}))throw new InvalidOperationException("Unexpected model input dimensions.");
            inputName=metadata.Key;
            // Verify real inference and output shape before any webcam is opened.
            BuildMask(new byte[Width*Height*3]);
        }
        catch {inference.Dispose();throw;}
    }
    public void Dispose()=>inference.Dispose();
    private static float Lerp(float a,float b,float t)=>a+(b-a)*t;
    private static float Sample(float[] values,int w,int h,int channels,int channel,float x,float y)
    {
        x=Math.Clamp(x,0,w-1);y=Math.Clamp(y,0,h-1);
        int x0=(int)x,y0=(int)y,x1=Math.Min(x0+1,w-1),y1=Math.Min(y0+1,h-1);
        float a=Lerp(values[(y0*w+x0)*channels+channel],values[(y0*w+x1)*channels+channel],x-x0);
        float b=Lerp(values[(y1*w+x0)*channels+channel],values[(y1*w+x1)*channels+channel],x-x0);
        return Lerp(a,b,y-y0);
    }
    private void BuildMask(byte[] rgb)
    {
        for(int y=0;y<Size;y++)for(int x=0;x<Size;x++)
        {
            int p=((y*Height/Size)*Width+x*Width/Size)*3;
            for(int c=0;c<3;c++)input[0,c,y,x]=rgb[p+c]/127.5f-1f;
        }
        using var results=inference.Run(new[]{NamedOnnxValue.CreateFromTensor(inputName,input)});
        var tensor=results.Single().AsTensor<float>();
        if(!tensor.Dimensions.ToArray().SequenceEqual(new[]{1,2,Size,Size}))throw new InvalidOperationException("Unexpected segmentation output.");
        var values=tensor.ToArray();
        // Compare class scores, as in the upstream demo; feather spatially at full resolution.
        for(int i=0;i<mask.Length;i++)mask[i]=values[i+mask.Length]>values[i]?1f:0f;
    }
    internal void BuildNativeMask(byte[] bgra,byte[] rgb,byte[] output)
    {
        if(bgra.Length!=Width*Height*4||rgb.Length!=Width*Height*3||output.Length!=Size*Size)throw new ArgumentException("Invalid camera mask buffers.");
        for(int i=0,j=0;i<bgra.Length;i+=4,j+=3){rgb[j]=bgra[i+2];rgb[j+1]=bgra[i+1];rgb[j+2]=bgra[i];}
        BuildMask(rgb);
        for(int i=0;i<mask.Length;i++)output[i]=mask[i]>=0.5f?(byte)255:(byte)0;
    }
    private void BuildBlur(byte[] rgb,int radius)
    {
        for(int y=0;y<Bh;y++)for(int x=0;x<Bw;x++)for(int c=0;c<3;c++)
        {
            int sum=0;
            for(int dy=0;dy<8;dy++)for(int dx=0;dx<8;dx++)sum+=rgb[((y*8+dy)*Width+x*8+dx)*3+c];
            small[(y*Bw+x)*3+c]=sum/64f;
        }
        Array.Copy(small,smooth,small.Length);
        for(int pass=0;pass<3;pass++)
        {
            for(int y=0;y<Bh;y++)for(int x=0;x<Bw;x++)for(int c=0;c<3;c++)
            {
                float sum=0;
                for(int d=-radius;d<=radius;d++)sum+=smooth[(y*Bw+Math.Clamp(x+d,0,Bw-1))*3+c];
                scratch[(y*Bw+x)*3+c]=sum/(2*radius+1);
            }
            for(int y=0;y<Bh;y++)for(int x=0;x<Bw;x++)for(int c=0;c<3;c++)
            {
                float sum=0;
                for(int d=-radius;d<=radius;d++)sum+=scratch[(Math.Clamp(y+d,0,Bh-1)*Bw+x)*3+c];
                smooth[(y*Bw+x)*3+c]=sum/(2*radius+1);
            }
        }
    }
    internal void Apply(byte[] rgb,CameraEffect effect,int strength)
    {
        if(rgb.Length!=Width*Height*3||effect==CameraEffect.None)throw new ArgumentException("Invalid effect frame.");
        BuildMask(rgb);
        if(effect==CameraEffect.Blur)BuildBlur(rgb,Math.Clamp(strength,1,5));
        for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
        {
            float alpha=Sample(mask,Size,Size,1,0,(x+.5f)*Size/Width-.5f,(y+.5f)*Size/Height-.5f);
            int p=(y*Width+x)*3;
            for(int c=0;c<3;c++)
            {
                // Full-screen removal uses a neutral opaque background; video encoders do not carry alpha.
                float background=effect==CameraEffect.Blur?Sample(smooth,Bw,Bh,3,c,(x+.5f)/8-.5f,(y+.5f)/8-.5f):c==0?13:c==1?20:30;
                rgb[p+c]=(byte)Math.Clamp(Lerp(background,rgb[p+c],alpha),0,255);
            }
        }
    }

    internal static async Task PublishAsync(string ffmpeg,string device,CameraEffect effect,int strength,TcpListener listener,CancellationToken ct,bool inputQueueSupported=false)
    {
        // Capture and segmentation run only when explicitly requested, on a separate worker.
        using var processor=new CameraEffects(ModelPath);
        using var client=await listener.AcceptTcpClientAsync(ct);
        listener.Stop();
        using var close=ct.Register(client.Dispose);
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-hide_banner","-nostdin","-loglevel","error"}.Concat(StreamSys32.Studio.CaptureInputOptions.Queue(inputQueueSupported,8)).Concat(new[]{"-f","dshow","-i","video="+device,
            "-an","-vf",$"fps={Fps},scale={Width}:{Height}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2",
            "-pix_fmt","rgb24","-threads","1","-f","rawvideo","pipe:1"}))info.ArgumentList.Add(arg);
        using var capture=Process.Start(info)??throw new IOException("Camera capture failed.");
        void Kill(){try{if(!capture.HasExited)capture.Kill(true);}catch{}}
        using var cancel=ct.Register(Kill);
        capture.ErrorDataReceived+=(_,_)=>{};capture.BeginErrorReadLine();
        try
        {
            var rgb=new byte[Width*Height*3];
            using var stream=client.GetStream();
            while(!ct.IsCancellationRequested)
            {
                await capture.StandardOutput.BaseStream.ReadExactlyAsync(rgb,ct);
                processor.Apply(rgb,effect,strength);
                await stream.WriteAsync(rgb,ct);
            }
        }
        finally {Kill();try{await capture.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}}
    }
}

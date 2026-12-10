using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StreamSys32.Desktop;

internal static class NativeSceneMedia
{
    internal static (byte[] Pixels,int Width,int Height) Decode(string path)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <8 or >20_000_000)throw new IOException("Native scene image size invalid.");
        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        if(decoder is not (PngBitmapDecoder or JpegBitmapDecoder)||decoder.Frames.Count!=1)throw new IOException("Native scene requires static PNG or JPEG.");
        var frame=decoder.Frames[0];int w=frame.PixelWidth,h=frame.PixelHeight;
        if(w is <2 or >4096||h is <2 or >4096)throw new IOException("Native scene image dimensions invalid.");
        var bitmap=new FormatConvertedBitmap(frame,PixelFormats.Pbgra32,null,0);
        var pixels=new byte[checked(w*h*4)];bitmap.CopyPixels(pixels,w*4,0);return(pixels,w,h);
    }
    // First native GIF milestone: full-canvas opaque frames only. Reject optimized
    // subrectangles and transparency rather than composing incorrect pixels.
    internal sealed class Animation(int width,int height,byte[][] frames,int[] ends):IDisposable
    {
        internal int Width=>width;
        internal int Height=>height;
        internal int Count=>frames.Length;
        internal int Duration=>ends[^1];
        internal int FrameAt(long elapsedMs)
        {
            int time=(int)(Math.Max(0,elapsedMs)%Duration);
            int index=Array.BinarySearch(ends,time+1);
            return index>=0?index:~index;
        }
        internal byte[] Pixels(int index)=>frames[index];
        public void Dispose(){foreach(var frame in frames)Array.Clear(frame);}
    }
    internal static Animation DecodeGif(string path)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <13 or >20_000_000)throw new IOException("Native GIF size invalid.");
        Span<byte> header=stackalloc byte[13];input.ReadExactly(header);
        if(!header[..6].SequenceEqual("GIF87a"u8)&&!header[..6].SequenceEqual("GIF89a"u8))throw new IOException("Native GIF header invalid.");
        int w=header[6]|header[7]<<8,h=header[8]|header[9]<<8;
        if(w is <2 or >640||h is <2 or >480)throw new IOException("Native GIF requires a canvas no larger than 640x480.");
        input.Position=0;
        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        if(decoder is not GifBitmapDecoder||decoder.Frames.Count is <1 or >120||(long)w*h*4*decoder.Frames.Count>32*1024*1024)
            throw new IOException("Native GIF exceeds frame or 32 MiB decoded budget.");
        var frames=new List<byte[]>();var ends=new List<int>();int total=0;
        try
        {
            foreach(var frame in decoder.Frames)
            {
                if(frame.PixelWidth!=w||frame.PixelHeight!=h||frame.Metadata is not BitmapMetadata meta||
                    meta.GetQuery("/imgdesc/Left") is not ushort left||left!=0||
                    meta.GetQuery("/imgdesc/Top") is not ushort top||top!=0)
                    throw new IOException("Native GIF requires full-canvas frames without offsets; optimized GIFs are not supported yet.");
                if(meta.ContainsQuery("/grctlext/TransparencyFlag")&&meta.GetQuery("/grctlext/TransparencyFlag") is bool transparent&&transparent)
                    throw new IOException("Native GIF transparency is not supported yet.");
                var converted=new FormatConvertedBitmap(frame,PixelFormats.Pbgra32,null,0);
                var pixels=new byte[checked(w*h*4)];frames.Add(pixels);converted.CopyPixels(pixels,w*4,0);
                for(int i=3;i<pixels.Length;i+=4)if(pixels[i]!=255)throw new IOException("Native GIF requires opaque frames.");
                int delay=meta.ContainsQuery("/grctlext/Delay")&&meta.GetQuery("/grctlext/Delay") is ushort centiseconds?centiseconds*10:100;
                total=checked(total+Math.Clamp(delay,100,10000));ends.Add(total);
            }
            return new Animation(w,h,frames.ToArray(),ends.ToArray());
        }
        catch{foreach(var frame in frames)Array.Clear(frame);throw;}
    }
    internal static byte[] PreviewJpeg(byte[] pixels,int width,int height)
    {
        var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr32,null,pixels,width*4);
        bitmap.Freeze();
        var jpeg=new JpegBitmapEncoder{QualityLevel=70};jpeg.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=new MemoryStream();jpeg.Save(output);
        if(output.Length>256*1024)throw new IOException("Native preview exceeds bound.");
        return output.ToArray();
    }
}

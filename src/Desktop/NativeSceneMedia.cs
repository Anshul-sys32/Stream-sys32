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

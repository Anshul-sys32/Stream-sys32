using System.IO;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class LayoutMedia
{
    public const long MaxBytes=20_000_000;
    private static void Local(string path)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||
           path.Length>1024||path.Any(char.IsControl)||Path.GetPathRoot(path) is not {Length:3})
            throw new ArgumentException("Choose a local PNG, JPEG or GIF file.");
    }
    public static BitmapSource Preview(string path,LayoutSource source)
    {
        Local(path);
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <8 or >MaxBytes)throw new ArgumentException("Each image or GIF must be 20 MB or smaller.");
        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        bool gif=source==LayoutSource.Gif;
        var extension=Path.GetExtension(path).ToLowerInvariant();
        if(gif?decoder is not GifBitmapDecoder||extension!=".gif":decoder is PngBitmapDecoder?extension!=".png":decoder is JpegBitmapDecoder?extension is not (".jpg" or ".jpeg"):true)
            throw new ArgumentException("The file contents must match PNG, JPEG or GIF.");
        if(decoder.Frames.Count is <1 or >300||(!gif&&decoder.Frames.Count!=1))throw new ArgumentException("Media has too many frames (GIF limit: 300).");
        long pixels=0;
        foreach(var frame in decoder.Frames)
        {
            if(frame.PixelWidth is <2 or >4096||frame.PixelHeight is <2 or >4096)throw new ArgumentException("Media dimensions must be between 2 and 4096 pixels.");
            pixels+=(long)frame.PixelWidth*frame.PixelHeight;
            if(pixels>100_000_000)throw new ArgumentException("GIF decoded pixel budget exceeded. Reduce its size or length.");
        }
        input.Position=0;
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
        var first=decoder.Frames[0];
        if(first.PixelWidth>=first.PixelHeight)image.DecodePixelWidth=Math.Min(640,first.PixelWidth);
        else image.DecodePixelHeight=Math.Min(640,first.PixelHeight);
        image.StreamSource=input;image.EndInit();image.Freeze();
        return image;
    }
    public static PreparedLayouts Stage(SceneLayouts layouts,bool horizontal,bool vertical,bool bakeText=false)
    {
        layouts.Validate();
        var dir=Path.Combine(Path.GetTempPath(),"stream-sys32-layout-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            long total=0;
            var copied=new Dictionary<(string,LayoutSource),string>();
            SceneLayout StageOne(SceneLayout scene,bool used)
            {
                if(!used)return SceneLayout.Default(scene.Vertical);
                var layers=new List<LayoutLayer>();
                foreach(var layer in scene.Layers)
                {
                    if(!layer.Visible||layer.Source is LayoutSource.Screen or LayoutSource.Camera){layers.Add(layer);continue;}
                    if(layer.Source==LayoutSource.Browser){if(bakeText)throw new ArgumentException("Browser layers require the compatible native GPU engine; hide them for FFmpeg.");layers.Add(layer);continue;}
                    if(layer.Source==LayoutSource.DynamicImage)
                    {
                        var binding=layer.ImageBinding!;
                        if(bakeText)
                        {
                            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(BoundImageMedia.Fallback(binding)));
                            var file=Path.Combine(dir,Guid.NewGuid().ToString("N")+".png");using(var output=new FileStream(file,FileMode.CreateNew)){png.Save(output);total+=output.Length;if(total>80_000_000)throw new ArgumentException("Layout media exceeds session budget.");}
                            layers.Add(layer with {Source=LayoutSource.Image,Path=file,ImageBinding=null});continue;
                        }
                        var map=new Dictionary<string,string>(StringComparer.Ordinal);
                        foreach(var kv in binding.Assets)
                        {
                            Local(kv.Value);
                            if(!copied.TryGetValue((kv.Value,LayoutSource.DynamicImage),out var assetTarget))
                            {
                                var suffix=Path.GetExtension(kv.Value).ToLowerInvariant();if(suffix is not (".png" or ".jpeg" or ".jpg"))throw new ArgumentException("Invalid image asset.");
                                assetTarget=Path.Combine(dir,Guid.NewGuid().ToString("N")+suffix);
                                using(var input=new FileStream(kv.Value,FileMode.Open,FileAccess.Read,FileShare.Read))
                                {if(input.Length is <8 or >2_000_000||total+input.Length>80_000_000)throw new ArgumentException("Image asset exceeds session budget.");total+=input.Length;using var output=new FileStream(assetTarget,FileMode.CreateNew);input.CopyTo(output);}
                                BoundImageMedia.Load(assetTarget);copied[(kv.Value,LayoutSource.DynamicImage)]=assetTarget;
                            }
                            map.Add(kv.Key,assetTarget);
                        }
                        layers.Add(layer with {ImageBinding=binding with {Assets=map}});continue;
                    }
                    if(layer.Source==LayoutSource.Text)
                    {
                        if(!bakeText){layers.Add(layer);continue;}
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(SceneTextRaster.Bitmap(layer,new Dictionary<string,string>())));
                        var file=Path.Combine(dir,Guid.NewGuid().ToString("N")+".png");using(var output=new FileStream(file,FileMode.CreateNew)){png.Save(output);if(output.Length>MaxBytes||total+output.Length>80_000_000)throw new ArgumentException("Text asset exceeds session budget.");total+=output.Length;}
                        layers.Add(layer with {Source=LayoutSource.Image,Path=file,Text=null});continue;
                    }
                    string path=layer.Path!;Local(path);
                    if(!copied.TryGetValue((path,layer.Source),out var target))
                    {
                        var suffix=layer.Source==LayoutSource.Gif?".gif":Path.GetExtension(path).ToLowerInvariant();
                        if(suffix is not (".gif" or ".jpg" or ".jpeg" or ".png"))throw new ArgumentException("Unsupported media extension.");
                        target=Path.Combine(dir,Guid.NewGuid().ToString("N")+suffix);
                        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                        {
                            if(input.Length is <8 or >MaxBytes||total+input.Length>80_000_000)throw new ArgumentException("Layout media exceeds the per-file or 80 MB session limit.");
                            total+=input.Length;
                            using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                            input.CopyTo(output);
                        }
                        Preview(target,layer.Source);
                        copied[(path,layer.Source)]=target;
                    }
                    layers.Add(layer with {Path=target});
                }
                return scene with {Layers=layers.ToArray()};
            }
            return new PreparedLayouts(new SceneLayouts(StageOne(layouts.Horizontal,horizontal),StageOne(layouts.Vertical,vertical)),dir);
        }
        catch{try{Directory.Delete(dir,true);}catch{}throw;}
    }
}
internal sealed class PreparedLayouts(SceneLayouts layouts,string directory):IDisposable
{
    public SceneLayouts Layouts {get;}=layouts;
    public void Dispose(){try{Directory.Delete(directory,true);}catch{}}
}

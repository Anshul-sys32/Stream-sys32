using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;
namespace StreamSys32.Desktop;
internal static class BoundImageMedia
{
    internal static BitmapSource Blank(){var b=BitmapSource.Create(32,32,96,96,PixelFormats.Pbgra32,null,new byte[4096],128);b.Freeze();return b;}
    internal static BitmapSource Load(string path)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||Path.GetPathRoot(path) is not {Length:3})throw new ArgumentException("Choose a local image.");
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length is <8 or >2_000_000)throw new ArgumentException("Image asset exceeds 2 MB.");
        var decoder=BitmapDecoder.Create(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(decoder.Frames.Count!=1||(decoder is PngBitmapDecoder?ext!=".png":decoder is JpegBitmapDecoder?ext is not (".jpg" or ".jpeg"):true))throw new ArgumentException("Invalid PNG/JPEG asset.");
        var frame=decoder.Frames[0];if(frame.PixelWidth is <2 or >512||frame.PixelHeight is <2 or >512)throw new ArgumentException("Image must fit 512 × 512.");
        var bmp=new WriteableBitmap(new FormatConvertedBitmap(frame,PixelFormats.Pbgra32,null,0));bmp.Freeze();return bmp;
    }
    internal static BitmapSource Fallback(SceneImageBinding binding)=>binding.Fallback is {} id?Load(binding.Assets[id]):Blank();
    internal static SceneImageBinding ImportMap(string path)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||Path.GetPathRoot(path) is not {Length:3})throw new ArgumentException("Use a local manifest.");
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <2 or >16384)throw new ArgumentException("Invalid asset map size.");
        using var doc=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=3});
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Count()!=4||root.GetProperty("schema").GetInt32()!=1)throw new ArgumentException("Invalid schema.");
        var key=root.GetProperty("key").GetString()??throw new ArgumentException("Missing key.");var fallback=root.GetProperty("fallback").GetString();
        var assets=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var p in root.GetProperty("assets").EnumerateObject())
        {
            if(assets.Count>=32||!SceneImageBinding.ValidId(p.Name)||p.Value.ValueKind!=JsonValueKind.String)throw new ArgumentException("Invalid asset.");
            string name=p.Value.GetString()!;
            if(name.Length is <1 or >100||name!=Path.GetFileName(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.Contains(':')||name.Contains('/')||name.Contains('\\')||name is "." or "..")throw new ArgumentException("Use sibling image files.");
            var full=Path.Combine(Path.GetDirectoryName(path)!,name);
            if((File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0)throw new ArgumentException("Linked asset files not supported.");
            Load(full);assets.Add(p.Name,full);
        }
        var result=new SceneImageBinding(key,assets,fallback);result.Validate();return result;
    }
}

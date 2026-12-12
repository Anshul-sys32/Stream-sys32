using System.Globalization;

namespace StreamSys32.Studio;

public enum LayoutSource { Screen, Camera, Image, Gif, Text, DynamicImage, Browser }
public sealed record LayerCrop(int Left=0,int Top=0,int Right=0,int Bottom=0)
{
    public void Validate()
    {
        if(new[]{Left,Top,Right,Bottom}.Any(n=>n<0||n>90)||Left+Right>90||Top+Bottom>90)
            throw new ArgumentException("Crop percentages must leave at least 10% of the source on each axis.");
    }
}
public sealed record LayoutLayer(LayoutSource Source,string Name,int X,int Y,int Width,int Height,LayerCrop Crop,string? Path=null,bool Visible=true,SceneText? Text=null,SceneImageBinding? ImageBinding=null,BrowserSceneSource? Browser=null,int CameraRoundness=0)
{
    public void Validate(int w,int h)
    {
        if(!Enum.IsDefined(Source)||string.IsNullOrWhiteSpace(Name)||Name.Length>100||Name.Any(char.IsControl)||
           Width<32||Height<32||Width%2!=0||Height%2!=0||X<0||Y<0||X>w-Width||Y>h-Height||Crop==null)
            throw new ArgumentException("Layer must fit the fixed canvas; dimensions must be even and at least 32 px.");
        Crop.Validate();
        if(CameraRoundness is <0 or >50||Source!=LayoutSource.Camera&&CameraRoundness!=0)throw new ArgumentException("Camera corner rounding must be 0–50% of the shorter side and is camera-only.");
        if(Source is LayoutSource.Image or LayoutSource.Gif)
        {
            if(string.IsNullOrWhiteSpace(Path)||Path.Length>1024||!System.IO.Path.IsPathFullyQualified(Path)||Path.Any(char.IsControl))
                throw new ArgumentException("Media must be a local absolute file path.");
        }
        else if(Path!=null)throw new ArgumentException("Capture/text layers do not accept media paths.");
        if(Source==LayoutSource.Text){if(Text==null)throw new ArgumentException("Text settings missing.");Text.Validate();}
        else if(Text!=null)throw new ArgumentException("Only text layers accept text settings.");
        if(Source==LayoutSource.DynamicImage){if(ImageBinding==null)throw new ArgumentException("Image binding missing.");ImageBinding.Validate();}
        else if(ImageBinding!=null)throw new ArgumentException("Only dynamic images accept bindings.");
        if(Source==LayoutSource.Browser){if(Browser==null)throw new ArgumentException("Browser source settings missing.");Browser.Validate();}
        else if(Browser!=null)throw new ArgumentException("Only browser layers accept browser settings.");
    }
}
public sealed record SceneLayout(bool Vertical,IReadOnlyList<LayoutLayer> Layers)
{
    public int Width=>Vertical?1080:1920;
    public int Height=>Vertical?1920:1080;
    public static SceneLayout Default(bool vertical)
    {
        int w=vertical?1080:1920,h=vertical?1920:1080;
        return new(vertical,new LayoutLayer[]{
            new(LayoutSource.Screen,"Screen",0,0,w,h,new()),
            new(LayoutSource.Camera,"Camera",w-(vertical?360:480)-32,h-(vertical?202:270)-32,vertical?360:480,vertical?202:270,new(),Visible:false)
        });
    }
    public void Validate()
    {
        if(Layers==null||Layers.Count<2||Layers.Count>10||
           Layers.Count(x=>x?.Source==LayoutSource.Screen)!=1||Layers.Count(x=>x?.Source==LayoutSource.Camera)!=1||
           Layers.Count(x=>x?.Source==LayoutSource.Gif&&x.Visible)>2)
            throw new ArgumentException("Keep one screen, one camera and up to eight media layers (two visible GIFs). The background canvas is separate from all layers.");
        foreach(var layer in Layers){if(layer==null)throw new ArgumentException("Invalid layer.");layer.Validate(Width,Height);}
    }
}
public sealed record SceneLayouts(SceneLayout Horizontal,SceneLayout Vertical)
{
    public static SceneLayouts Default()=>new(SceneLayout.Default(false),SceneLayout.Default(true));
    public void Validate()
    {
        if(Horizontal==null||Vertical==null||Horizontal.Vertical||!Vertical.Vertical)throw new ArgumentException("Invalid canvas orientations.");
        Horizontal.Validate();Vertical.Validate();
    }
    public SceneLayout For(bool vertical)=>vertical?Vertical:Horizontal;
}

/// <summary>Build only from validated numbers and internally generated stream labels, never user strings.</summary>
public static class LayoutFilters
{
    private static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
    public static string Transform(LayoutLayer layer,bool alpha)
    {
        var c=layer.Crop;
        c.Validate();
        // Floor to even dimensions/offsets for chroma-subsampled camera and display sources.
        string crop=$"crop=w='max(2,trunc(iw*{N(100-c.Left-c.Right)}/200)*2)':h='max(2,trunc(ih*{N(100-c.Top-c.Bottom)}/200)*2)':x='trunc(iw*{N(c.Left)}/200)*2':y='trunc(ih*{N(c.Top)}/200)*2'";
        string w=N(layer.Width),h=N(layer.Height);
        return $"{crop},scale={w}:{h}:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1,"+
            (alpha?"format=rgba,":"format=yuv420p,")+
            $"pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:color="+(alpha?"black@0":"black");
    }
    public static string Background(int width,int height)
    {
        if((width,height) is not ((1920,1080) or (1080,1920) or (1280,720) or (720,1280)))throw new ArgumentException("Invalid fixed canvas.");
        // Derive only timing from the screen input. All pixels are replaced by black.
        return $"scale=2:2,format=yuv420p,drawbox=x=0:y=0:w=iw:h=ih:color=black:t=fill,pad={width}:{height}:0:0:color=black,setsar=1";
    }
}

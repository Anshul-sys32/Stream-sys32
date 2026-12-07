namespace StreamSys32.Studio;

public sealed record SceneLayer(int X,int Y,int Width,int Height,int Left=0,int Top=0,int Right=0,int Bottom=0,string? Asset=null)
{
    public void Validate()
    {
        if(X is < -3840 or >3840||Y is < -3840 or >3840||Width is < 2 or >3840||Height is < 2 or >3840||
           Left<0||Top<0||Right<0||Bottom<0||Left>95||Right>95||Top>95||Bottom>95||Left+Right>=100||Top+Bottom>=100)
            throw new ArgumentException("Invalid layer geometry or crop percentages.");
    }
    public string Filter()
    {
        Validate();
        return $"crop=trunc(iw*{100-Left-Right}/200)*2:trunc(ih*{100-Top-Bottom}/200)*2:iw*{Left}/100:ih*{Top}/100,scale={Width/2*2}:{Height/2*2},setsar=1";
    }
}
public sealed record SceneLayout(SceneLayer Screen,SceneLayer Camera,SceneLayer[] Images)
{
    public static SceneLayout Default(bool vertical)=>vertical
        ?new(new(0,656,1080,608),new(40,1350,480,270),Array.Empty<SceneLayer>())
        :new(new(0,0,1920,1080),new(1400,760,480,270),Array.Empty<SceneLayer>());
    public void Validate()
    {
        Screen.Validate();Camera.Validate();
        if(Images.Length>8)throw new ArgumentException("Maximum eight overlays per orientation.");
        foreach(var image in Images){image.Validate();if(string.IsNullOrWhiteSpace(image.Asset))throw new ArgumentException("Missing overlay asset.");}
    }
}

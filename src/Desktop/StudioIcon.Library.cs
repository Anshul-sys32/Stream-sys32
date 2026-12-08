using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StreamSys32.Desktop;

public static partial class StudioIcon
{
    internal static readonly Geometry Plus=Frozen("M12,4 V20 M4,12 H20");
    internal static readonly Geometry Refresh=Frozen("M20,10 A8,8 0 0 0 5,7 L3,10 M3,4 V10 H9 M4,14 A8,8 0 0 0 19,17 L21,14 M21,20 V14 H15");
    internal static readonly Geometry Image=Frozen("M3,3 H21 V21 H3 Z M3,17 L9,11 13,15 16,12 21,17");
    internal static readonly Geometry Upload=Frozen("M12,16 V3 M7,8 L12,3 17,8 M4,15 V21 H20 V15");
    internal static readonly Geometry Download=Frozen("M12,3 V16 M7,11 L12,16 17,11 M4,17 V21 H20 V17");
    internal static readonly Geometry Game=Frozen("M7,7 H17 Q21,7 22,17 Q22,21 18,19 L15,16 H9 L6,19 Q2,21 2,17 Q3,7 7,7 Z M7,9 V15 M4,12 H10 M16,10 H17 M19,13 H20");
    internal static readonly Geometry Close=Frozen("M5,5 L19,19 M19,5 L5,19");
    internal static readonly Geometry Keyboard=Frozen("M2,5 H22 V19 H2 Z M5,9 H7 M10,9 H12 M15,9 H17 M5,13 H7 M10,13 H12 M15,13 H19 M7,16 H17");
    internal static readonly Geometry Chat=Frozen("M3,3 H21 V17 H10 L4,22 V17 H3 Z M7,8 H17 M7,12 H14");
    internal static readonly Geometry Edit=Frozen("M4,16 L16,4 20,8 8,20 H4 Z M13,7 L17,11");
    internal static readonly Geometry Mic=Frozen("M9,4 A3,3 0 0 1 15,4 V12 A3,3 0 0 1 9,12 Z M5,10 V12 A7,7 0 0 0 19,12 V10 M12,19 V22 M8,22 H16");
    internal static readonly Geometry Speaker=Frozen("M3,9 H7 L12,4 V20 L7,15 H3 Z M16,8 Q20,12 16,16 M19,5 Q25,12 19,19");
    internal static readonly Geometry Check=Frozen("M4,12 L9,17 20,6");
    internal static readonly Geometry Sliders=Frozen("M3,6 H8 M12,6 H21 M8,3 V9 H12 V3 Z M3,12 H15 M19,12 H21 M15,9 V15 H19 V9 Z M3,18 H5 M9,18 H21 M5,15 V21 H9 V15 Z");
    internal static readonly Geometry Flag=Frozen("M5,22 V3 H20 L16,8 20,13 H5");
    internal static readonly Geometry Copy=Frozen("M8,8 H21 V21 H8 Z M16,8 V3 H3 V16 H8");
    internal static readonly Geometry Trash=Frozen("M3,6 H21 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17");
    internal static readonly Geometry Arrow=Frozen("M3,12 H21 M15,6 L21,12 15,18");
    internal static readonly Geometry External=Frozen("M13,3 H21 V11 M21,3 L10,14 M10,4 H3 V21 H20 V14");
    internal static readonly Geometry Link=Frozen("M10,13 A4,4 0 0 0 16,13 L20,9 A4,4 0 0 0 14,3 L10,7 M14,11 A4,4 0 0 0 8,11 L4,15 A4,4 0 0 0 10,21 L14,17");
    internal static readonly Geometry Monitor=Frozen("M3,4 H21 V17 H3 Z M12,17 V21 M7,21 H17");
    internal static readonly Geometry Layers=Frozen("M12,2 L22,8 12,14 2,8 Z M2,12 L12,18 22,12 M2,16 L12,22 22,16");
    internal static readonly Geometry Save=Frozen("M3,3 H18 L21,6 V21 H3 Z M7,3 V10 H16 V3 M7,21 V14 H17 V21");
    internal static readonly Geometry Up=Frozen("M12,20 V4 M5,11 L12,4 19,11");
    internal static readonly Geometry Down=Frozen("M12,4 V20 M5,13 L12,20 19,13");
    internal static readonly Geometry Crop=Frozen("M6,2 V18 H22 M2,6 H18 V22");
    internal static readonly Geometry Send=Frozen("M2,3 L22,12 2,21 6,12 Z M6,12 H22");
    internal static readonly Geometry Settings=Frozen("M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 M12,2 L14,5 17,5 20,8 19,11 22,12 19,14 20,17 17,20 14,19 12,22 10,19 7,20 4,17 5,14 2,12 5,10 4,7 7,4 10,5 Z");
    internal static void Apply(Button button,Geometry geometry)=>SetData(button,geometry);
    internal static FrameworkElement PlatformMark(string? platform)
    {
        var kind=platform?.ToLowerInvariant();
        var fill=kind switch{"youtube"=>"#D91E35","twitch"=>"#7043D8","kick"=>"#53FC18",_=>null};
        var tile=new Border{Width=28,Height=28,CornerRadius=new CornerRadius(7),Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        if(fill==null)tile.SetResourceReference(Border.BackgroundProperty,"FieldBrush");
        else tile.Background=(Brush)new BrushConverter().ConvertFromString(fill)!;
        var path=new System.Windows.Shapes.Path{Width=17,Height=17,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,StrokeLineJoin=PenLineJoin.Round};
        switch(kind)
        {
            case "youtube":path.Data=Frozen("M8,4 L20,12 8,20 Z");path.Fill=Brushes.White;break;
            case "twitch":path.Data=Frozen("M3,3 H21 V15 L16,20 H11 L7,23 V20 H3 Z M10,7 V13 M16,7 V13");path.Stroke=Brushes.White;path.StrokeThickness=2;break;
            case "kick":path.Data=Frozen("M5,3 H10 V9 L16,3 H22 L14,12 22,21 H16 L10,15 V21 H5 Z");path.Fill=Brushes.Black;break;
            default:path.Data=Link;path.StrokeThickness=1.8;path.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty,"AccentBrush");break;
        }
        tile.Child=path;return tile;
    }
    internal static string? PlatformFromServer(string? server)
    {
        if(!Uri.TryCreate(server,UriKind.Absolute,out var uri))return null;
        var host=uri.IdnHost;
        if(host.Equals("youtube.com",StringComparison.OrdinalIgnoreCase)||host.EndsWith(".youtube.com",StringComparison.OrdinalIgnoreCase))return "YouTube";
        if(host.Equals("ingest.global-contribute.live-video.net",StringComparison.OrdinalIgnoreCase)||host.EndsWith(".twitch.tv",StringComparison.OrdinalIgnoreCase))return "Twitch";
        if(host.Equals("stream.kick.com",StringComparison.OrdinalIgnoreCase))return "Kick";
        return null;
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;
namespace StreamSys32.Desktop;
internal static class SceneTextRaster
{
    internal static BitmapSource Bitmap(LayoutLayer layer,IReadOnlyDictionary<string,string> values)
    {
        var style=layer.Text??throw new ArgumentException("Missing text.");style.Validate();
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(style.Color));brush.Freeze();
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            var text=new FormattedText(SceneLiveValues.Resolve(style.Template,values),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,style.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),style.FontSize,brush,1)
            {MaxTextWidth=layer.Width,MaxTextHeight=layer.Height,Trimming=TextTrimming.CharacterEllipsis,TextAlignment=style.Alignment switch{"left"=>TextAlignment.Left,"right"=>TextAlignment.Right,_=>TextAlignment.Center}};
            dc.PushClip(new RectangleGeometry(new Rect(0,0,layer.Width,layer.Height)));dc.DrawText(text,new Point(0,Math.Max(0,(layer.Height-text.Height)/2)));dc.Pop();
        }
        var bmp=new RenderTargetBitmap(layer.Width,layer.Height,96,96,PixelFormats.Pbgra32);bmp.Render(visual);bmp.Freeze();return bmp;
    }
    internal static (byte[] Pixels,int Width,int Height) Pixels(BitmapSource bmp)
    {int w=bmp.PixelWidth,h=bmp.PixelHeight;var pixels=new byte[checked(w*h*4)];bmp.CopyPixels(pixels,w*4,0);return(pixels,w,h);}
}

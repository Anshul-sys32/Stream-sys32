using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private string? customBreakPath;
    private bool breakActive,sceneBusy;
    private void ChooseBreakImage(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        var picker=new OpenFileDialog {Title="Choose break screen image",Filter="Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"};
        if(picker.ShowDialog(this)!=true)return;
        customBreakPath=picker.FileName;
        BreakImageLabel.Text=Path.GetFileName(customBreakPath);
        EnableBreak.IsChecked=true;
    }
    private void ResetBreakImage(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        customBreakPath=null;BreakImageLabel.Text="Built-in break screen";
    }
    private string? PrepareBreakImage()
    {
        if(EnableBreak.IsChecked!=true)return null;
        const int w=1920,h=1080;
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(13,20,30)),null,new Rect(0,0,w,h));
            if(customBreakPath!=null)
            {
                using var input=new FileStream(customBreakPath,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(input.Length is <8 or >20_000_000)throw new ArgumentException("Break image must be smaller than 20 MB.");
                var image=new BitmapImage();
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=w;image.StreamSource=input;image.EndInit();image.Freeze();
                if(image.PixelWidth<=0||image.PixelHeight<=0||image.PixelHeight>8192)throw new ArgumentException("Invalid break image dimensions.");
                double scale=Math.Min(w/(double)image.PixelWidth,h/(double)image.PixelHeight);
                double iw=image.PixelWidth*scale,ih=image.PixelHeight*scale;
                dc.DrawImage(image,new Rect((w-iw)/2,(h-ih)/2,iw,ih));
            }
            else
            {
                var title=new FormattedText("BE RIGHT BACK",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),96,Brushes.White,1);
                var subtitle=new FormattedText("Stream resumes shortly",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),40,new SolidColorBrush(Color.FromRgb(94,234,212)),1);
                dc.DrawText(title,new Point((w-title.Width)/2,440));
                dc.DrawText(subtitle,new Point((w-subtitle.Width)/2,570));
            }
        }
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path=Path.Combine(Path.GetTempPath(),"stream-sys32-break-"+Guid.NewGuid().ToString("N")+".png");
        try {using var output=new FileStream(path,FileMode.CreateNew);encoder.Save(output);return path;}
        catch {try{File.Delete(path);}catch{}throw;}
    }
    private void RenderSceneControls()
    {
        bool available=session?.CanSwitchScene==true;
        SceneToggle.IsEnabled=available&&!sceneBusy;
        SceneToggle.Content=breakActive?"Resume desktop":"Show break screen";
        SceneStatus.Text=available?(breakActive?"Break scene selected · audio stays live":"Desktop scene · audio stays live"):"Enable break screen in Scenes before starting.";
    }
    private async void ToggleBreakScene(object sender,RoutedEventArgs e)
    {
        var active=session;
        if(active?.CanSwitchScene!=true||sceneBusy)return;
        sceneBusy=true;RenderSceneControls();
        try
        {
            bool requested=!breakActive;
            if(await active.SetBreakAsync(requested)&&session==active)breakActive=requested;
        }
        finally {sceneBusy=false;RenderSceneControls();}
    }
}

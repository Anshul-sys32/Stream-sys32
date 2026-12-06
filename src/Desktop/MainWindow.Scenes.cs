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
    private bool breakActive,cameraActive,sceneBusy;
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
    private async void DetectCameraDevices(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        CameraStatus.Text="Finding DirectShow cameras…";
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var result=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-list_devices","true","-f","dshow","-i","dummy"},timeout.Token);
            var devices=System.Text.RegularExpressions.Regex.Matches(result.Output,"\\\"([^\\\"\\r\\n]{1,256})\\\"\\s*\\(video\\)")
                .Select(m=>m.Groups[1].Value).Distinct(StringComparer.Ordinal).Take(64).ToList();
            if(devices.Count==0&&result.Output.Contains("DirectShow video devices",StringComparison.Ordinal))
            {
                bool video=false;
                foreach(var line in result.Output.Split('\n'))
                {
                    if(line.Contains("DirectShow video devices")){video=true;continue;}
                    if(line.Contains("DirectShow audio devices"))video=false;
                    if(!video||line.Contains("Alternative name"))continue;
                    var match=System.Text.RegularExpressions.Regex.Match(line,"\\\"([^\\\"\\r\\n]{1,256})\\\"");
                    if(match.Success&&!devices.Contains(match.Groups[1].Value)&&devices.Count<64)devices.Add(match.Groups[1].Value);
                }
            }
            CameraChoices.ItemsSource=devices;
            CameraStatus.Text=devices.Count==0?"No cameras detected. Enter the exact DirectShow device name or check Windows camera permissions.":"Select a camera from the list.";
        }
        catch {CameraStatus.Text="Camera detection failed. Check FFmpeg and Windows camera permissions.";}
        finally {captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=youtubeOperation==null;}
    }
    private void CameraChoiceChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(CameraChoices.SelectedItem is string name){CameraDevice.Text=name;EnableCamera.IsChecked=true;}
    }
    private void RenderSceneControls()
    {
        bool available=session?.CanSwitchScene==true;
        bool cameraAvailable=session?.CanSwitchCamera==true;
        SceneToggle.IsEnabled=available&&!sceneBusy;
        CameraToggle.IsEnabled=cameraAvailable&&!sceneBusy&&!breakActive;
        SceneToggle.Content=breakActive?"Resume previous scene":"Show break screen";
        CameraToggle.Content=cameraActive?"Return to desktop":"Full-screen camera";
        SceneStatus.Text=session==null?"Enable scenes before starting.":breakActive?"Break screen · audio stays live":cameraActive?"Full-screen camera · audio stays live":"Desktop scene · audio stays live";
    }
    private async void ToggleBreakScene(object sender,RoutedEventArgs e)=>await SwitchSceneAsync(false);
    private async void ToggleCameraScene(object sender,RoutedEventArgs e)=>await SwitchSceneAsync(true);
    private async Task SwitchSceneAsync(bool camera)
    {
        var active=session;
        if(active==null||sceneBusy||!(camera?active.CanSwitchCamera:active.CanSwitchScene))return;
        if(camera&&breakActive){Log("Resume the break screen before switching camera.");return;}
        sceneBusy=true;RenderSceneControls();
        try
        {
            bool requested=camera?!cameraActive:!breakActive;
            bool ok=camera?await active.SetCameraAsync(requested):await active.SetBreakAsync(requested);
            if(ok&&session==active){if(camera)cameraActive=requested;else breakActive=requested;}
        }
        finally {sceneBusy=false;RenderSceneControls();}
    }
}

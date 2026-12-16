using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private string? customBreakPath,customEndingPath;
    // Existing scene transitions remain engine-confirmed cuts with optional cue audio.
    // No independent staged compositor or arbitrary fade/stinger is advertised.
    private bool endingActive;
    private bool breakActive,cameraActive,sceneBusy;
    private void ChooseBreakImage(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        var picker=new OpenFileDialog {Title="Choose break screen image",Filter="Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"};
        if(picker.ShowDialog(this)!=true)return;
        breakCustomId=null;customBreakPath=picker.FileName;
        BreakImageLabel.Text=Path.GetFileName(customBreakPath);
        EnableBreak.IsChecked=true;SaveCustomScenes();
    }
    private void ResetBreakImage(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        breakCustomId=null;customBreakPath=null;BreakImageLabel.Text="Built-in break screen";SaveCustomScenes();
    }
    private string? PrepareBreakImage()=>EnableBreak.IsChecked==true?(FindCustom(breakCustomId) is {} scene?CustomSceneLibrary.Render(scene.Layouts.Horizontal,1080):PrepareSceneImage(customBreakPath,false)):null;
    private string? PrepareEndingImage()=>EnableEnding.IsChecked==true?(FindCustom(endingCustomId) is {} scene?CustomSceneLibrary.Render(scene.Layouts.Horizontal,1080):PrepareSceneImage(customEndingPath,true)):null;
    private string PrepareSceneImage(string? customPath,bool ending)
    {
        const int w=1920,h=1080;
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(13,20,30)),null,new Rect(0,0,w,h));
            if(customPath!=null)
            {
                using var input=new FileStream(customPath,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(input.Length is <8 or >20_000_000)throw new ArgumentException("Scene image must be smaller than 20 MB.");
                var image=new BitmapImage();
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=w;image.StreamSource=input;image.EndInit();image.Freeze();
                if(image.PixelWidth<=0||image.PixelHeight<=0||image.PixelHeight>8192)throw new ArgumentException("Invalid scene image dimensions.");
                double scale=Math.Min(w/(double)image.PixelWidth,h/(double)image.PixelHeight);
                double iw=image.PixelWidth*scale,ih=image.PixelHeight*scale;
                dc.DrawImage(image,new Rect((w-iw)/2,(h-ih)/2,iw,ih));
            }
            else
            {
                var title=new FormattedText(ending?"THANKS FOR WATCHING":"BE RIGHT BACK",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),96,Brushes.White,1);
                var subtitle=new FormattedText(ending?"See you next time":"Stream resumes shortly",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),40,new SolidColorBrush(Color.FromRgb(94,234,212)),1);
                dc.DrawText(title,new Point((w-title.Width)/2,440));
                dc.DrawText(subtitle,new Point((w-subtitle.Width)/2,570));
            }
        }
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path=Path.Combine(Path.GetTempPath(),(ending?"stream-sys32-ending-":"stream-sys32-break-")+Guid.NewGuid().ToString("N")+".png");
        try {using var output=new FileStream(path,FileMode.CreateNew);encoder.Save(output);return path;}
        catch {try{File.Delete(path);}catch{}throw;}
    }
    private void ChooseEndingImage(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        var picker=new OpenFileDialog{Title="Choose ending screen image",Filter="Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"};
        if(picker.ShowDialog(this)!=true)return;
        endingCustomId=null;customEndingPath=picker.FileName;EndingImageLabel.Text=Path.GetFileName(customEndingPath);EnableEnding.IsChecked=true;SaveCustomScenes();
    }
    private void ResetEndingImage(object sender,RoutedEventArgs e)
    {if(session!=null)return;endingCustomId=null;customEndingPath=null;EndingImageLabel.Text="Built-in ending screen";SaveCustomScenes();}
    private async void ToggleEndingScene(object sender,RoutedEventArgs e)=>await SwitchEndingSceneAsync();
    private async Task SwitchEndingSceneAsync()
    {
        var active=session;if(active?.CanSwitchEnding!=true||sceneBusy||bitrateRestarting)return;
        sceneBusy=true;RenderSceneControls();
        try{bool requested=!endingActive;if(await active.SetEndingAsync(requested)&&session==active)endingActive=requested;}
        finally{sceneBusy=false;RenderSceneControls();}
    }
    private async void DetectCameraDevices(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        bool native=EnableNativeFull.IsChecked==true;
        CameraStatus.Text=native?"Finding Media Foundation cameras…":"Finding DirectShow cameras…";
        try
        {
            if(EnableNativeFull.IsChecked==true&&NativeEngineExtension.Installed() is {Version:"0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"} install)
            {
                var names=await Task.Run(()=>{using var module=new NativeEngineModule(install);return module.NativeCameraNames();});
                var choices=names.Append(PhoneCameraClient.DeviceName).Distinct(StringComparer.Ordinal).ToArray();
                CameraChoices.ItemsSource=choices;CameraChoices.SelectedItem=choices.Contains(CameraDevice.Text)?CameraDevice.Text:null;
                CameraStatus.Text=names.Length==0?"No Media Foundation cameras detected.":"Select a unique Media Foundation camera name.";
                return;
            }
            if(native){CameraStatus.Text="Native camera detection requires a camera-compatible Native Engine v0.2.0+. No FFmpeg fallback.";return;}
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
            var previous=CameraDevice.Text;
            CameraChoices.ItemsSource=devices;
            CameraChoices.SelectedItem=devices.Contains(previous)?previous:null;
            CameraStatus.Text=devices.Count==0?"No cameras detected. Enter the exact DirectShow device name or check Windows camera permissions.":"Select a camera from the list.";
        }
        catch {CameraStatus.Text=native?"Media Foundation camera detection failed. Check Native Engine and Windows camera permissions.":"DirectShow camera detection failed. Check FFmpeg and Windows camera permissions.";}
        finally {captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=youtubeOperation==null;}
    }
    private void SelectPhoneCamera(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy)return;
        EnableCamera.IsChecked=true;
        CameraChoices.SelectedItem=null;
        CameraDevice.Text=PhoneCameraClient.DeviceName;
        CameraStatus.Text="Paired phone camera selected. Start relay and enable camera on Android; preview here before streaming.";
    }
    private void PreviewPhoneCamera(object sender,RoutedEventArgs e)=>TestPhoneWebcam();
    private void TestPhoneWebcam()
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        if(NetworkMode.SelectedIndex!=0||Adapter.SelectedItem is not AdapterChoice adapter||
            !StreamSys32.Studio.PhonePairing.TryParse(PhoneAddress.Text+"\n"+Fingerprint.Text+"\n"+Token.Password,out var endpoint,out var fingerprint,out var token)||
            !System.Net.IPEndPoint.TryParse(endpoint,out var phone))
        {CameraStatus.Text="Select standard Phone relay, the streaming adapter and valid pairing first.";return;}
        var route=new RouteConfig(RouteMode.AndroidFanout,adapter,phone,fingerprint,token,true);
        var preview=new WriteableBitmap(NativeCameraMailbox.Width,NativeCameraMailbox.Height,96,96,PixelFormats.Bgra32,null);
        var image=new System.Windows.Controls.Image{Source=preview,Width=480,Height=270,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center};
        ShowHardwareTest("Phone camera test","Live local preview over the paired encrypted relay. Enable camera on Android and keep the app visible. No FFmpeg, virtual webcam, publishing or recording.",image,async ct=>{
            await Task.Run(()=>PhoneCameraClient.PreviewLiveAsync(route,frame=>{
                if(ct.IsCancellationRequested)return false;
                Dispatcher.Invoke(()=>{
                    if(ct.IsCancellationRequested)return;
                    preview.WritePixels(new Int32Rect(0,0,NativeCameraMailbox.Width,NativeCameraMailbox.Height),frame.Pixels,NativeCameraMailbox.Width*4,0);
                    CameraStatus.Text=$"Phone camera receiving · estimated frame age {frame.AgeMs} ms.";
                });
                return !ct.IsCancellationRequested;
            },ct),ct);
        },CameraStatus,"Phone camera test failed. Check paired relay connection, update both apps, enable camera on Android and keep the app visible. No fresh frame or connection within the test deadline.");
    }
    private void CameraChoiceChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(CameraChoices.SelectedItem is string name)CameraDevice.Text=name;
    }
    private CameraEffect SelectedCameraEffect()=>CameraBackground.SelectedIndex switch {1=>CameraEffect.Blur,2=>CameraEffect.Remove,_=>CameraEffect.None};
    private void CameraOffloadChanged(object sender,RoutedEventArgs e)=>CameraOptionsChanged(sender,e);
    private void CameraOptionsChanged(object sender,RoutedEventArgs e)
    {
        if(CameraOptions==null||CameraBackground==null||BlurOptions==null||CameraModelOptions==null)return;
        CameraOptions.Visibility=EnableCamera.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        BlurOptions.Visibility=SelectedCameraEffect()==CameraEffect.Blur?Visibility.Visible:Visibility.Collapsed;
        CameraModelOptions.Visibility=SelectedCameraEffect()!=CameraEffect.None?Visibility.Visible:Visibility.Collapsed;
        CameraModelStatus.Text=File.Exists(CameraEffects.ModelPath)?(ExperimentalCameraOffload?.IsChecked==true?"Model installed. Experimental phone offloading enabled for Android streaming.":"Model installed. Background AI runs on the PC."):"Install the segmentation model once to use background effects." ;
    }
    private async void InstallCameraModel(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        string? temp=null;
        try
        {
            CameraModelStatus.Text="Downloading and verifying PP-HumanSeg…";
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            using var http=new System.Net.Http.HttpClient();
            using var response=await http.GetAsync("https://huggingface.co/opencv/opencv_zoo/resolve/main/models/human_segmentation_pphumanseg/human_segmentation_pphumanseg_2023mar.onnx",System.Net.Http.HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>8_000_000)throw new IOException();
            Directory.CreateDirectory(Path.GetDirectoryName(CameraEffects.ModelPath)!);
            temp=CameraEffects.ModelPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var input=await response.Content.ReadAsStreamAsync(timeout.Token))
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                var buffer=new byte[65536];int total=0,read;
                while((read=await input.ReadAsync(buffer,timeout.Token))!=0)
                {
                    total+=read;if(total>8_000_000)throw new IOException();
                    await output.WriteAsync(buffer.AsMemory(0,read),timeout.Token);
                }
            }
            string verified=temp;
            await Task.Run(()=>CameraEffects.VerifiedModel(verified));
            File.Move(temp,CameraEffects.ModelPath,true);
            CameraModelStatus.Text="Model installed and checksum verified. Inference is checked on the selected device before streaming.";
        }
        catch {CameraModelStatus.Text="Model install failed. Check your connection or import the official ONNX file.";}
        finally {if(temp!=null)try{File.Delete(temp);}catch{} captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=youtubeOperation==null;}
    }
    private async void ImportCameraModel(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        var picker=new OpenFileDialog{Title="Select the official unquantized PP-HumanSeg model",Filter="ONNX model (*.onnx)|*.onnx"};
        if(picker.ShowDialog(this)!=true)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        string? temp=null;
        try
        {
            var bytes=await Task.Run(()=>CameraEffects.VerifiedModel(picker.FileName));
            Directory.CreateDirectory(Path.GetDirectoryName(CameraEffects.ModelPath)!);
            temp=CameraEffects.ModelPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            await File.WriteAllBytesAsync(temp,bytes);
            string verified=temp;
            await Task.Run(()=>CameraEffects.VerifiedModel(verified));
            File.Move(temp,CameraEffects.ModelPath,true);
            CameraModelStatus.Text="Model imported and checksum verified.";
        }
        catch {CameraModelStatus.Text="Import failed. Use the official unquantized PP-HumanSeg model.";}
        finally {if(temp!=null)try{File.Delete(temp);}catch{} captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=youtubeOperation==null;}
    }
    private void RenderSceneControls()
    {
        bool available=session?.CanSwitchScene==true;
        bool cameraAvailable=session?.CanSwitchCamera==true;
        RenderWebcamOrientation();
        SceneToggle.IsEnabled=available&&!sceneBusy&&!endingActive&&!bitrateRestarting;
        LiveDataToggle.IsEnabled=session?.LiveValues?.AllowedKeys.Length>0;
        CustomSceneToggle.IsEnabled=session?.CanSwitchCustomScene==true&&!sceneBusy&&!endingActive&&!bitrateRestarting;
        CameraToggle.IsEnabled=cameraAvailable&&!sceneBusy&&!breakActive&&!endingActive&&!bitrateRestarting;
        EndingToggle.IsEnabled=session?.CanSwitchEnding==true&&!sceneBusy&&!bitrateRestarting;
        SceneToggle.Visibility=StudioVisible(session?.HasBreakScene==true);
        EndingToggle.Visibility=StudioVisible(session?.HasEndingScene==true);
        CustomSceneToggle.Visibility=StudioVisible(session?.CustomScenes.Count>0);
        CameraToggle.Visibility=StudioVisible(session is {HasCameraScene:true,NativeFull:false});
        LiveDataToggle.Visibility=StudioVisible(session?.LiveValues?.AllowedKeys.Length>0);
        EndingToggle.Content=endingActive?"Resume previous scene":"Show ending screen";
        SceneToggle.Content=breakActive?"Resume previous scene":"Show break screen";
        CameraToggle.Content=cameraActive?"Return to stream layout":"Full-screen camera";
        SceneStatus.Text=session==null?"No active scene":sceneBusy?"Switching scene…":endingActive?"Ending screen · audio stays live":breakActive?"Break screen · audio stays live":customActive>=0?"Custom scene · audio stays live":cameraActive?"Full-screen camera · audio stays live":"Stream layout · audio stays live";
    }
    private void RenderWebcamOrientation()
    {
        if(WebcamOrientationPanel==null)return;
        var control=session?.CameraOrientation;
        WebcamOrientationPanel.Visibility=control!=null?Visibility.Visible:Visibility.Collapsed;
        if(control==null)return;
        int v=control.Value;
        WebcamOrientationStatus.Text=$"Rotation: {(v&3)*90}° · applies to next camera frames";
        WebcamMirrorButton.Content=(v&4)!=0?"Mirror: on":"Mirror: off";
    }
    private void RotateLiveWebcam(object sender,RoutedEventArgs e)
    {
        if(session?.CameraOrientation is {} control&&sender is System.Windows.Controls.Button b&&b.Tag is string tag&&int.TryParse(tag,out int delta)&&delta is -1 or 1){control.Rotate(delta);RenderWebcamOrientation();}
    }
    private void MirrorLiveWebcam(object sender,RoutedEventArgs e)
    {
        session?.CameraOrientation?.Mirror();RenderWebcamOrientation();
    }
    private async void ToggleBreakScene(object sender,RoutedEventArgs e)=>await SwitchSceneAsync(false,"desktop button");
    private async void ToggleCameraScene(object sender,RoutedEventArgs e)=>await SwitchSceneAsync(true,"desktop button");
    private async Task SwitchSceneAsync(bool camera,string source)
    {
        var active=session;
        if(active==null||sceneBusy||endingActive||bitrateRestarting||!(camera?active.CanSwitchCamera:active.CanSwitchScene))return;
        if(camera&&breakActive){Log("Resume the break screen before switching camera.");return;}
        sceneBusy=true;RenderSceneControls();
        try
        {
            bool requested=camera?!cameraActive:!breakActive;
            Log($"Scene request: {(camera?"camera":"break")} {(requested?"ON":"OFF")} · source: {source}.");
            bool ok=camera?await active.SetCameraAsync(requested):await active.SetBreakAsync(requested);
            if(ok&&session==active){if(camera)cameraActive=requested;else breakActive=requested;}
        }
        finally {sceneBusy=false;RenderSceneControls();}
    }
}

using System.Windows;
using System.Windows.Controls;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool cameraBusy;
    private bool? cameraVisible, blurEnabled;
    private void RenderCamera()
    {
        CameraToggle.IsEnabled=!cameraBusy && cameraVisible.HasValue;
        BlurToggle.IsEnabled=!cameraBusy && blurEnabled.HasValue;
        CameraToggle.Content=cameraVisible switch {true=>"Hide camera",false=>"Show camera",_=>"Hide / show camera"};
        BlurToggle.Content=blurEnabled switch {true=>"Background blur: on",false=>"Background blur: off",_=>"Background blur"};
    }
    private async Task CameraAction(Func<ObsCameraClient,Task> operation)
    {
        if(cameraBusy) return;
        cameraBusy=true; RenderCamera();
        CameraSource.IsEnabled=false; BlurFilter.IsEnabled=false;
        try
        {
            if(!int.TryParse(ObsPort.Text,out int port)||port is <1 or >65535) throw new ArgumentException();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var obs=await ObsCameraClient.Connect(port,ObsPassword.Password,timeout.Token);
            await operation(obs);
        }
        catch
        {
            cameraVisible=null; blurEnabled=null;
            CameraStatus.Text="Camera state unknown. Check OBS WebSocket, password, source and filter; refresh before toggling.";
        }
        finally {cameraBusy=false;CameraSource.IsEnabled=true;BlurFilter.IsEnabled=true;RenderCamera();}
    }
    private async void LoadCameras(object sender,RoutedEventArgs e)
    {
        await CameraAction(async obs=>{
            cameraVisible=null;blurEnabled=null;
            BlurFilter.ItemsSource=null;
            CameraSource.ItemsSource=await obs.Cameras();
            CameraSource.SelectedIndex=-1;
            CameraStatus.Text="Choose the webcam placement. No source was changed.";
        });
    }
    private async void CameraSelected(object sender,SelectionChangedEventArgs e)
    {
        if(cameraBusy || !IsLoaded) return;
        cameraVisible=null;blurEnabled=null;RenderCamera();
        await CameraAction(async obs=>{
            BlurFilter.ItemsSource=null;
            if(CameraSource.SelectedItem is not CameraPlacement placement) return;
            cameraVisible=await obs.Visible(placement);
            BlurFilter.ItemsSource=await obs.Filters(placement.Source);
            BlurFilter.SelectedIndex=-1;
            CameraStatus.Text="Connected. Choose a configured background-blur filter, if available.";
        });
    }
    private async void FilterSelected(object sender,SelectionChangedEventArgs e)
    {
        if(cameraBusy || !IsLoaded) return;
        blurEnabled=null;RenderCamera();
        await CameraAction(async obs=>{
            if(CameraSource.SelectedItem is CameraPlacement placement && BlurFilter.SelectedItem is CameraFilter filter)
                blurEnabled=await obs.FilterEnabled(placement.Source,filter.Name);
            CameraStatus.Text="Camera controls ready.";
        });
    }
    private async void RefreshCamera(object sender,RoutedEventArgs e)
    {
        await CameraAction(async obs=>{
            cameraVisible=null;blurEnabled=null;
            if(CameraSource.SelectedItem is not CameraPlacement placement)
            {CameraStatus.Text="Load camera sources and select a placement first.";return;}
            cameraVisible=await obs.Visible(placement);
            if(BlurFilter.SelectedItem is CameraFilter filter)
                blurEnabled=await obs.FilterEnabled(placement.Source,filter.Name);
            CameraStatus.Text="Camera state refreshed.";
        });
    }
    private async void ToggleCamera(object sender,RoutedEventArgs e)
    {
        await CameraAction(async obs=>{
            if(CameraSource.SelectedItem is not CameraPlacement placement)return;
            // Re-read state to handle changes made directly in OBS.
            var current=await obs.Visible(placement);
            cameraVisible=await obs.SetVisible(placement,!current);
            CameraStatus.Text=cameraVisible==true?"Selected camera placement visible.":"Selected camera placement hidden. Audio is unchanged.";
        });
    }
    private async void ToggleBlur(object sender,RoutedEventArgs e)
    {
        await CameraAction(async obs=>{
            if(CameraSource.SelectedItem is not CameraPlacement placement || BlurFilter.SelectedItem is not CameraFilter filter)return;
            var current=await obs.FilterEnabled(placement.Source,filter.Name);
            blurEnabled=await obs.SetFilter(placement.Source,filter.Name,!current);
            CameraStatus.Text=blurEnabled==true?"Selected filter enabled. Verify portrait blur in OBS preview.":"Selected filter disabled.";
        });
    }
}

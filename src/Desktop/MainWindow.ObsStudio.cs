using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool studioBusy;
    private string? loadedAudioInput;
    private bool? audioMuted;
    private bool? replayActive;

    private void RenderStudio()
    {
        StudioControls.IsEnabled = !studioBusy;
        SwitchSceneButton.IsEnabled = !studioBusy && ProgramScene.SelectedItem is string;
        ReadAudioButton.IsEnabled = !studioBusy && AudioInput.SelectedItem is string;
        bool audioReady = !studioBusy && loadedAudioInput is not null && loadedAudioInput == AudioInput.SelectedItem as string && audioMuted.HasValue;
        AudioMuteButton.IsEnabled = audioReady;
        AudioVolumeSlider.IsEnabled = audioReady;
        ApplyAudioButton.IsEnabled = audioReady;
        ReplayStartButton.IsEnabled = !studioBusy && replayActive == false;
        ReplayStopButton.IsEnabled = !studioBusy && replayActive == true;
        ReplaySaveButton.IsEnabled = !studioBusy && replayActive == true;
        AudioMuteButton.Content = audioMuted switch { true => "Unmute", false => "Mute", _ => "Mute / unmute" };
    }

    private async Task StudioAction(Func<ObsCameraClient, Task> operation)
    {
        if (studioBusy) return;
        studioBusy=true; RenderStudio();
        try
        {
            if (!int.TryParse(ObsPort.Text, out var port) || port is < 1 or > 65535) throw new ArgumentException();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var obs=await ObsCameraClient.Connect(port,ObsPassword.Password,timeout.Token);
            await operation(obs);
        }
        catch
        {
            loadedAudioInput=null; audioMuted=null; ProgramPreview.Source=null;
            replayActive=null; ReplayStatus.Text="Replay state unknown; refresh.";
            StudioStatus.Text="OBS operation failed or state is unknown. Check the local WebSocket and refresh before changing controls.";
        }
        finally { studioBusy=false; RenderStudio(); }
    }

    private async void LoadStudio(object sender,RoutedEventArgs e)
    {
        await StudioAction(async obs =>
        {
            loadedAudioInput=null; audioMuted=null; ProgramPreview.Source=null;
            var state=await obs.ProgramScenes();
            var inputs=await obs.Inputs();
            ProgramScene.ItemsSource=state.Scenes; ProgramScene.SelectedItem=state.Current;
            AudioInput.ItemsSource=inputs; AudioInput.SelectedIndex=-1;
            StudioStatus.Text="Program: "+state.Current+". Select an audio-capable input to read its state.";
        });
    }

    private void StudioSelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender==AudioInput) { loadedAudioInput=null; audioMuted=null; }
        RenderStudio();
    }

    private async void SwitchProgram(object sender,RoutedEventArgs e)
    {
        if (ProgramScene.SelectedItem is not string scene) return;
        await StudioAction(async obs =>
        {
            ProgramPreview.Source=null;
            var current=await obs.SwitchProgramScene(scene);
            StudioStatus.Text="Program: "+current;
        });
    }

    private async void ReadAudio(object sender,RoutedEventArgs e)
    {
        if (AudioInput.SelectedItem is not string input) return;
        await StudioAction(async obs => await RefreshAudio(obs,input));
    }

    private async Task RefreshAudio(ObsCameraClient obs,string input)
    {
        var state=await obs.AudioState(input);
        loadedAudioInput=input; audioMuted=state.Muted;
        AudioVolumeSlider.Value=Math.Clamp(state.Volume,0,1)*100;
        StudioStatus.Text=$"Input: {input} · {(state.Muted?"muted":"unmuted")} · {state.Volume*100:F0}% level multiplier";
        if(state.Volume>1) StudioStatus.Text+=" (OBS gain above 100%; applying the slider will reduce it).";
    }

    private async void ToggleAudio(object sender,RoutedEventArgs e)
    {
        if (AudioInput.SelectedItem is not string input || loadedAudioInput!=input) return;
        await StudioAction(async obs =>
        {
            var state=await obs.AudioState(input);
            await obs.SetAudioMuted(input,!state.Muted);
            await RefreshAudio(obs,input);
        });
    }

    private async void ApplyAudio(object sender,RoutedEventArgs e)
    {
        if (AudioInput.SelectedItem is not string input || loadedAudioInput!=input) return;
        double level=AudioVolumeSlider.Value/100;
        await StudioAction(async obs =>
        {
            await obs.SetAudioVolume(input,level);
            await RefreshAudio(obs,input);
        });
    }

    private async Task RefreshReplay(ObsCameraClient obs)
    {
        replayActive=await obs.ReplayActive();
        ReplayStatus.Text=replayActive==true?"OBS replay buffer active.":"OBS replay buffer stopped.";
    }

    private async void ReadReplay(object sender,RoutedEventArgs e) =>
        await StudioAction(RefreshReplay);

    private async void StartReplay(object sender,RoutedEventArgs e) =>
        await StudioAction(async obs => { await obs.SetReplayActive(true); await RefreshReplay(obs); });

    private async void StopReplay(object sender,RoutedEventArgs e) =>
        await StudioAction(async obs => { await obs.SetReplayActive(false); await RefreshReplay(obs); });

    private async void SaveReplay(object sender,RoutedEventArgs e) =>
        await StudioAction(async obs =>
        {
            await obs.SaveReplay();
            ReplayStatus.Text="OBS accepted save request. Verify the clip in its configured replay directory.";
        });

    private async void ReadPerformance(object sender,RoutedEventArgs e) =>
        await StudioAction(async obs => { StudioStatus.Text=await obs.PerformanceSnapshot(); });

    private async void SnapshotProgram(object sender,RoutedEventArgs e)
    {
        await StudioAction(async obs =>
        {
            byte[] bytes=await obs.ProgramSnapshot();
            using var stream=new MemoryStream(bytes,false);
            var image=new BitmapImage();
            image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=480; image.StreamSource=stream; image.EndInit(); image.Freeze();
            ProgramPreview.Source=image;
            StudioStatus.Text="Program snapshot captured. This is not a live preview.";
        });
    }
}

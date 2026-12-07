using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool captureProbeBusy;
    private bool updatingAudioChoices;

    private void LoadCaptureDisplays()
    {
        var selected=CaptureDisplay.SelectedItem as DisplayCapture;
        var items=new List<object>{"All displays (entire desktop)"};
        try{items.AddRange(DisplayCapture.Enumerate());}catch{}
        CaptureDisplay.ItemsSource=items;
        CaptureDisplay.SelectedItem=selected!=null&&items.Contains(selected)?selected:items.OfType<DisplayCapture>().FirstOrDefault(x=>x.Primary);
        if(CaptureDisplay.SelectedItem==null)CaptureDisplay.SelectedIndex=0;
    }
    private void RefreshCaptureDisplays(object sender,RoutedEventArgs e)
    {
        if(session==null&&!captureProbeBusy&&!pairingBusy&&youtubeOperation==null)LoadCaptureDisplays();
    }

    private string EnginePath()
    {
        var configured=Ffmpeg.Text.Trim();
        if(configured.Length==0) configured="ffmpeg";
        if(configured=="ffmpeg" || configured=="ffmpeg.exe")
        {
            var bundled=Path.Combine(AppContext.BaseDirectory,"ffmpeg.exe");
            if(File.Exists(bundled)) return bundled;
            var nested=Path.Combine(AppContext.BaseDirectory,"ffmpeg","bin","ffmpeg.exe");
            if(File.Exists(nested)) return nested;
        }
        return configured;
    }

    private static async Task<(int Code,string Output)> ProbeEngine(string executable,IEnumerable<string> args,CancellationToken ct)
    {
        var info=new ProcessStartInfo(executable) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
        foreach(var arg in args) info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Cannot start capture engine.");
        using var cancel=ct.Register(()=> { try { if(!process.HasExited) process.Kill(true); } catch {} });
        var stdout=process.StandardOutput.ReadToEndAsync(ct);
        var stderr=process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode,(await stdout)+(await stderr));
    }

    private async Task<bool> CheckEncoderAsync()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            var version=await ProbeEngine(EnginePath(),new[]{"-version"},timeout.Token);
            if(version.Code!=0 || !version.Output.Contains("ffmpeg version",StringComparison.OrdinalIgnoreCase)) throw new IOException();
            var encoder=ComboText(Encoder);
            // Actually encode one synthetic frame, not merely enumerate compiled encoders.
            var test=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-nostdin","-loglevel","error","-f","lavfi","-i","color=c=black:s=320x240:r=30","-frames:v","1","-c:v",encoder,"-pix_fmt","yuv420p","-f","null","-"},timeout.Token);
            if(test.Code!=0)
            {
                EngineStatus.Text="Engine found, but "+encoder+" could not encode. Choose the encoder supported by your hardware or explicit CPU x264.";
                return false;
            }
            EngineStatus.Text="Engine available · "+encoder+" test encode passed.";
            return true;
        }
        catch
        {
            EngineStatus.Text="FFmpeg engine not available or timed out. Install a trusted Windows FFmpeg build or set its executable path.";
            return false;
        }
    }

    private async Task<string?> VerifyCaptureInputs(string audio,string mic,DisplayCapture? display,bool selectedApps,int fps)
    {
        async Task<string?> Probe(string label,IEnumerable<string> args)
        {
            try
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var result=await ProbeEngine(EnginePath(),args,timeout.Token);
                if(result.Code==0)return null;
                var details=result.Output.Split('\n').Select(StreamSys32.Studio.CaptureDiagnostics.Classify).Where(x=>x!=null).Distinct().Take(3);
                return label+" failed (exit "+result.Code+"). "+string.Join(" ",details);
            }
            catch{return label+" could not be opened or timed out. Check permissions and device availability.";}
        }
        if(!selectedApps)
        {
            var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error","-f","gdigrab","-framerate",fps.ToString()};
            if(display!=null)args.AddRange(display.Arguments());
            args.AddRange(new[]{"-i","desktop","-frames:v","1","-an","-f","null","-"});
            var error=await Probe("Selected desktop capture",args);if(error!=null)return error;
        }
        foreach(var source in new[]{(Label:"Game/system audio",Device:audio),(Label:"Microphone",Device:mic)})
        {
            if(string.IsNullOrWhiteSpace(source.Device))continue;
            var error=await Probe(source.Label,new[]{"-hide_banner","-nostdin","-loglevel","error","-f","dshow","-i","audio="+source.Device,"-t","0.35","-vn","-f","null","-"});
            if(error!=null)return error;
        }
        return null;
    }
    private async Task<string?> VerifyOutputFormats(bool horizontal,bool vertical,int fps,int bitrate)
    {
        // Test the actual orientation, rate control and number of concurrent encoder
        // sessions without opening a network destination or sending private media.
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error"};
            var formats=new List<string>();
            if(horizontal)formats.Add("1920x1080");
            if(vertical)formats.Add("1080x1920");
            foreach(var size in formats)args.AddRange(new[]{"-f","lavfi","-i",$"color=c=black:s={size}:r={fps}"});
            for(int i=0;i<formats.Count;i++)args.AddRange(new[]{"-map",$"{i}:v:0","-frames:v","2","-c:v",ComboText(Encoder),"-pix_fmt","yuv420p","-r",fps.ToString(),"-g",(fps*2).ToString(),"-b:v",$"{bitrate}k","-maxrate",$"{bitrate}k","-bufsize",$"{bitrate*2}k","-f","null","-"});
            var result=await ProbeEngine(EnginePath(),args,timeout.Token);
            if(result.Code==0)return null;
            var details=result.Output.Split('\n').Select(StreamSys32.Studio.CaptureDiagnostics.Classify).Where(x=>x!=null).Distinct().Take(3);
            return "Encoder failed for "+string.Join(" + ",formats)+" at "+fps+" fps (exit "+result.Code+"). "+string.Join(" ",details)+" Select a supported encoder or reduce output formats.";
        }
        catch{return "Encoder output-format test timed out or could not run. Check the capture engine.";}
    }
    private async void TestCaptureEngine(object sender,RoutedEventArgs e)
    {
        if(captureProbeBusy||pairingBusy||session is not null||youtubeOperation!=null) return;
        captureProbeBusy=true; Config.IsEnabled=false; StartButton.IsEnabled=false;
        EngineStatus.Text="Testing capture engine…";
        try { await CheckEncoderAsync(); }
        finally { captureProbeBusy=false; Config.IsEnabled=true; StartButton.IsEnabled=true; }
    }

    private async void DetectAudioDevices(object sender,RoutedEventArgs e)
    {
        if(captureProbeBusy||pairingBusy||session is not null||youtubeOperation!=null) return;
        captureProbeBusy=true; Config.IsEnabled=false; StartButton.IsEnabled=false;
        AudioDetectionStatus.Text="Searching for DirectShow audio inputs…";
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var result=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-list_devices","true","-f","dshow","-i","dummy"},timeout.Token);
            // FFmpeg device enumeration normally exits nonzero. Only read audio device lines.
            var devices=Regex.Matches(result.Output,"\"([^\"\\r\\n]{1,256})\"\\s*\\(audio\\)",RegexOptions.CultureInvariant)
                .Select(m=>m.Groups[1].Value).Distinct(StringComparer.Ordinal).Take(64).ToList();
            if(devices.Count==0 && result.Output.Contains("DirectShow audio devices",StringComparison.Ordinal))
            {
                bool audio=false;
                foreach(var line in result.Output.Split('\n'))
                {
                    if(line.Contains("DirectShow audio devices")) {audio=true;continue;}
                    if(line.Contains("DirectShow video devices")) audio=false;
                    if(!audio||line.Contains("Alternative name")) continue;
                    var match=Regex.Match(line,"\"([^\"\\r\\n]{1,256})\"");
                    if(match.Success&&!devices.Contains(match.Groups[1].Value)&&devices.Count<64) devices.Add(match.Groups[1].Value);
                }
            }
            var previous=AudioDevice.Text;
            updatingAudioChoices=true;
            try
            {
                var list=new List<string>{"No audio (silence)"};
                list.AddRange(devices);
                AudioChoices.ItemsSource=list;
                AudioChoices.SelectedIndex=previous.Length==0?0:list.IndexOf(previous);
                var mic=MicrophoneDevice.Text;
                var micList=new List<string>{"No microphone"};micList.AddRange(devices);
                MicrophoneChoices.ItemsSource=micList;MicrophoneChoices.SelectedIndex=mic.Length==0?0:micList.IndexOf(mic);
            }
            finally { updatingAudioChoices=false; }
            AudioDetectionStatus.Text=devices.Count==0?"No compatible audio devices detected. Check FFmpeg and Windows microphone permissions, or enter an exact name manually.":$"{devices.Count} audio input(s) found. Select one.";
        }
        catch { AudioDetectionStatus.Text="Audio detection failed. Check the capture engine and microphone permissions."; }
        finally { captureProbeBusy=false; Config.IsEnabled=true; StartButton.IsEnabled=true; }
    }

    private void MicrophoneChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(updatingAudioChoices||MicrophoneDevice==null||MicrophoneChoices.SelectedIndex<0)return;
        MicrophoneDevice.Text=MicrophoneChoices.SelectedIndex==0?"":MicrophoneChoices.SelectedItem as string??"";
    }
    private void MicrophoneDeviceChanged(object sender,TextChangedEventArgs e)
    {
        if(MicrophoneSetupStatus==null)return;
        MicrophoneSetupStatus.Text=MicrophoneDevice.Text.Length==0?"No separate microphone selected.":"Selected microphone · "+MicrophoneDevice.Text;
    }
    private void AudioChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(updatingAudioChoices||AudioDevice==null||AudioChoices.SelectedIndex<0) return;
        AudioDevice.Text=AudioChoices.SelectedIndex==0?"":AudioChoices.SelectedItem as string??"";
    }

    private void AudioDeviceChanged(object sender,TextChangedEventArgs e)
    {
        if(AudioChoices==null||AudioDetectionStatus==null||AudioDevice==null) return;
        if(!updatingAudioChoices)
        {
            updatingAudioChoices=true;
            try { AudioChoices.SelectedIndex=AudioDevice.Text.Length==0?(AudioChoices.Items.Count>0?0:-1):AudioChoices.Items.IndexOf(AudioDevice.Text); }
            finally { updatingAudioChoices=false; }
        }
        AudioDetectionStatus.Text=AudioDevice.Text.Length==0?"No audio selected · silence":"Selected audio input · "+AudioDevice.Text;
    }

    private void OpenYouTubeStudio(object sender,RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://studio.youtube.com/"){UseShellExecute=true}); }
        catch { MessageBox.Show(this,"Open studio.youtube.com in your browser.","YouTube Studio"); }
    }

    private void ShowFirstStreamGuide(object sender,RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "1. Network: choose a streaming route. For Phone relay, start the Android relay, select Wi-Fi and gaming Ethernet, then pair and test the connection.\n\n"+
            "2. Capture: choose your H.264 encoder, bitrate, FPS and audio device. Test the FFmpeg capture engine. Close private windows: the desktop is captured.\n\n"+
            "3. Destinations: create an unlisted stream in your platform dashboard, enter its server and key, and choose horizontal or vertical layout. Configure thumbnails in the platform dashboard.\n\n"+
            "4. Go Live / Record: confirm the configuration and start capture. Check Session activity and the platform's ingest preview, then publish the broadcast if required.\n\n"+
            "For a private local test, disable all destinations and select Recording. No other streaming application is required. Native break scenes and platform metadata editing are not implemented yet.",
            "Your first standalone stream",MessageBoxButton.OK,MessageBoxImage.Information);
    }
}

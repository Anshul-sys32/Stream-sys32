using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StreamSys32.Studio;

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

    private string EnginePath()=>resolvedEngine??EngineCandidates().FirstOrDefault()??"ffmpeg";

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

    private async Task<bool> CheckRawEngineAsync()
    {
        ResetEngineSelection();
        foreach(var binary in EngineCandidates())
        {
            try
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var probe=await ProbeEngine(binary,new[]{"-hide_banner","-nostdin","-loglevel","error","-f","lavfi","-i","color=s=320x240:r=30","-frames:v","1","-an","-vf","format=yuv420p","-c:v","rawvideo","-threads","1","-f","null","-"},timeout.Token);
                if(probe.Code!=0)continue;
                bool queue=await CaptureInputOptions.ProbeTcpAsync(binary,true,timeout.Token);
                if(!queue&&!await CaptureInputOptions.ProbeTcpAsync(binary,false,CancellationToken.None))continue;
                resolvedEngine=binary;resolvedEncoder="Android hardware H.264";resolvedInputQueue=queue;
                EngineStatus.Text="Raw capture engine ready; H.264 hardware encoding will be tested on the phone.";
                return true;
            }
            catch{}
        }
        EngineStatus.Text="No compatible FFmpeg raw capture engine found.";
        return false;
    }

    private async Task<bool> CheckEncoderAsync(bool horizontal=true,bool vertical=false,int fps=30,int bitrate=4500,bool videoControl=false,bool audioControl=false,int outputHeight=1080,IReadOnlyList<BitrateFeed>? rateGroups=null)
    {
        ResetEngineSelection();
        var binaries=EngineCandidates();
        if(binaries.Length==0){EngineStatus.Text="No trusted FFmpeg found. Install FFmpeg or a compatibility engine in this page.";return false;}
        var engines=new List<(string Path,string Version,bool InputQueue)>();
        var failures=new List<string>();
        foreach(var binary in binaries)
        {
            try
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var version=await ProbeEngine(binary,new[]{"-version"},timeout.Token);
                var banner=version.Output.Split('\n').FirstOrDefault(line=>line.StartsWith("ffmpeg version ",StringComparison.Ordinal));
                if(version.Code!=0||banner==null)continue;
                var name=string.Join(" ",banner.Split(' ',StringSplitOptions.RemoveEmptyEntries).Take(3));
                var filters=await ProbeEngine(binary,new[]{"-hide_banner","-filters"},timeout.Token);
                if(filters.Code!=0)continue;
                bool video=Regex.IsMatch(filters.Output,@"\bzmq\s+V->V"),audio=Regex.IsMatch(filters.Output,@"\bazmq\s+A->A");
                if(videoControl&&!video||audioControl&&!audio){failures.Add(name+": required live control filter missing.");continue;}
                bool queue=await CaptureInputOptions.ProbeTcpAsync(binary,true,CancellationToken.None);
                if(!queue&&!await CaptureInputOptions.ProbeTcpAsync(binary,false,CancellationToken.None))
                {failures.Add(name+": local raw-video input test failed.");continue;}
                engines.Add((binary,name,queue));
            }
            catch{}
        }
        string preference=ComboText(Encoder);
        bool experimental=ExperimentalGpuEngine.IsChecked==true;
        if(experimental&&preference is not ("auto" or "h264_nvenc"))
        {EngineStatus.Text="Experimental GPU-first requires Automatic or NVIDIA NVENC H.264.";return false;}
        foreach(var encoder in EncoderCompatibility.Candidates(preference).Where(e=>!experimental||e=="h264_nvenc"))
        foreach(var engine in engines)
        {
            try
            {
                SessionStatus.Text="Checking "+encoder+" compatibility…";
                EngineStatus.Text="Testing "+encoder+" with "+engine.Version+"…";
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var test=await ProbeEngine(engine.Path,new[]{"-hide_banner","-nostdin","-loglevel","error","-f","lavfi","-i","color=c=black:s=320x240:r=30","-frames:v","1","-c:v",encoder,"-pix_fmt",CaptureEncoding.PixelFormat(encoder),"-f","null","-"},timeout.Token);
                if(test.Code!=0)
                {
                    var reason=test.Output.Split('\n').Select(line=>CaptureDiagnostics.RedactDetail(line,new[]{engine.Path})).FirstOrDefault(line=>line.Length>0)??"encode test failed";
                    failures.Add(encoder+" / "+engine.Version+": "+(EncoderCompatibility.RequiresOlderNvenc(test.Output)?"driver NVENC API incompatible":reason));continue;
                }
                resolvedEngine=engine.Path;resolvedEncoder=encoder;resolvedInputQueue=engine.InputQueue;
                var error=await VerifyOutputFormats(horizontal,vertical,fps,bitrate,outputHeight,rateGroups,experimental);
                if(error!=null){failures.Add(encoder+" / "+engine.Version+": "+error.Split('\n')[0]);ResetEngineSelection();continue;}
                EngineStatus.Text="Selected "+encoder+" · "+engine.Version+" · full FLV test passed. "+(resolvedInputQueue?"Input queue supported.":"Using FFmpeg default input buffering.");
                return true;
            }
            catch{failures.Add(encoder+" / "+engine.Version+": test failed or timed out.");ResetEngineSelection();}
        }
        ResetEngineSelection();
        EngineStatus.Text="No compatible engine for the selected encoder and output. Install a compatibility build or choose Automatic.\n"+string.Join("\n",failures.Take(8));
        return false;
    }

    private async Task<string?> VerifyCaptureInputs(string audio,string mic,DisplayCapture? display,bool selectedApps,int fps,bool gpuDesktop=false)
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
        if(!selectedApps&&!gpuDesktop)
        {
            var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error"};
            args.AddRange(CaptureInputOptions.Queue(resolvedInputQueue,128));args.AddRange(new[]{"-f","gdigrab","-framerate",fps.ToString()});
            if(display!=null)args.AddRange(display.Arguments());
            args.AddRange(new[]{"-i","desktop","-frames:v","1","-an","-f","null","-"});
            var error=await Probe("Selected desktop capture",args);if(error!=null)return error;
        }
        foreach(var source in new[]{(Label:"Game/system audio",Device:audio),(Label:"Microphone",Device:mic)})
        {
            if(string.IsNullOrWhiteSpace(source.Device))continue;
            var error=await Probe(source.Label,new[]{"-hide_banner","-nostdin","-loglevel","error"}.Concat(CaptureInputOptions.Queue(resolvedInputQueue,source.Label=="Microphone"?32:128)).Concat(new[]{"-f","dshow","-i","audio="+source.Device,"-t","0.35","-vn","-f","null","-"}));
            if(error!=null)return error;
        }
        return null;
    }
    private async Task<string?> VerifyOutputFormats(bool horizontal,bool vertical,int fps,int bitrate,int outputHeight=1080,IReadOnlyList<BitrateFeed>? rateGroups=null,bool experimental=false)
    {
        // Exercise exactly the same scale/format/encoder/audio/mux options as live capture.
        // Synthetic BGR video and silence only, all output in a temporary local directory.
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var directory=Path.Combine(Path.GetTempPath(),"ss32-output-probe-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error","-f","lavfi","-i",$"testsrc=size=1280x720:rate={fps},format=bgr0","-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000"};
            var groups=rateGroups??(horizontal?new[]{new BitrateFeed(false,bitrate)}:Array.Empty<BitrateFeed>()).Concat(vertical?new[]{new BitrateFeed(true,bitrate)}:Array.Empty<BitrateFeed>()).ToArray();
            var formats=groups.Select(g=>GpuVideoPipeline.Size(g.Vertical,outputHeight)).ToList();
            if(experimental)args.AddRange(new[]{"-filter_complex_threads","2","-filter_complex",ExperimentalCapture.SharedVideoGraph(groups,VideoPipeline.Compatible,outputHeight,ActualEncoder())});
            for(int i=0;i<formats.Count;i++)
            {
                args.AddRange(new[]{"-map",experimental?$"[enc{i}]":"0:v:0","-map","1:a:0"});
                if(!experimental)args.AddRange(new[]{"-vf",CaptureEncoding.Scale(formats[i].W,formats[i].H,ActualEncoder())});
                args.AddRange(new[]{"-t","0.5"});
                args.AddRange(CaptureEncoding.Output(ActualEncoder(),fps,groups[i].Kbps,experimental:experimental));
                args.Add(Path.Combine(directory,$"probe{i}.flv"));
            }
            var result=await ProbeEngine(EnginePath(),args,timeout.Token);
            if(result.Code==0&&Enumerable.Range(0,formats.Count).All(i=>new FileInfo(Path.Combine(directory,$"probe{i}.flv")).Length>100))return null;
            var details=result.Output.Split('\n').Select(line=>CaptureDiagnostics.RedactDetail(line,new[]{directory,EnginePath()})).Where(line=>line.Length>0).Distinct().Take(8);
            return "Encoder / FLV test failed for "+string.Join(" + ",formats.Select(f=>$"{f.W}x{f.H}"))+" at "+fps+" fps (exit "+result.Code+").\n"+string.Join("\n",details)+"\nSelect a supported encoder or reduce output formats.";
        }
        catch{return "Encoder / FLV output test timed out or could not run. Check the capture engine.";}
        finally{try{Directory.Delete(directory,true);}catch{}}
    }
    private async Task<VideoPipeline> SelectVideoPipeline(bool selectedApps,DisplayCapture? display,bool horizontal,bool vertical,bool scenes,int fps,int bitrate,int height,bool gpuApp=false,bool experimental=false)
    {
        if(PreferGpuPipeline.IsChecked!=true||scenes||!horizontal||vertical||!GpuVideoPipeline.HardwareEncoder(ActualEncoder()))return VideoPipeline.Compatible;
        var monitors=DisplayCapture.Enumerate();
        var monitor=display??(monitors.Count==1?monitors[0]:null);
        var size=GpuVideoPipeline.Size(false,height);
        int sw=selectedApps?(gpuApp?size.W:AppWindowCapture.Width):monitor?.Width??0,sh=selectedApps?(gpuApp?size.H:AppWindowCapture.Height):monitor?.Height??0;
        bool desktop=GpuVideoPipeline.DesktopEligible(selectedApps,scenes,horizontal,vertical,monitors.Count,sw,sh,height);
        bool scale=GpuVideoPipeline.SameAspect(sw,sh,size.W,size.H)&& (sw!=size.W||sh!=size.H);
        var candidates=GpuVideoPipeline.Candidates(ActualEncoder(),desktop,scale,sw==size.W&&sh==size.H);
        if(experimental&&selectedApps&&gpuApp&&ActualEncoder()=="h264_nvenc"&&sw==size.W&&sh==size.H)
            candidates=new[]{VideoPipeline.NvencRgb}.Concat(candidates).ToArray();
        foreach(var candidate in candidates)
        {
            if(candidate==VideoPipeline.Compatible)break;
            // Probe exactly the chosen filter/encoder/mux path. Desktop
            // duplication is only attempted for a verified single monitor;
            // selected-app probes are synthetic and never open the desktop.
            string path=Path.Combine(Path.GetTempPath(),"ss32-gpu-"+Guid.NewGuid().ToString("N")+".flv");
            try
            {
                SessionStatus.Text="Testing "+GpuVideoPipeline.Label(candidate)+"…";
                var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error"};
                args.AddRange(GpuVideoPipeline.Init(candidate));
                args.AddRange(new[]{"-f","lavfi","-i",GpuVideoPipeline.Desktop(candidate)?GpuVideoPipeline.DesktopSource(fps):$"testsrc=size={sw}x{sh}:rate={fps},format=bgr0","-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000","-map","0:v:0","-map","1:a:0"});
                var filter=GpuVideoPipeline.Filter(candidate,size.W,size.H,ActualEncoder());
                if(filter.Length>0)args.AddRange(new[]{"-vf",filter});
                args.AddRange(new[]{"-t","0.5"});
                args.AddRange(CaptureEncoding.Output(ActualEncoder(),fps,bitrate,GpuVideoPipeline.HardwareFrames(candidate),experimental,candidate==VideoPipeline.NvencRgb));args.Add(path);
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var test=await ProbeEngine(EnginePath(),args,timeout.Token);
                if(test.Code==0&&File.Exists(path)&&new FileInfo(path).Length>100)
                {
                    // Verify actual decoded dimensions using FFmpeg's input
                    // stream description; reject unexpected monitor geometry.
                    using var inspectTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    var inspect=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-i",path,"-map","0:v:0","-frames:v","1","-f","null","-"},inspectTimeout.Token);
                    if(inspect.Code==0&&Regex.IsMatch(inspect.Output,$@"Video: h264[^\r\n]*\b{size.W}x{size.H}\b")&&(candidate!=VideoPipeline.NvencRgb||Regex.IsMatch(inspect.Output,@"Video: h264[^\r\n]*\byuv420p\b")))
                        return candidate;
                }
            }
            catch{}
            finally{try{File.Delete(path);}catch{}}
        }
        return VideoPipeline.Compatible;
    }
    private async Task<string?> VerifyExperimentalPipeline(VideoPipeline pipeline,IReadOnlyList<BitrateFeed> groups,int fps,int height,int sourceWidth,int sourceHeight)
    {
        // Probe the selected graph with ALL concurrent encoder groups. Never broaden app capture.
        if(pipeline==VideoPipeline.Compatible)return await VerifyOutputFormats(groups.Any(g=>!g.Vertical),groups.Any(g=>g.Vertical),fps,groups[0].Kbps,height,groups,true);
        string directory=Path.Combine(Path.GetTempPath(),"ss32-gpu-groups-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error"};
            args.AddRange(GpuVideoPipeline.Init(pipeline));
            args.AddRange(new[]{"-f","lavfi","-i",GpuVideoPipeline.Desktop(pipeline)?GpuVideoPipeline.DesktopSource(fps):$"testsrc=size={sourceWidth}x{sourceHeight}:rate={fps},format=bgr0","-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000","-filter_complex_threads","2","-filter_complex",ExperimentalCapture.SharedVideoGraph(groups,pipeline,height,ActualEncoder())});
            for(int i=0;i<groups.Count;i++)
            {
                args.AddRange(new[]{"-map",$"[enc{i}]","-map","1:a:0","-t","0.5"});
                args.AddRange(CaptureEncoding.Output(ActualEncoder(),fps,groups[i].Kbps,GpuVideoPipeline.HardwareFrames(pipeline),true,pipeline==VideoPipeline.NvencRgb));
                args.Add(Path.Combine(directory,$"probe{i}.flv"));
            }
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var probe=await ProbeEngine(EnginePath(),args,timeout.Token);
            if(probe.Code!=0||Enumerable.Range(0,groups.Count).Any(i=>!File.Exists(Path.Combine(directory,$"probe{i}.flv"))||new FileInfo(Path.Combine(directory,$"probe{i}.flv")).Length<=100))return "Experimental grouped GPU output failed. Reduce encoder groups or disable the experimental engine.";
            return null;
        }
        catch{return "Experimental grouped GPU output test failed or timed out.";}
        finally{try{Directory.Delete(directory,true);}catch{}}
    }
    private void UseCompetitiveProfile(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy)return;
        Encoder.SelectedIndex=0;OutputResolution.SelectedIndex=1;FpsValue.Text="30";PreferGpuPipeline.IsChecked=true;UseGpuAppCapture.IsChecked=true;
        EngineStatus.Text="Competitive profile: 720p30, automatic hardware encoder, GPU pipeline preferred. Existing scenes, bitrate and routes retained.";
    }
    private int SelectedOutputHeight=>OutputResolution?.SelectedIndex==1?720:1080;
    private async void TestCaptureEngine(object sender,RoutedEventArgs e)
    {
        if(captureProbeBusy||pairingBusy||session is not null||youtubeOperation!=null) return;
        captureProbeBusy=true; Config.IsEnabled=false; StartButton.IsEnabled=false;
        EngineStatus.Text="Testing capture engine…";
        try { await CheckEncoderAsync(true,false,ReadOutputFps(),int.TryParse(Bitrate.Text,out int bitrate)&&bitrate is >=500 and <=25000?bitrate:4500,EnableBreak.IsChecked==true||EnableEnding.IsChecked==true||EnableCamera.IsChecked==true,MicrophoneDevice.Text.Trim().Length>0||UseSelectedAppAudio||(!appCaptureSelected&&AudioDevice.Text.Trim().Length>0),SelectedOutputHeight); }
        catch(ArgumentException ex){EngineStatus.Text=ex.Message;}
        finally { captureProbeBusy=false; Config.IsEnabled=true; StartButton.IsEnabled=true; SessionStatus.Text="Idle"; }
    }

    private async void DetectAudioDevices(object sender,RoutedEventArgs e)
    {
        if(captureProbeBusy||pairingBusy||session is not null||youtubeOperation!=null) return;
        captureProbeBusy=true; Config.IsEnabled=false; StartButton.IsEnabled=false;
        bool wasapi=EnableNativeWasapi.IsChecked==true;
        AudioDetectionStatus.Text=wasapi?"Searching active WASAPI capture endpoints…":"Searching for DirectShow audio inputs…";
        try
        {
            List<string> devices;
            if(wasapi)devices=(await Task.Run(NativeWasapiInput.ListCaptureSelections)).ToList();
            else
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var result=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-list_devices","true","-f","dshow","-i","dummy"},timeout.Token);
                // FFmpeg device enumeration normally exits nonzero. Only read audio device lines.
                devices=Regex.Matches(result.Output,"\"([^\"\\r\\n]{1,256})\"\\s*\\(audio\\)",RegexOptions.CultureInvariant)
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
            AudioDetectionStatus.Text=devices.Count==0?(wasapi?"No active WASAPI capture endpoints. Check Windows Sound input and microphone access.":"No compatible DirectShow audio inputs. Check FFmpeg and Windows microphone permissions."):$"{devices.Count} {(wasapi?"WASAPI":"DirectShow")} input(s) found. Select one; duplicate WASAPI names are listed by endpoint ID.";
        }
        catch { AudioDetectionStatus.Text=wasapi?"WASAPI enumeration failed. Check Windows audio service and microphone access.":"Audio detection failed. Check the capture engine and microphone permissions."; }
        finally { captureProbeBusy=false; Config.IsEnabled=true; StartButton.IsEnabled=true; }
    }

    private void MicrophoneChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(updatingAudioChoices||MicrophoneDevice==null||MicrophoneChoices.SelectedIndex<0)return;
        MicrophoneDevice.Text=MicrophoneChoices.SelectedIndex==0?"":MicrophoneChoices.SelectedItem as string??"";
        if(PlaybackChoices!=null&&PlaybackChoices.Items.Count==0)LoadPlaybackOutputs();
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

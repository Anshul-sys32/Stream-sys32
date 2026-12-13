using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private sealed record PlaybackEndpoint(string Id,string Name)
    {
        public override string ToString()=>Name;
    }
    private void RefreshPlaybackOutputs(object sender,RoutedEventArgs e)=>LoadPlaybackOutputs();
    private void LoadPlaybackOutputs()
    {
        if(PlaybackChoices==null||PlaybackStatus==null||session!=null)return;
        try
        {
            string? previous=(PlaybackChoices.SelectedItem as PlaybackEndpoint)?.Id;
            using var enumerator=new MMDeviceEnumerator();
            var outputs=new List<PlaybackEndpoint>();
            foreach(var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))
            {
                using(device)outputs.Add(new(device.ID,device.FriendlyName));
            }
            PlaybackChoices.ItemsSource=outputs;
            PlaybackChoices.SelectedItem=outputs.FirstOrDefault(d=>d.Id==previous);
            PlaybackStatus.Text=outputs.Count==0?"No active Windows playback devices. Connect headphones or speakers and refresh.":$"{outputs.Count} active playback devices. Select the exact output for a local microphone test.";
        }
        catch{PlaybackChoices.ItemsSource=null;PlaybackStatus.Text="Could not enumerate Windows audio outputs.";}
    }

    private Process OpenLocalTest(string device,bool audio)
    {
        if(string.IsNullOrWhiteSpace(device)||device.Length>256||device.Any(char.IsControl))throw new ArgumentException("Select a valid device.");
        var info=new ProcessStartInfo(EnginePath()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in new[]{"-hide_banner","-nostdin","-loglevel","error","-f","dshow","-i",(audio?"audio=":"video=")+device})info.ArgumentList.Add(a);
        var output=audio?new[]{"-vn","-ac","2","-ar","48000","-c:a","pcm_s16le","-f","s16le","pipe:1"}:
            new[]{"-an","-vf","fps=15,scale=480:270:force_original_aspect_ratio=decrease:force_divisible_by=2,pad=480:270:(ow-iw)/2:(oh-ih)/2","-pix_fmt","bgr24","-threads","1","-f","rawvideo","pipe:1"};
        foreach(var a in output)info.ArgumentList.Add(a);
        var process=Process.Start(info)??throw new IOException("Could not start local hardware test.");
        // Drain raw device diagnostics without exposing device paths or other private data.
        process.ErrorDataReceived+=(_,_)=>{};process.BeginErrorReadLine();
        return process;
    }
    private static void EndLocalTest(Process process){try{if(!process.HasExited)process.Kill(true);}catch{}}
    private void ShowHardwareTest(string title,string hint,FrameworkElement content,Func<CancellationToken,Task> run,TextBlock result,string? failureMessage=null)
    {
        if(captureProbeBusy||pairingBusy||youtubeOperation!=null||session!=null)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var dialog=new Window{Owner=this,Title=title,Width=580,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
        dialog.SetResourceReference(Control.BackgroundProperty,"CanvasBrush");
        dialog.SetResourceReference(Control.ForegroundProperty,"InkBrush");
        var stack=new StackPanel{Margin=new Thickness(22)};
        stack.Children.Add(new TextBlock{Text=title,FontSize=24,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8)});
        stack.Children.Add(new TextBlock{Text=hint,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)});
        stack.Children.Add(content);
        var status=new TextBlock{Text="Opening selected device…",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,8)};stack.Children.Add(status);
        var button=new Button{Content="Stop test",HorizontalAlignment=HorizontalAlignment.Right,Padding=new Thickness(18,8,18,8)};stack.Children.Add(button);
        dialog.Content=stack;
        bool done=false;string outcome="Test stopped.";
        button.Click+=(_,_)=>{status.Text="Stopping…";button.IsEnabled=false;stop.Cancel();};
        dialog.Closing+=(_,e)=>{if(!done){e.Cancel=true;stop.Cancel();status.Text="Stopping…";}};
        dialog.Loaded+=async (_,_)=>{
            try{status.Text="Local only · automatically stops after 30 seconds.";await run(stop.Token);outcome="Test finished.";}
            catch(OperationCanceledException) when(stop.IsCancellationRequested){outcome="Test stopped; device released.";}
            catch when(stop.IsCancellationRequested){outcome="Test stopped; device released.";}
            catch{outcome=failureMessage??"Test failed. Check the selected device, FFmpeg and Windows permissions.";}
            finally{done=true;dialog.Close();}
        };
        try{dialog.ShowDialog();}
        finally{stop.Cancel();result.Text=outcome;captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=youtubeOperation==null;RefreshWorkflow();}
    }

    private void TestWebcam(object sender,RoutedEventArgs e)
    {
        string device=CameraDevice.Text.Trim();
        if(device==PhoneCameraClient.DeviceName){TestPhoneWebcam();return;}
        if(device.Length==0){CameraStatus.Text="Detect and select a camera first.";return;}
        var preview=new WriteableBitmap(480,270,96,96,PixelFormats.Bgr24,null);
        var image=new Image{Source=preview,Width=480,Height=270,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center};
        ShowHardwareTest("Webcam test","Live local preview of the raw webcam. Background effects are not applied during this hardware test. No recording or upload.",image,async ct=>{
            using var process=OpenLocalTest(device,false);
            using var kill=ct.Register(()=>EndLocalTest(process));
            var frame=new byte[480*270*3];
            try
            {
                while(!ct.IsCancellationRequested)
                {
                    await process.StandardOutput.BaseStream.ReadExactlyAsync(frame,ct);
                    preview.WritePixels(new Int32Rect(0,0,480,270),frame,480*3,0);
                }
            }
            catch(IOException) when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
            finally{EndLocalTest(process);try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}}
        },CameraStatus);
    }

    private void TestMicrophoneLoopback(object sender,RoutedEventArgs e)
    {
        string device=MicrophoneDevice.Text.Trim();
        if(device.Length==0){PlaybackStatus.Text="Select a microphone first.";return;}
        if(PlaybackChoices.SelectedItem is not PlaybackEndpoint endpoint){PlaybackStatus.Text="Select a playback device explicitly. No default output will be used.";return;}
        if(MessageBox.Show(this,"Use headphones and keep the output volume low to avoid acoustic feedback. Your microphone will be played locally on "+endpoint.Name+" only. Start the test?","Microphone loopback",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        bool wasapi=EnableNativeWasapi.IsChecked==true;
        var meter=new ProgressBar{Minimum=0,Maximum=100,Height=10,Margin=new Thickness(0,8,0,0)};
        ShowHardwareTest("Microphone loopback","Speak normally. Audio plays on the chosen output only, at reduced gain. The meter shows the raw microphone signal. No stream or recording.",meter,async ct=>{
            using var enumerator=new MMDeviceEnumerator();
            using var output=enumerator.GetDevice(endpoint.Id);
            if(output.State!=DeviceState.Active||output.DataFlow!=DataFlow.Render)throw new IOException("Selected playback device unavailable.");
            using var playback=new WasapiOut(output,AudioClientShareMode.Shared,false,80);
            var buffer=new BufferedWaveProvider(new WaveFormat(48000,16,2)){BufferDuration=TimeSpan.FromMilliseconds(250),DiscardOnBufferOverflow=true,ReadFully=true};
            using var failed=new CancellationTokenSource();
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,failed.Token);
            playback.PlaybackStopped+=(_,_)=>{try{failed.Cancel();}catch{}};
            void Consume(byte[] pcm)
            {
                if(linked.IsCancellationRequested)return;
                int peak=0;
                for(int i=0;i<pcm.Length;i+=2)
                {
                    short sample=(short)(pcm[i]|pcm[i+1]<<8);
                    peak=Math.Max(peak,Math.Abs((int)sample));
                    short quiet=(short)(sample/4);
                    pcm[i]=(byte)quiet;pcm[i+1]=(byte)(quiet>>8);
                }
                buffer.AddSamples(pcm,0,pcm.Length);
                Dispatcher.Invoke(()=>{if(!linked.IsCancellationRequested)meter.Value=100.0*peak/32768;});
            }
            try
            {
                playback.Init(buffer);playback.Play();
                if(wasapi)
                {
                    await Task.Run(()=>NativeWasapiInput.Capture(NativeWasapiInput.ResolveCaptureEndpoint(device),Consume,linked.Token),linked.Token);
                }
                else
                {
                    using var process=OpenLocalTest(device,true);
                    using var kill=linked.Token.Register(()=>EndLocalTest(process));
                    byte[] pcm=new byte[3840];
                    try{while(!linked.IsCancellationRequested){await process.StandardOutput.BaseStream.ReadExactlyAsync(pcm,linked.Token);Consume(pcm);}}
                    catch(IOException) when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
                    finally{EndLocalTest(process);try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}}
                }
                if(failed.IsCancellationRequested&&!ct.IsCancellationRequested)throw new IOException("Playback endpoint disconnected.");
            }
            finally{try{playback.Stop();}catch{}}

        },PlaybackStatus,wasapi?"WASAPI microphone test failed. Check the selected active Windows input, microphone permissions and playback endpoint.":null);
    }
}

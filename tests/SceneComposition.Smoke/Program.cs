using System.Diagnostics;
using StreamSys32.Studio;

static async Task Run(params string[] args)
{
    var info=new ProcessStartInfo("ffmpeg"){UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true};
    foreach(var a in args)info.ArgumentList.Add(a);
    using var p=Process.Start(info)??throw new Exception("FFmpeg unavailable.");
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    using var kill=timeout.Token.Register(()=>{try{p.Kill(true);}catch{}});
    var err=p.StandardError.ReadToEndAsync(timeout.Token);var stdout=p.StandardOutput.ReadToEndAsync(timeout.Token);
    await p.WaitForExitAsync(timeout.Token);await stdout;
    if(p.ExitCode!=0)throw new Exception(await err);
}
static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
string dir=Path.Combine(Path.GetTempPath(),"ss32-layout-test-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    var rawVideo=Path.Combine(dir,"phone-test.i420");
    var rawAudio=Path.Combine(dir,"phone-test.pcm");
    var rawMixer=MicrophoneMix.BuildMixer(2,0,false,true,1);
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=red:s=1280x720:r=30:d=0.2",
        "-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=0.2",
        "-f","lavfi","-i","sine=frequency=880:sample_rate=48000:duration=0.2",
        "-filter_complex",rawMixer,"-map","0:v:0","-an","-r","30","-pix_fmt","yuv420p","-c:v","rawvideo","-threads","1","-f","rawvideo",rawVideo,
        "-map","[aout0]","-vn","-ac","2","-ar","48000","-c:a","pcm_s16le","-f","s16le",rawAudio);
    Check(new FileInfo(rawVideo).Length==1280L*720*3/2*6,"Phone raw I420 framing.");
    var pcm=File.ReadAllBytes(rawAudio);
    Check(pcm.Length>=30000&&pcm.Length%4==0&&pcm.Any(b=>b!=0),"Phone mixed stereo PCM framing and signal.");
    string image=Path.Combine(dir,"asset.png"),gif=Path.Combine(dir,"asset.gif");
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=blue:s=160x100:r=1","-frames:v","1","-threads","1",image);
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc2=s=160x100:r=5","-t","1","-threads","1",gif);
    var defaults=SceneLayouts.Default();
    var h=defaults.Horizontal with {Layers=new LayoutLayer[]{
        new(LayoutSource.Image,"Behind screen",40,200,320,200,new(),image),
        defaults.Horizontal.Layers[0] with {X=100,Y=100,Width=1000,Height=600,Crop=new(10,10,10,10)},
        defaults.Horizontal.Layers[1] with {X=1200,Y=700,Width=480,Height=270,Visible=true},
        new(LayoutSource.Image,"Image",1400,100,200,200,new(),image)
    }};
    var v=defaults.Vertical with {Layers=new LayoutLayer[]{
        defaults.Vertical.Layers[0] with {X=40,Y=400,Width=1000,Height=600},
        defaults.Vertical.Layers[1] with {X=660,Y=1200,Width=360,Height=202,Visible=true},
        new(LayoutSource.Gif,"GIF",100,100,320,200,new(),gif)
    }};
    string graph=SceneComposition.Build(new[]{new LayoutFeed(h,new Dictionary<int,int>{{0,2},{3,3}}),new LayoutFeed(v,new Dictionary<int,int>{{2,4}})},1);
    string outputH=Path.Combine(dir,"h.rgb"),outputV=Path.Combine(dir,"v.rgb");
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=red:s=640x360:r=5,drawbox=x=0:y=0:w=64:h=ih:color=yellow:t=fill","-f","lavfi","-i","color=lime:s=640x360:r=5",
        "-f","image2","-pattern_type","none","-i",image,"-f","image2","-pattern_type","none","-i",image,"-stream_loop","-1","-ignore_loop","1","-f","gif","-i",gif,
        "-filter_complex_threads","2","-filter_complex",graph,"-map","[out0]","-frames:v","7","-r","5","-pix_fmt","rgb24","-threads","1","-f","rawvideo",outputH,
        "-map","[out1]","-frames:v","7","-r","5","-pix_fmt","rgb24","-threads","1","-f","rawvideo",outputV);
    byte[] horizontal=File.ReadAllBytes(outputH),vertical=File.ReadAllBytes(outputV);
    Check(horizontal.Length==1920*1080*3*7&&vertical.Length==1080*1920*3*7,"Canvas dimensions or frame counts changed.");
    (int R,int G,int B) Pixel(byte[] bytes,int w,int x,int y,int frame=0,int height=1080)
    {int offset=(frame*w*height+y*w+x)*3;return(bytes[offset],bytes[offset+1],bytes[offset+2]);}
    var black=Pixel(horizontal,1920,20,20);Check(black.R<20&&black.G<20&&black.B<20,"Background is not independent black.");
    var screen=Pixel(horizontal,1920,600,400);Check(screen.R>170&&screen.G<70&&screen.B<70,"Positioned screen missing.");
    var cropped=Pixel(horizontal,1920,106,400);Check(cropped.R>170&&cropped.G<70,"Source crop did not remove colored edge.");
    var behind=Pixel(horizontal,1920,60,300);Check(behind.B>170&&behind.R<70,"Media behind screen missing.");
    var overlap=Pixel(horizontal,1920,200,300);Check(overlap.R>170&&overlap.B<70,"Screen did not cover lower layer.");
    var camera=Pixel(horizontal,1920,1400,800);Check(camera.G>170&&camera.R<70&&camera.B<70,"Positioned camera missing.");
    var asset=Pixel(horizontal,1920,1500,200);Check(asset.B>170&&asset.R<70,"Image overlay missing.");
    var verticalScreen=Pixel(vertical,1080,500,700,0,1920);Check(verticalScreen.R>170&&verticalScreen.G<70,"Portrait layout independently positioned.");
    bool changed=false;
    for(int y=110;y<290&&!changed;y+=10)for(int x=110;x<410&&!changed;x+=10)
        changed=Pixel(vertical,1080,x,y,0,1920)!=Pixel(vertical,1080,x,y,2,1920);
    Check(changed,"GIF overlay did not animate.");
    bool loopChanged=false;
    for(int y=110;y<290&&!loopChanged;y+=10)for(int x=110;x<410&&!loopChanged;x+=10)
        loopChanged=Pixel(vertical,1080,x,y,5,1920)!=Pixel(vertical,1080,x,y,6,1920);
    Check(loopChanged,"GIF did not continue animating beyond first loop.");
    // The privacy slate is supplied as screen input zero. The camera remains an
    // independent input and must be identical whether the screen is visible or masked.
    var privacyLayout=defaults.Horizontal with {Layers=new LayoutLayer[]{defaults.Horizontal.Layers[0],defaults.Horizontal.Layers[1] with {X=1200,Y=700,Width=480,Height=270,Visible=true}}};
    string privacyGraph=SceneComposition.Build(new[]{new LayoutFeed(privacyLayout,new Dictionary<int,int>())},1);
    string privacyOutput=Path.Combine(dir,"privacy.rgb"),normalOutput=Path.Combine(dir,"normal.rgb");
    foreach(var sample in new[]{(Color:"0x14252D",File:privacyOutput),(Color:"red",File:normalOutput)})
        await Run("-hide_banner","-loglevel","error","-f","lavfi","-i",$"color={sample.Color}:s=640x360:r=5","-f","lavfi","-i","testsrc2=s=640x360:r=5",
            "-filter_complex_threads","2","-filter_complex",privacyGraph,"-map","[out0]","-frames:v","1","-pix_fmt","rgb24","-threads","1","-f","rawvideo",sample.File);
    var masked=File.ReadAllBytes(privacyOutput);var normal=File.ReadAllBytes(normalOutput);
    Check(Pixel(masked,1920,600,400)!=Pixel(normal,1920,600,400),"Privacy input did not replace shared app pixels.");
    for(int y=704;y<966;y+=13)for(int x=1204;x<1676;x+=13)
        Check(Pixel(masked,1920,x,y)==Pixel(normal,1920,x,y),"Privacy mask altered independent camera layer.");
    Console.WriteLine("App privacy and camera layer independence passed.");
    // Run the actual grouped composition + shared audio graph through FFmpeg.
    // Two rates reuse the landscape composition; portrait remains independent.
    var groupedRates=BitrateGroups.Plan(new[]{new BitrateFeed(false,1200),new BitrateFeed(false,600),new BitrateFeed(true,600)});
    string groupedGraph=SceneComposition.Build(new[]{new LayoutFeed(defaults.Horizontal,new Dictionary<int,int>()),new LayoutFeed(defaults.Vertical,new Dictionary<int,int>())},defaultFit:true,outputHeight:720)
        +";"+BitrateGroups.SplitComposed(groupedRates)+";"+MicrophoneMix.BuildMixer(-1,0,false,true,groupedRates.Length);
    var groupedArgs=new List<string>{"-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc2=s=640x360:r=10","-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-filter_complex_threads","2","-filter_complex",groupedGraph};
    for(int i=0;i<groupedRates.Length;i++)
    {
        groupedArgs.AddRange(new[]{"-map",$"[enc{i}]","-map",$"[aout{i}]","-t","0.5","-threads","2"});
        groupedArgs.AddRange(CaptureEncoding.Output("libx264",10,groupedRates[i].Kbps));
        groupedArgs.Add(Path.Combine(dir,$"group-{i}.flv"));
    }
    await Run(groupedArgs.ToArray());
    for(int i=0;i<groupedRates.Length;i++)
        Check(new FileInfo(Path.Combine(dir,$"group-{i}.flv")).Length>100,"Every distinct bitrate group must produce media.");
    Console.WriteLine("Independent grouped video/audio encoding passed.");
    // Exercise the same no-scene shared graph on CI without requiring NVIDIA.
    var sharedGraph=ExperimentalCapture.SharedVideoGraph(groupedRates,VideoPipeline.Compatible,720,"libx264");
    var sharedArgs=new List<string>{"-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc2=s=640x360:r=10","-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000","-filter_complex_threads","2","-filter_complex",sharedGraph};
    for(int i=0;i<groupedRates.Length;i++)
    {
        sharedArgs.AddRange(new[]{"-map",$"[enc{i}]","-map","1:a:0","-t","0.5","-threads","2"});
        sharedArgs.AddRange(CaptureEncoding.Output("libx264",10,groupedRates[i].Kbps));
        sharedArgs.Add(Path.Combine(dir,$"shared-{i}.flv"));
    }
    await Run(sharedArgs.ToArray());
    for(int i=0;i<groupedRates.Length;i++)
        Check(new FileInfo(Path.Combine(dir,$"shared-{i}.flv")).Length>100,"Every shared resize output must produce media.");
    Console.WriteLine("Experimental shared resize graph passed with software test encoder.");
    // Real FFmpeg graph: mute the mic tone while preserving the separate input.
    async Task<double> MicRms(bool muted,bool other,int feeds,int micGain=0,int gameGain=0)
    {
        var file=Path.Combine(dir,$"mic-{muted}-{other}-{feeds}-{micGain}-{gameGain}.pcm");
        var graph=MicrophoneMix.BuildMixer(2,0,muted,other,feeds,gameGain,micGain);
        var args=new List<string>{"-hide_banner","-loglevel","error","-f","lavfi","-i","color=black:s=16x16:r=5","-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-f","lavfi","-i","sine=frequency=880:sample_rate=48000","-filter_complex",graph,"-map","[aout0]","-t","0.25","-f","s16le",file};
        if(feeds==2)args.AddRange(new[]{"-map","[aout1]","-t","0.25","-f","null","-"});
        await Run(args.ToArray());
        var pcm=File.ReadAllBytes(file);double sum=0;for(int n=0;n<pcm.Length;n+=2){double sample=BitConverter.ToInt16(pcm,n);sum+=sample*sample;}
        return Math.Sqrt(sum/(pcm.Length/2));
    }
    Check(await MicRms(true,false,1)==0,"Muted microphone leaked audio.");
    Check(await MicRms(false,false,1)>100,"Enabled microphone is silent.");
    Check(await MicRms(true,true,2)>100,"Muting microphone removed independent audio.");
    var baseline=await MicRms(false,false,1);
    var boosted=await MicRms(false,false,1,6);
    Check(boosted/baseline>1.85&&boosted/baseline<2.15,"Microphone gain does not match +6 dB.");
    Check(await MicRms(true,false,1,20)==0,"Boost must not unmute microphone.");
    var gameOnly=await MicRms(true,true,2,0,0);
    var gameBoost=await MicRms(true,true,2,20,6);
    Check(gameBoost/gameOnly>1.85&&gameBoost/gameOnly<2.15,"Game boost must remain independent of muted microphone.");
    var loud=Path.Combine(dir,"limited.pcm");
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=black:s=16x16:r=5","-f","lavfi","-i","aevalsrc=0.9*sin(2*PI*440*t):s=48000","-f","lavfi","-i","aevalsrc=0.9*sin(2*PI*440*t):s=48000","-filter_complex",MicrophoneMix.BuildMixer(2,0,false,true,1,20,20),"-map","[aout0]","-t","0.25","-f","s16le",loud);
    var limited=File.ReadAllBytes(loud);
    Check(Enumerable.Range(0,limited.Length/2).Max(i=>Math.Abs((int)BitConverter.ToInt16(limited,i*2)))<=31200,"Mixer limiter must bound combined audio.");
    // Ending layer must cover both normal and break layers on actual FFmpeg output.
    var endGraph=SceneComposition.Build(new[]{new LayoutFeed(defaults.Horizontal,new Dictionary<int,int>())},breakInput:1,defaultFit:true,endingInput:2,breakEnabled:true,endingEnabled:true);
    var endOutput=Path.Combine(dir,"ending-frame.rgb");
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=red:s=320x180:r=5","-f","lavfi","-i","color=green:s=320x180:r=5","-f","lavfi","-i","color=blue:s=320x180:r=5","-filter_complex_threads","2","-filter_complex",endGraph,"-map","[out0]","-frames:v","1","-pix_fmt","rgb24","-threads","1","-f","rawvideo",endOutput);
    var endPixels=File.ReadAllBytes(endOutput);
    Check(endPixels.Length==1920*1080*3&&endPixels[2]>170&&endPixels[0]<70&&endPixels[1]<70,"Ending screen must cover active break scene.");
    // Lower-resolution scene composition must produce the actual 720p canvas
    // with ending screen precedence and correct output dimensions.
    var lowGraph=SceneComposition.Build(new[]{new LayoutFeed(defaults.Horizontal,new Dictionary<int,int>()),new LayoutFeed(defaults.Vertical,new Dictionary<int,int>())},breakInput:1,defaultFit:true,endingInput:2,breakEnabled:true,endingEnabled:true,outputHeight:720);
    var lowH=Path.Combine(dir,"low-h.rgb");var lowV=Path.Combine(dir,"low-v.rgb");
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=red:s=320x180:r=5","-f","lavfi","-i","color=green:s=320x180:r=5","-f","lavfi","-i","color=blue:s=320x180:r=5","-filter_complex_threads","2","-filter_complex",lowGraph,"-map","[out0]","-frames:v","1","-pix_fmt","rgb24","-threads","1","-f","rawvideo",lowH,"-map","[out1]","-frames:v","1","-pix_fmt","rgb24","-threads","1","-f","rawvideo",lowV);
    var lowPixels=File.ReadAllBytes(lowH);var lowPortrait=File.ReadAllBytes(lowV);
    Check(lowPixels.Length==1280*720*3&&lowPortrait.Length==720*1280*3&&lowPixels[2]>170&&lowPortrait[(640*720+360)*3+2]>170,"720p scenes must retain ending overlay and orientation.");
    var lowCustom=SceneComposition.Build(new[]{new LayoutFeed(h,new Dictionary<int,int>{{0,2},{3,3}})},1,outputHeight:720);
    Check(lowCustom.Contains("pad=1280:720:")&&lowCustom.Contains("overlay=x=66:y=66"),"720p custom layout preserves relative coordinates.");
    await LiveMixerCommandTest.RunAsync();
    // Verify the actual input options and gated PCM path through the mixer.
    var pttInput=Path.Combine(dir,"ptt-input.pcm");
    var pttOutput=Path.Combine(dir,"ptt-output.pcm");
    var holdGate=new PushToTalkGate();
    var block=new byte[1920]; // 10 ms stereo at 48 kHz
    using(var samples=File.Create(pttInput))
    {
        for(int n=0;n<60;n++)
        {
            for(int i=0;i<block.Length;i+=2){block[i]=0;block[i+1]=8;}
            bool held=n>=20&&n<40;
            holdGate.FilterBlock(block,holdGate.Observe(held,true),held,true);
            samples.Write(block);
        }
    }
    var pttArgs=new List<string>{"-hide_banner","-loglevel","error","-f","lavfi","-i","color=black:s=16x16:r=5","-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000"};
    pttArgs.AddRange(PushToTalkGate.InputArguments(false,pttInput));
    pttArgs.AddRange(new[]{"-filter_complex",MicrophoneMix.BuildMixer(2,0,false,false,1,0,6),"-map","[aout0]","-t","0.55","-f","s16le",pttOutput});
    await Run(pttArgs.ToArray());
    var pttPcm=File.ReadAllBytes(pttOutput);
    int Peak(double start,double end)=>Enumerable.Range((int)(start*48000)*2,(int)((end-start)*48000)*2).Max(i=>Math.Abs((int)BitConverter.ToInt16(pttPcm,i*2)));
    Check(Peak(0.05,0.15)==0&&Peak(0.25,0.35)>3500&&Peak(0.45,0.52)==0,"PTT PCM must be silent outside hold, with gain preserved.");
    Console.WriteLine("Push-to-talk PCM input, gated silence and mixer gain passed.");

    Check(await CaptureInputOptions.ProbeTcpAsync("ffmpeg",false,CancellationToken.None),"Raw TCP video input without optional queue flags must work.");
    var supportsInputQueue=await CaptureInputOptions.ProbeTcpAsync("ffmpeg",true,CancellationToken.None);
    Console.WriteLine("Raw TCP input probe passed; optional input queue supported: "+supportsInputQueue);
    // Match the production output configuration from a BGR source through H.264/AAC/FLV.
    var outputProbe=new List<string>{"-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc=size=1280x720:rate=30,format=bgr0","-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000"};
    foreach(var format in new[]{(W:1920,H:1080),(W:1080,H:1920)})
    {
        outputProbe.AddRange(new[]{"-map","0:v:0","-map","1:a:0","-vf",CaptureEncoding.Scale(format.W,format.H,"libx264"),"-threads","2","-t","0.3"});
        outputProbe.AddRange(CaptureEncoding.Output("libx264",30,5500));
        outputProbe.Add(Path.Combine(dir,$"output-{format.W}.flv"));
    }
    await Run(outputProbe.ToArray());
    // The production graph includes the audio control port; exercise it together
    // with real video scaling, AAC and FLV muxing, not only an audio-only graph.
    int controlPort;
    var reservation=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
    reservation.Start();controlPort=((System.Net.IPEndPoint)reservation.LocalEndpoint).Port;reservation.Stop();
    string controlledGraph=MicrophoneMix.Build(2,controlPort,true,false,1);
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=black:s=320x180:r=30",
        "-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000","-f","lavfi","-i","sine=frequency=880:sample_rate=48000",
        "-filter_complex_threads","2","-filter_complex",controlledGraph,"-map","0:v:0","-map","[aout0]",
        "-vf","scale=1920:1080:force_original_aspect_ratio=decrease:force_divisible_by=2,pad=1920:1080:(ow-iw)/2:(oh-ih)/2",
        "-c:v","libx264","-threads","2","-pix_fmt","yuv420p","-r","30","-g","60","-b:v","5500k","-maxrate","5500k","-bufsize","11000k",
        "-c:a","aac","-b:a","160k","-ar","48000","-t","0.25","-f","flv",Path.Combine(dir,"controlled-mic.flv"));
    var hidden=h with {Layers=h.Layers.Select((l,i)=>l with {Visible=false}).ToArray()};
    string hiddenGraph=SceneComposition.Build(new[]{new LayoutFeed(hidden,new Dictionary<int,int>())});
    string hiddenOutput=Path.Combine(dir,"hidden.rgb");
    await Run("-hide_banner","-loglevel","error","-f","lavfi","-i","color=red:s=640x360:r=5","-filter_complex_threads","2","-filter_complex",hiddenGraph,
        "-map","[out0]","-frames:v","1","-pix_fmt","rgb24","-threads","1","-f","rawvideo",hiddenOutput);
    Check(File.ReadAllBytes(hiddenOutput).All(x=>x<20),"Hidden screen leaked source pixels.");
    Console.WriteLine("FFmpeg composition passed: 1920x1080, 1080x1920, fixed background, positioned screen/camera/image, animated GIF and hidden screen.");
}
finally{try{Directory.Delete(dir,true);}catch{}}

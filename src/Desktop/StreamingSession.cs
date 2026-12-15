using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using StreamSys32.Studio;
using NetMQ;
using NetMQ.Sockets;

namespace StreamSys32.Desktop;

internal sealed record CaptureConfig(string Ffmpeg, string Encoder, int Bitrate, int Fps, string AudioDevice, string? Recording, string? BreakImage = null, string? CameraDevice = null, CameraEffect CameraBackground = CameraEffect.None, int BlurStrength = 3, RemoteCameraEffects? PhoneEffects = null, DisplayCapture? Display = null, int? QualityCeilingKbps = null, SceneLayouts? Layouts = null, IReadOnlyList<AppWindowChoice>? ApprovedApps = null, string? MicrophoneDevice = null, bool MicrophoneStartsMuted = false, bool InputQueueSupported = false, int PushToTalkKey = 0, bool SelectedAppAudioEnabled = false,string? EndingImage=null,int InitialGameGain=0,int InitialMicGain=0,bool InitialBreak=false,bool InitialCamera=false,bool InitialEnding=false,bool InitialPttArmed=true,int OutputHeight=1080,VideoPipeline VideoPipeline=VideoPipeline.Compatible,bool GpuAppCapture=false,bool ExperimentalGpu=false,int AppSourceLimit=30,bool GamePriority=false,bool BorderlessCapture=false,bool PhoneRawEncoding=false,NativeEngineInstall? NativeEngine=null,bool NativeGpuAudio=false,string? NativeGameEndpoint=null,string? NativeMicEndpoint=null,bool NativeRtmp=false,bool NativeFull=false,bool NativeAutoRate=false,bool NativeAsync=false,VideoEnhancement? Enhancement=null,IReadOnlyList<PreparedCustomScene>? CustomScenes=null,SceneTransitionCue? TransitionCue=null,SceneLiveValues? LiveValues=null,LiveVideoEnhancement? LiveEnhancement=null,BrowserSceneFrames? BrowserFrames=null,RouteConfig? PhoneCameraRoute=null,LiveCameraOrientation? CameraOrientation=null,Func<long>? MicrophoneRevision=null,int NativeAudioBackend=2,int NativeAudioAdapter=0);
internal sealed class StreamingSession
{
    private readonly CaptureConfig config;
    private readonly RouteConfig route;
    private readonly IReadOnlyList<Target> targets;
    private readonly Action<string> status;
    private readonly CancellationTokenSource lifetime = new();
    private readonly StopCoordinator stopper=new();
    private readonly TransitionTracker transitions=new();
    private readonly long startedAt=Environment.TickCount64;
    private bool diagnostics;
    /// <summary>The first recorded stop request: who asked and why. Null until a stop is requested.</summary>
    public StopRecord? StopRecord=>stopper.Record;
    public bool RecentPowerTransition(int windowMilliseconds)=>transitions.RecentlyChanged(Environment.TickCount64,windowMilliseconds);
    /// <summary>Records a power, display or network transition. The stream is deliberately not stopped or restarted here:
    /// workers recover only the component that actually fails (see NativeLivePipelineV3 and GpuAudioPipeline).</summary>
    public void NotifyPower(PowerEventKind kind)
    {
        long now=Environment.TickCount64;
        transitions.Note(kind,now);
        if(diagnostics)NativeDiagnosticLog.WriteTagged("power.transition",new[]{PowerVocabulary.Id(kind)},(int)kind,transitions.OnBattery==true?1:0,Math.Max(0,now-startedAt));
        string? message=kind switch
        {
            PowerEventKind.OnBattery=>"Power: now on battery. Streaming continues; automatic sleep stays blocked while live.",
            PowerEventKind.AcOnline=>"Power: AC power restored.",
            PowerEventKind.Suspend=>"Power: the PC is suspending. The stream reconnects on resume if the destinations allow it.",
            PowerEventKind.Resume=>"Power: the PC resumed. Capture, audio and the phone link recover only if they were lost.",
            PowerEventKind.LidClosed=>"Power: lid closed. Windows may sleep depending on the lid setting; sleep cannot be blocked by an app.",
            _=>null
        };
        if(message!=null)status(message);
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int,(RelayMetrics Report,long Seen)> health=new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> linkHealth=new();
    private readonly RecoveryQualityAdvisor quality;
    private readonly object qualityGate=new();
    private long qualityTick;
    private int recommended;
    public int RecommendedKbps=>Volatile.Read(ref recommended);
    private readonly Dictionary<(bool Vertical,int Kbps),NativeRateControl> nativeRates=new();
    private readonly NativeSceneControl? nativeScenes;
    private readonly NativeAdaptiveRate? nativeAutoRate;
    private bool nativeManualRate;
    public bool CanChangeEnhancement=>config.LiveEnhancement!=null&&!IsStopping&&!Completion.IsCompleted;
    internal Task<bool>? ApplyEnhancement(VideoEnhancement? filter)=>CanChangeEnhancement?config.LiveEnhancement!.TryRequest(filter):null;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int,NativeVideoSample> nativeVideoSamples=new();
    public string StudioRelayStatus=>route.Mode==RouteMode.Default?"Relay: direct":route.Mode==RouteMode.Interface?"Relay: dedicated":route.Mode==RouteMode.AndroidFanout?(DestinationViews().Any(v=>v.Sending)?"Relay: sending":DestinationViews().Any(v=>v.Warning)?"Relay: recovering":"Relay: waiting"):"Relay: tunnel";
    public string StudioMeasuredFps=>nativeVideoSamples.IsEmpty?"—":string.Join(" / ",nativeVideoSamples.OrderBy(x=>x.Key).Select(x=>x.Value.Fps.ToString("F1")));
    public string StudioSkippedFrames=>nativeVideoSamples.IsEmpty?"—":string.Join(" / ",nativeVideoSamples.OrderBy(x=>x.Key).Select(x=>x.Value.Skipped.ToString()));
    public string StudioGpuStatus=>nativeVideoSamples.IsEmpty?"—":string.Join(" / ",nativeVideoSamples.OrderBy(x=>x.Key).Select(x=>x.Value.Gpu<0?"—":$"{x.Value.Gpu:F0}% / {x.Value.Encoder:F0}%"));
    public string NativeVideoSummary=>string.Join("\n",nativeVideoSamples.OrderBy(x=>x.Key).Select(x=>$"Group {x.Key+1}: {x.Value.Fps:F1}/{x.Value.TargetFps} fps · encode {x.Value.EncodeMs:F2} ms avg / {x.Value.MaxEncodeMs:F1} ms max · misses {x.Value.Misses}, skipped {x.Value.Skipped}, repeats {x.Value.Repeated}, slate {x.Value.Slates}"+(x.Value.Gpu>=0?$" · GPU {x.Value.Gpu:F0}% / encode {x.Value.Encoder:F0}%":"")));
    public bool NativePreviewAvailable=>config.NativeFull&&config.NativeEngine?.Version is "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
    public int ConfiguredKbps=>nativeRates.Count==1?nativeRates.Values.First().Applied:config.Bitrate;
    private int ActiveRate(Target t)=>nativeRates.TryGetValue((t.Vertical,t.EffectiveKbps(config.Bitrate)),out var rate)?rate.Applied:t.EffectiveKbps(config.Bitrate);
    public bool CanChangeNativeBitrate=>nativeRates.Count>0&&!IsStopping&&!Completion.IsCompleted&&CaptureFresh;
    public bool RequestNativeBitrate(int index,int kbps)
    {
        if(!CanChangeNativeBitrate||kbps is <500 or >25000||index>=targets.Count||index< -1)return false;
        lock(qualityGate)
        {
            if(index<0){nativeManualRate=true;foreach(var rate in nativeRates.Values)rate.Request(kbps);return true;}
            var target=targets[index];
            if(!nativeRates.TryGetValue((target.Vertical,target.EffectiveKbps(config.Bitrate)),out var control))return false;
            nativeManualRate=true;return control.Request(kbps);
        }
    }
    public double PlannedUploadMbps=>targets.Sum(t=>(ActiveRate(t)+160)/1000.0);
    public int PlannedEncoderGroups=>BitrateGroups.Plan(targets.Select(t=>new BitrateFeed(t.Vertical,t.EffectiveKbps(config.Bitrate))),config.Recording!=null?config.Bitrate:null).Length;
    public bool HasIndependentRates=>targets.Any(t=>t.BitrateOverride.HasValue);
    public string BitrateSummary=>targets.Count==0?$"{ConfiguredKbps:N0} kbps":string.Join(" / ",targets.Select(ActiveRate).Distinct().OrderByDescending(x=>x).Select(x=>x.ToString("N0")))+" kbps";
    public IReadOnlyList<(string Label,int Kbps)> DestinationRates()=>targets.Select(t=>($"{t.Label} · {(t.Vertical?"Vertical":"Horizontal")}",ActiveRate(t))).ToArray();
    public int GroupCountAfterRate(int index,int kbps)
        =>BitrateGroups.Plan(targets.Select((t,i)=>new BitrateFeed(t.Vertical,index<0||i==index?kbps:t.EffectiveKbps(config.Bitrate))),config.Recording!=null?config.Bitrate:null).Length;
    public string CaptureFormat=>$"{config.OutputHeight}p · {config.Fps} fps · {config.Encoder}";
    public string VideoPipelineLabel=>config.NativeFull?"SYS32 Native Engine · GPU texture / hardware H.264 / AAC":config.NativeEngine!=null?"SYS32 Native Engine · GPU I420 + "+(config.PhoneRawEncoding?"Android H.264/AAC":config.Encoder):config.PhoneRawEncoding?"Raw I420 to Android hardware H.264":(config.GpuAppCapture?"Windows Graphics Capture + GPU resize / ":"")+GpuVideoPipeline.Label(config.VideoPipeline)+(config.ExperimentalGpu?" · experimental":"");
    private double captureCpu=-1;
    public double? CaptureCpuPercent=>Volatile.Read(ref captureCpu) is var value&&value>=0?value:null;
    private long lastVideoAt;
    public bool CaptureFresh=>!Completion.IsCompleted&&Interlocked.Read(ref lastVideoAt)>0&&Environment.TickCount64-Interlocked.Read(ref lastVideoAt)<5000;
    public bool CaptureHasFrames=>Interlocked.Read(ref lastVideoAt)>0;
    public bool IsStopping=>lifetime.IsCancellationRequested;
    public bool IsRelayTest=>route.RelayTest;
    public bool HasRecording=>config.Recording!=null;
    public bool CanRestartBitrate=>!config.NativeFull&&!HasRecording&&config.PhoneEffects==null&&!IsStopping&&!Completion.IsCompleted&&GameGainConfirmed&&MicGainConfirmed;
    public sealed record DestinationView(string Label,string Format,string State,string Detail,bool Sending,bool Warning);
    public IReadOnlyList<DestinationView> DestinationViews()
    {
        long now=Environment.TickCount64;
        return targets.Select((target,i)=>{
            string format=(target.Vertical?"Vertical":"Horizontal")+$" · {target.EffectiveKbps(config.Bitrate):N0} kbps";
            if(health.TryGetValue(i,out var value))
            {
                if(now-value.Seen>=4000)return new DestinationView(target.Label,format,"Telemetry stale","Waiting for a fresh publisher report",false,true);
                var report=value.Report;
                bool sending=report.State==(IsRelayTest?"discarding":"publishing")&&report.UploadKbps>0;
                return new DestinationView(target.Label,format,report.State=="publishing"&&!sending?"Awaiting upload":report.State,$"{report.UploadKbps:N0} kbps · {report.AgeMilliseconds} ms queued · {report.Reconnects} retries",sending,report.State is "stalled" or "buffer-full" or "reconnecting" or "failed" or "ended");
            }
            if(route.Mode!=RouteMode.AndroidFanout&&linkHealth.TryGetValue(target.Label,out var detail))
            {
                bool sending=detail.StartsWith("sending ·",StringComparison.Ordinal);
                return new DestinationView(target.Label,format,sending?"Sending":detail.StartsWith("reconnecting",StringComparison.Ordinal)?"Reconnecting":"Waiting",detail,sending,detail.StartsWith("reconnecting",StringComparison.Ordinal));
            }
            return new DestinationView(target.Label,format,"Connecting","Waiting for publisher telemetry",false,false);
        }).ToArray();
    }
    public string? DestinationPlatform(int index)=>index>=0&&index<targets.Count?StudioIcon.PlatformFromServer(targets[index].Server.AbsoluteUri):null;
    public bool HasPublishingTarget(string server,string key)=>Uri.TryCreate(server,UriKind.Absolute,out var uri)&&targets.Any(t=>t.Key==key&&uri==t.Server);
    public bool HasYouTubeTarget(YouTubeStream stream)=>HasPublishingTarget(stream.Server,stream.Key);
    private string appPrivacyStatus="Privacy screen · waiting for an approved app";
    public bool AppCaptureEnabled=>config.ApprovedApps!=null;
    public string AppPrivacyStatus=>Volatile.Read(ref appPrivacyStatus);
    private string appAudioStatus="Selected app audio · waiting for approved app";
    public string AppAudioStatus=>config.SelectedAppAudioEnabled?Volatile.Read(ref appAudioStatus):"App audio disabled";
    public bool AdaptiveChangeReady
    {
        get {lock(qualityGate)return !HasIndependentRates&&Environment.TickCount64-qualityTick<3000&&quality.ReadyToApply&&health.Count==targets.Count&&health.Values.All(x=>Environment.TickCount64-x.Seen<3000);}
    }
    public string RecoveryHeadline()
    {
        if(config.PhoneRawEncoding)return "LOCAL RAW TEST · Android encodes H.264 and AAC then discards output. No internet publishing.";
        if(IsRelayTest)return "LOCAL TEST ONLY · phone receives and discards media. No platform publishing.";
        if(targets.Count==0)return "Recording only · no publishing destinations.";
        if(route.Mode!=RouteMode.AndroidFanout)return "PC publishing · each destination recovers independently on its selected route.";
        int sending=health.Values.Count(x=>Environment.TickCount64-x.Seen<4000&&x.Report.State=="publishing"&&x.Report.UploadKbps>0);
        return sending==0?"No destination reporting upload progress · recovery active; capture remains running.":$"{sending}/{targets.Count} destinations reporting socket upload progress (not platform playback).";
    }
    public string HealthSummary()
    {
        var now=Environment.TickCount64;
        var lines=new List<string>{RecoveryHeadline()};
        foreach(var link in linkHealth.OrderBy(x=>x.Key))lines.Add(link.Key+": "+link.Value);
        for(int i=0;i<targets.Count;i++)
        {
            if(!health.TryGetValue(i,out var item))continue;
            var m=item.Report;
            string state=now-item.Seen>4000?"telemetry stale":m.State;
            lines.Add($"{targets[i].Label}: {state} · {m.UploadKbps} kbps socket writes · {m.Bytes/1024} KiB queued / {m.AgeMilliseconds} ms · {m.DroppedTags} tags discarded · {m.Reconnects} retries · "+(m.PeerAckAgeMilliseconds<0?"peer ACK unavailable":$"peer ACK {m.PeerAckAgeMilliseconds/1000.0:F1}s ago"));
        }

        lines.Add(HasIndependentRates?$"Configured {BitrateSummary} · shared-rate recovery advice disabled for independent rates.":$"Configured {ConfiguredKbps} kbps · suggested {RecommendedKbps} kbps"+(nativeRates.Count>0?" (native in-place change).":" (changes require an eligible capture restart)."));
        lines.Add(config.PhoneRawEncoding?"Raw input and Android encoded output rates are reported separately. No internet publishing.":IsRelayTest?"Rates are local phone receipt only; no internet publishing.":"Socket writes are not confirmation of platform ingest or playback.");
        return string.Join("\n",lines);
    }
    private void ReportHealth(Target target,RelayMetrics report)
    {
        int i=Enumerable.Range(0,targets.Count).FirstOrDefault(x=>ReferenceEquals(targets[x],target),-1);
        if(i<0)return;
        bool changed=!health.TryGetValue(i,out var previous)||previous.Report.State!=report.State;
        health[i]=(report,Environment.TickCount64);
        if(changed)status(target.Label+": "+report.State);
        if(HasIndependentRates||IsRelayTest&&config.PhoneRawEncoding)return;
        lock(qualityGate)
        {
            var now=Environment.TickCount64;
            if(now-qualityTick<1000)return;
            qualityTick=now;
            var reports=health.Values.Where(x=>now-x.Seen<=3000).Select(x=>x.Report).ToArray();
            var complete=reports.Length==targets.Count?reports:Array.Empty<RelayMetrics>();
            if(nativeAutoRate!=null&&!nativeManualRate)
            {
                var rate=nativeRates.Values.Single();
                int? candidate=nativeAutoRate.Observe(now,rate.Applied,rate.Requested!=rate.Applied,complete);
                Volatile.Write(ref recommended,candidate??rate.Requested);
                if(candidate.HasValue&&Interlocked.Read(ref lastVideoAt)>0&&now-Interlocked.Read(ref lastVideoAt)<5000&&!lifetime.IsCancellationRequested&&rate.Request(candidate.Value))
                {
                    NativeDiagnosticLog.Write("native.bitrate.auto",rate.Applied,candidate.Value);
                    status($"Native adaptive bitrate requested: {candidate.Value} kbps; awaiting encoder confirmation.");
                }
            }
            else Volatile.Write(ref recommended,quality.Observe(complete));
        }
    }
    private readonly PushToTalkGate? pushToTalkGate;
    public bool PushToTalkEnabled=>pushToTalkGate!=null;
    public bool PushToTalkArmed=>pushToTalkGate?.Armed==true;
    public bool SetPushToTalkArmed(bool armed)
    {
        if(pushToTalkGate==null||!CanToggleMicrophone)return false;
        pushToTalkGate.SetArmed(armed);
        status(armed?"Push to talk armed. Release the key before speaking.":"Push to talk disabled; microphone silent.");
        return true;
    }
    private volatile int microphonePort;
    private volatile bool audioControlReady;
    private int microphoneMuted,gameGainDb,micGainDb;
    private long microphoneRevision;
    private int gameGainConfirmed=1,micGainConfirmed=1;
    private readonly SemaphoreSlim microphoneGate=new(1,1);
    private bool CanControlAudio=>audioControlReady&&(microphonePort!=0||config.NativeGpuAudio)&&!Completion.IsCompleted&&!lifetime.IsCancellationRequested;
    public bool CanToggleMicrophone=>config.MicrophoneDevice!=null&&CanControlAudio;
    public bool CanAdjustGameGain=>(config.SelectedAppAudioEnabled||!string.IsNullOrWhiteSpace(config.AudioDevice))&&CanControlAudio;
    public bool CanAdjustMicGain=>CanToggleMicrophone;
    public bool MicrophoneMuted=>pushToTalkGate!=null?!pushToTalkGate.IsOpen:Volatile.Read(ref microphoneMuted)!=0;
    public int GameGainDb=>Volatile.Read(ref gameGainDb);
    public int MicGainDb=>Volatile.Read(ref micGainDb);
    public bool GameGainConfirmed=>Volatile.Read(ref gameGainConfirmed)!=0;
    public bool MicGainConfirmed=>Volatile.Read(ref micGainConfirmed)!=0;
    private Task<bool> SendAudioCommand(string command)=>Task.Run(()=>{
        using var socket=new RequestSocket();
        socket.Options.Linger=TimeSpan.Zero;
        socket.Connect($"tcp://127.0.0.1:{microphonePort}");
        return socket.TrySendFrame(TimeSpan.FromSeconds(2),command)&&
               socket.TryReceiveFrameString(TimeSpan.FromSeconds(2),out var reply)&&reply.StartsWith("0 ",StringComparison.Ordinal);
    });
    public async Task<bool> SetMicrophoneMutedAsync(bool muted)
    {
        if(!CanToggleMicrophone||PushToTalkEnabled)return false;
        // Do not drop a mute hotkey just because a gain command is in flight.
        await microphoneGate.WaitAsync();
        try
        {
            if(!CanToggleMicrophone)return false;
            if(!config.NativeGpuAudio&&!await SendAudioCommand(MicrophoneMix.MuteCommand(muted)))
            {status("Microphone state could not be confirmed; stopping capture for privacy.");Stop(StopInitiator.Privacy,StopReason.MicrophoneUnconfirmed);return false;}
            Volatile.Write(ref microphoneMuted,muted?1:0);Interlocked.Increment(ref microphoneRevision);
            status(muted?"Microphone muted.":"Microphone enabled.");
            return true;
        }
        catch{status("Microphone control failed; stopping capture for privacy.");Stop(StopInitiator.Privacy,StopReason.MicrophoneUnconfirmed);return false;}
        finally{microphoneGate.Release();}
    }
    public async Task<bool> SetAudioGainAsync(bool microphone,int db)
    {
        if(!MicrophoneMix.ValidGain(db)||!(microphone?CanAdjustMicGain:CanAdjustGameGain))return false;
        await microphoneGate.WaitAsync();
        try
        {
            if(!(microphone?CanAdjustMicGain:CanAdjustGameGain))return false;
            bool ok=false;
            try{ok=config.NativeGpuAudio||await SendAudioCommand(MicrophoneMix.GainCommand(microphone,db));}catch{}
            if(microphone)
            {
                Volatile.Write(ref micGainConfirmed,ok?1:0);
                if(ok)Volatile.Write(ref micGainDb,db);
            }
            else
            {
                Volatile.Write(ref gameGainConfirmed,ok?1:0);
                if(ok)Volatile.Write(ref gameGainDb,db);
            }
            status((microphone?"Microphone":"Game/system audio")+(ok?$" gain applied: {db:+0;-0;0} dB.":" gain not confirmed; retry an absolute gain value. Mute is unchanged."));
            return ok;
        }
        finally{microphoneGate.Release();}
    }
    private volatile int breakPort;
    private volatile int breakFeeds;
    private readonly SemaphoreSlim sceneGate=new(1,1);
    public bool HasBreakScene=>config.BreakImage!=null;
    public bool HasEndingScene=>config.EndingImage!=null;
    internal LiveCameraOrientation? CameraOrientation=>!IsStopping&&!Completion.IsCompleted?config.CameraOrientation:null;
    public bool HasCameraScene=>config.CameraDevice!=null;
    public bool CanSwitchScene=>config.BreakImage!=null&&(breakPort!=0||nativeScenes!=null)&&CaptureFresh&&!IsStopping;
    public bool CanSwitchEnding=>config.EndingImage!=null&&(breakPort!=0||nativeScenes!=null)&&CaptureFresh&&!IsStopping;
    public Task<bool> SetEndingAsync(bool enabled)=>SetOverlayAsync("ending",enabled,CanSwitchEnding);
    public bool CanSwitchCamera=>config.CameraDevice!=null&&breakPort!=0&&CaptureFresh&&!IsStopping;
    public bool CanSwitchCustomScene=>nativeScenes!=null&&config.CustomScenes is {Count:>0}&&CaptureFresh&&!IsStopping;
    internal BrowserSceneFrames? BrowserFrames=>config.BrowserFrames;
    internal SceneLiveValues? LiveValues=>config.LiveValues;
    internal IReadOnlyList<PreparedCustomScene> CustomScenes=>config.CustomScenes??Array.Empty<PreparedCustomScene>();
    internal async Task<bool> SetCustomSceneAsync(int index)
    {
        if(!CanSwitchCustomScene||index< -1||index>=CustomScenes.Count||!await sceneGate.WaitAsync(0))return false;
        try{
            bool ok=await nativeScenes!.RequestCustom(index).WaitAsync(TimeSpan.FromSeconds(4),lifetime.Token);
            if(!ok){status("Custom scene not confirmed; stopping capture.");Stop();return false;}
            status("Native custom scene change confirmed on all encoder groups.");PlaySceneCue();return true;
        }catch{status("Custom scene switch failed; stopping capture.");Stop();return false;}
        finally{sceneGate.Release();}
    }
    private void PlaySceneCue(){try{config.TransitionCue?.Trigger();}catch{status("Scene switching sound unavailable; video continues.");}}
    public Task<bool> SetBreakAsync(bool enabled)=>SetOverlayAsync("break",enabled,CanSwitchScene);
    public Task<bool> SetCameraAsync(bool enabled)=>SetOverlayAsync("camera",enabled,CanSwitchCamera);
    private async Task<bool> SetOverlayAsync(string overlay,bool enabled,bool available)
    {
        if(!available||!await sceneGate.WaitAsync(0))return false;
        try
        {
            if(nativeScenes!=null&&overlay is "break" or "ending")
            {
                bool confirmed=await nativeScenes.Request(overlay=="ending",enabled).WaitAsync(TimeSpan.FromSeconds(4),lifetime.Token);
                if(!confirmed){status("Native scene not confirmed; stopping capture.");Stop(StopInitiator.Privacy,StopReason.SceneUnconfirmed);return false;}
                status("Native scene change confirmed on all encoder groups.");PlaySceneCue();return true;
            }
            int port=breakPort,count=breakFeeds;
            bool ok=await Task.Run(()=>{
                using var socket=new RequestSocket();
                socket.Options.Linger=TimeSpan.Zero;
                socket.Connect($"tcp://127.0.0.1:{port}");
                for(int i=0;i<count;i++)
                {
                    if(!socket.TrySendFrame(TimeSpan.FromSeconds(2),$"overlay@{overlay}{i} enable {(enabled?1:0)}")||
                       !socket.TryReceiveFrameString(TimeSpan.FromSeconds(2),out var reply)||!reply.StartsWith("0 ",StringComparison.Ordinal))return false;
                }
                return true;
            });
            if(!ok){status("Scene switch not confirmed; stopping capture.");Stop(StopInitiator.Privacy,StopReason.SceneUnconfirmed);}
            else status((overlay=="ending"?"Ending screen":overlay=="break"?"Break screen":"Full-screen camera")+(enabled?" enabled.":" disabled.")+" Audio remains live.");
            if(ok)PlaySceneCue();return ok;
        }
        catch {status("Scene switch failed; stopping capture.");Stop(StopInitiator.Privacy,StopReason.SceneUnconfirmed);return false;}
        finally {sceneGate.Release();}
    }
    public bool NativeFull=>config.NativeFull;
    public StreamPreview Preview {get;}
    private Feed? previewFeed;
    public Task Completion { get; }
    public StreamingSession(CaptureConfig config, RouteConfig route, IReadOnlyList<Target> targets, Action<string> status)
    {
        if(route.RelayTest&&(route.Mode!=RouteMode.AndroidFanout||targets.Count==0||targets.Any(t=>!t.IsLocalTest))||!route.RelayTest&&targets.Any(t=>t.IsLocalTest))throw new ArgumentException("Invalid relay test configuration.");
        this.config = config=config with {MicrophoneRevision=()=>Interlocked.Read(ref microphoneRevision)}; this.route = route; this.targets = targets;
        bool diagnostic=config.NativeEngine!=null||config.NativeRtmp;
        diagnostics=diagnostic;
        this.status=diagnostic?message=>{NativeDiagnosticLog.Observe(message);status(message);}:status;
        if(diagnostic)NativeDiagnosticLog.Write("session.begin",config.OutputHeight,config.Fps,config.Bitrate,(int)route.Mode,config.NativeGpuAudio?1:0,config.NativeGameEndpoint!=null?1:0,config.NativeMicEndpoint!=null?1:0);
        if(config.NativeFull)NativeDiagnosticLog.Write("native.configuration",config.NativeEngine?.Version=="0.2.8"?208:config.NativeEngine?.Version=="0.2.7"?207:config.NativeEngine?.Version=="0.2.6"?206:config.NativeEngine?.Version=="0.2.5"?205:config.NativeEngine?.Version=="0.2.4"?204:config.NativeEngine?.Version=="0.2.2"?202:config.NativeEngine?.Version=="0.2.1"?201:config.NativeEngine?.Version=="0.2.0"?200:config.NativeEngine?.Version=="0.1.4"?104:config.NativeEngine?.Version=="0.1.3"?103:102,config.Display!=null?1:0,config.CameraDevice!=null?1:0,(int)config.CameraBackground,config.NativeAsync?1:0,config.NativeAutoRate?1:0);
        quality=new RecoveryQualityAdvisor(config.Bitrate,config.QualityCeilingKbps,route.RelayTest);recommended=config.Bitrate;
        if(config.NativeFull&&config.NativeEngine?.Version is "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8")foreach(var group in BitrateGroups.Plan(targets.Select(t=>new BitrateFeed(t.Vertical,t.EffectiveKbps(config.Bitrate))),config.Recording!=null?config.Bitrate:null))nativeRates.Add((group.Vertical,group.Kbps),new(group.Kbps));
        if(config.NativeFull&&config.NativeEngine?.Version is ("0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))this.config=config=config with {LiveEnhancement=new(nativeRates.Count,config.Enhancement)};
        if(config.PushToTalkKey!=0&&config.MicrophoneDevice!=null)
        {
            if(!PushToTalkGate.ValidKey(config.PushToTalkKey))throw new ArgumentException("Invalid push-to-talk key.");
            pushToTalkGate=new PushToTalkGate();pushToTalkGate.SetArmed(config.InitialPttArmed);
        }
        if(config.NativeAutoRate&&config.NativeFull&&route.Mode==RouteMode.AndroidFanout&&nativeRates.Count==1&&!HasIndependentRates&&!HasRecording)
            nativeAutoRate=new NativeAdaptiveRate(config.Bitrate,route.RelayTest);
        if(NativePreviewAvailable)nativeScenes=new NativeSceneControl(nativeRates.Count,config.InitialBreak,config.InitialEnding);
        microphoneMuted=config.MicrophoneStartsMuted?1:0;
        gameGainDb=config.InitialGameGain;micGainDb=config.InitialMicGain;
        Preview=new StreamPreview(config.Ffmpeg,config.NativeFull);
        Completion = Task.Run(RunAsync);
        _=Completion.ContinueWith(_=>config.LiveEnhancement?.Stop(),TaskScheduler.Default);
    }
    /// <summary>Requests a stop. The first request's initiator and reason are kept and logged; later ones are ignored.</summary>
    public void Stop(StopInitiator initiator=StopInitiator.Unknown,StopReason reason=StopReason.Unspecified,int detail=0)
    {
        RecordStop(initiator,reason,detail);
        config.LiveEnhancement?.Stop();
        try { lifetime.Cancel(); } catch (ObjectDisposedException) {}
    }
    private void RecordStop(StopInitiator initiator,StopReason reason,int detail)
    {
        if(!stopper.Request(initiator,reason,detail)||!diagnostics)return;
        NativeDiagnosticLog.WriteTagged("session.stop.reason",new[]{StopVocabulary.Id(initiator),StopVocabulary.Id(reason)},(int)initiator,(int)reason,detail,Math.Max(0,Environment.TickCount64-startedAt));
    }
    private sealed class Sink
    {
        public readonly Channel<byte[]> Queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(128) {
            SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
        });
        public readonly CancellationTokenSource Cancel;
        public readonly string Label;
        public readonly bool Record;
        public readonly bool Reconnect;
        public readonly object Gate = new();
        public volatile bool InputEnded;
        public bool PhoneRecovery;
        public RecoveryMediaQueue? Recovery;
        public Sink(string label, bool record, CancellationToken token, bool reconnect = false) {
            Label = label; Record = record; Reconnect = reconnect;
            // Recording gets a chance to flush on normal session stop.
            Cancel = record ? new CancellationTokenSource() : CancellationTokenSource.CreateLinkedTokenSource(token);
        }
    }
    private sealed record Feed(bool Vertical,int Kbps,TcpListener Listener,List<Sink> Sinks);
    private async Task RunAsync()
    {
        var ct = lifetime.Token;
        var jobs = new List<Task>();
        var feeds = new List<Feed>();
        var capture = new List<Task>();
        var mediaReady=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task StartOutput(Func<Task> output)
        {
            if(config.NativeFull)await mediaReady.Task.WaitAsync(ct);
            await output();
        }
        TcpListener? effectListener=null,appListener=null,pttListener=null,appAudioListener=null,rawListener=null;
        SystemPowerGuard? powerGuard=null;
        try
        {
            // Active streaming blocks automatic sleep and opts out of power throttling; both are undone in finally.
            powerGuard=SystemPowerGuard.Acquire();
            if(diagnostics)NativeDiagnosticLog.Write("power.guard",powerGuard.PreventingSleep?1:0,powerGuard.ThrottlingDisabled?1:0,powerGuard.SleepError,powerGuard.ThrottlingError);
            if(config.NativeEngine!=null||config.NativeRtmp)jobs.Add(SampleNativeProcessAsync(ct));
            var groups=BitrateGroups.Plan(targets.Select(t=>new BitrateFeed(t.Vertical,t.EffectiveKbps(config.Bitrate))),config.Recording!=null?config.Bitrate:null);
            if(config.PhoneRawEncoding&&(!route.RelayTest||groups.Length!=1||groups[0].Vertical||config.Recording!=null))
                throw new ArgumentException("Phone encoding supports one horizontal local test feed without recording.");
            foreach(var group in groups)
            {
                bool vertical=group.Vertical;
                var selected=targets.Where(t=>t.Vertical==vertical&&t.EffectiveKbps(config.Bitrate)==group.Kbps).ToArray();
                var sinks = new List<Sink>();
                if (!config.PhoneRawEncoding && route.Mode == RouteMode.AndroidFanout && selected.Length > 0)
                {
                    var sink = new Sink(vertical ? "Phone portrait relay" : "Phone landscape relay", false, ct){PhoneRecovery=true};
                    sinks.Add(sink); jobs.Add(StartOutput(()=>FanoutAsync(selected, sink)));
                }
                else if(!config.PhoneRawEncoding)foreach (var target in selected)
                {
                    var sink = new Sink(target.Label, false, ct, reconnect:true); sinks.Add(sink);
                    jobs.Add(StartOutput(()=>PublishAsync(target, sink)));
                }
                if (!vertical && config.Recording != null && group.Kbps==config.Bitrate)
                {
                    var sink = new Sink("Recording", true, ct); sinks.Add(sink);
                    jobs.Add(RecordAsync(sink));
                }
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start(1);
                var feed = new Feed(vertical,group.Kbps,listener,sinks);
                feeds.Add(feed); previewFeed??=feed; if(!config.PhoneRawEncoding)jobs.Add(DistributeAsync(feed, ct));
            }
            if(config.NativeFull)
            {
                bool v4=config.NativeEngine?.Version is "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8",v3=config.NativeEngine?.Version is "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
                if((v3?feeds.Count is <1 or >2:feeds.Count!=1||feeds[0].Vertical||config.PushToTalkKey!=0||config.Layouts!=null)||config.NativeEngine==null||!config.NativeGpuAudio||config.ApprovedApps==null&&(config.NativeEngine.Version is not ("0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8")||config.Display==null)||config.PhoneRawEncoding||config.CameraDevice!=null&&config.NativeEngine.Version is not ("0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8")||(!v4&&(config.BreakImage!=null||config.EndingImage!=null))||(!config.NativeRtmp&&route.Mode!=RouteMode.AndroidFanout)||config.MicrophoneDevice!=null&&config.NativeMicEndpoint==null||config.AudioDevice.Length!=0&&config.NativeGameEndpoint==null)
                    throw new InvalidOperationException("Native end-to-end session configuration is not supported.");
                if(v3)
                {
                    var specs=feeds.Select(f=>new NativeOutputSpec(((IPEndPoint)f.Listener.LocalEndpoint).Port,f.Vertical,nativeRates[(f.Vertical,f.Kbps)])).ToArray();
                    await NativeLivePipeline.RunV3Async(config,specs,pushToTalkGate,()=>audioControlReady,()=>MicrophoneMuted,()=>GameGainDb,()=>MicGainDb,state=>Volatile.Write(ref appPrivacyStatus,state),state=>Volatile.Write(ref appAudioStatus,state),status,()=>mediaReady.TrySetResult(true),nativeScenes,Preview,s=>nativeVideoSamples[s.Group]=s,()=>stopper.Requested,ct);
                }
                else await NativeLivePipeline.RunAsync(config with {Bitrate=feeds[0].Kbps},((IPEndPoint)feeds[0].Listener.LocalEndpoint).Port,()=>MicrophoneMuted,()=>GameGainDb,()=>MicGainDb,state=>Volatile.Write(ref appPrivacyStatus,state),state=>Volatile.Write(ref appAudioStatus,state),status,()=>mediaReady.TrySetResult(true),ct);
                return;
            }
            var args = new List<string> {"-hide_banner","-nostdin","-loglevel","error"};
            args.AddRange(GpuVideoPipeline.Init(config.VideoPipeline));
            if(GpuVideoPipeline.Desktop(config.VideoPipeline)&&(config.ApprovedApps!=null||DisplayCapture.Enumerate().Count!=1))throw new InvalidOperationException("GPU desktop source no longer eligible.");
            if(config.ApprovedApps is {} approved)
            {
                // The approved-window source replaces input zero for every output, recording and preview.
                var listener=new TcpListener(IPAddress.Loopback,0);appListener=listener;listener.Start(1);
                int rate=ExperimentalCapture.AppSourceFps(config.Fps,config.AppSourceLimit,config.GpuAppCapture);
                var port=((IPEndPoint)listener.LocalEndpoint).Port;
                var (appW,appH)=config.GpuAppCapture?GpuVideoPipeline.Size(false,config.OutputHeight):(AppWindowCapture.Width,AppWindowCapture.Height);
                // Raw video already has known dimensions, format and rate. Avoid a long startup probe.
                args.AddRange(new[]{"-probesize","32","-analyzeduration","100000"});
                args.AddRange(CaptureInputOptions.RawVideo(config.InputQueueSupported,2,appW,appH,rate,config.NativeEngine!=null?"yuv420p":"bgr0",$"tcp://127.0.0.1:{port}"));
                jobs.Add(Task.Run(async ()=>
                {
                    try{await AppWindowCapture.PublishAsync(approved,listener,rate,state=>Volatile.Write(ref appPrivacyStatus,state),ct,config.GpuAppCapture,appW,appH,config.ExperimentalGpu||config.PhoneRawEncoding||config.NativeEngine!=null,config.BorderlessCapture,status,config.NativeEngine);}
                    catch when(ct.IsCancellationRequested){}
                    catch(Exception e){status($"Selected-app capture failed ({e.GetType().Name}, HRESULT 0x{e.HResult:X8}); stopping rather than capturing the desktop.");Stop(StopInitiator.Capture,StopReason.WorkerFailed,e.HResult);}
                }));
            }
            else if(GpuVideoPipeline.Desktop(config.VideoPipeline))args.AddRange(new[]{"-f","lavfi","-i",GpuVideoPipeline.DesktopSource(config.Fps)});
            else
            {
                args.AddRange(CaptureInputOptions.Queue(config.InputQueueSupported,128));
                args.AddRange(new[]{"-f","gdigrab","-framerate",config.Fps.ToString()});
                if(config.Display!=null)args.AddRange(config.Display.Arguments());
                args.AddRange(new[]{"-i","desktop"});
            }
            bool gpuAudio=config.NativeGpuAudio;
            if(gpuAudio)
            {
                var listener=new TcpListener(IPAddress.Loopback,0);appAudioListener=listener;listener.Start(1);
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                args.AddRange(new[]{"-probesize","32","-analyzeduration","100000"});
                args.AddRange(PushToTalkGate.InputArguments(config.InputQueueSupported,$"tcp://127.0.0.1:{port}"));
                jobs.Add(Task.Run(async ()=>{
                    try{await GpuAudioPipeline.RunAsync(config,listener,pushToTalkGate,()=>audioControlReady&&!ct.IsCancellationRequested,()=>MicrophoneMuted,()=>GameGainDb,()=>MicGainDb,state=>Volatile.Write(ref appAudioStatus,state),status,ct);}
                    catch when(ct.IsCancellationRequested){}
                    catch(Exception e){status($"GPU audio stopped ({e.GetType().Name}): {e.Message}; stopping session without fallback.");Stop(StopInitiator.Audio,StopReason.AudioPipelineFailed,e.HResult);}
                }));
            }
            else if(config.SelectedAppAudioEnabled&&config.ApprovedApps is {} audioApps)
            {
                var listener=new TcpListener(IPAddress.Loopback,0);appAudioListener=listener;listener.Start(1);
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                args.AddRange(new[]{"-probesize","32","-analyzeduration","100000"});
                args.AddRange(AppAudioPolicy.InputArguments(config.InputQueueSupported,$"tcp://127.0.0.1:{port}"));
                jobs.Add(Task.Run(async ()=>{
                    try{await SelectedAppAudio.PublishAsync(audioApps,listener,state=>Volatile.Write(ref appAudioStatus,state),ct,status);}
                    catch when(ct.IsCancellationRequested){}
                    catch(Exception e){status($"Selected-app audio source failed ({e.GetType().Name}, HRESULT 0x{e.HResult:X8}); stopping capture rather than using system audio.");Stop(StopInitiator.Audio,StopReason.AudioPipelineFailed,e.HResult);}
                }));
            }
            else if (string.IsNullOrWhiteSpace(config.AudioDevice))
                args.AddRange(new[] {"-f","lavfi","-i","anullsrc=channel_layout=stereo:sample_rate=48000"});
            else
            {
                args.AddRange(CaptureInputOptions.Queue(config.InputQueueSupported,128));
                args.AddRange(new[] {"-f","dshow","-i","audio="+config.AudioDevice});
            }
            bool microphoneGraph=config.MicrophoneDevice!=null;
            bool gameAudio=config.SelectedAppAudioEnabled||!string.IsNullOrWhiteSpace(config.AudioDevice);
            bool audioMixer=!gpuAudio&&(microphoneGraph||gameAudio);
            int nextInput=2,micInput=-1;
            string audioGraph="";
            if(microphoneGraph&&!gpuAudio)
            {
                if(pushToTalkGate!=null)
                {
                    var listener=new TcpListener(IPAddress.Loopback,0);pttListener=listener;listener.Start(1);
                    int port=((IPEndPoint)listener.LocalEndpoint).Port;
                    if(config.ApprovedApps!=null)args.AddRange(new[]{"-probesize","32","-analyzeduration","100000"});
                    args.AddRange(PushToTalkGate.InputArguments(config.InputQueueSupported,$"tcp://127.0.0.1:{port}"));
                    jobs.Add(Task.Run(async ()=>{
                        try{await PushToTalkSource.PublishAsync(config.Ffmpeg,config.MicrophoneDevice!,config.PushToTalkKey,pushToTalkGate,()=>audioControlReady&&!ct.IsCancellationRequested,listener,ct);}
                        catch when(ct.IsCancellationRequested){}
                        catch{status("Push-to-talk microphone source failed; stopping capture rather than exposing the raw microphone.");Stop(StopInitiator.Privacy,StopReason.MicrophoneUnconfirmed);}
                    }));
                }
                else
                {
                    args.AddRange(CaptureInputOptions.Queue(config.InputQueueSupported,32));
                    args.AddRange(new[]{"-f","dshow","-i","audio="+config.MicrophoneDevice});
                }
                micInput=nextInput++;
            }
            if(audioMixer)
            {
                using var reservation=new TcpListener(IPAddress.Loopback,0);
                reservation.Start();microphonePort=((IPEndPoint)reservation.LocalEndpoint).Port;reservation.Stop();
                // PTT supplies silence at the PCM source. Its normal mute filter stays open;
                // the gain filter remains independent and ordinary mute commands are blocked.
                audioGraph=MicrophoneMix.BuildMixer(micInput,microphonePort,!PushToTalkEnabled&&MicrophoneMuted,gameAudio,feeds.Count,config.InitialGameGain,config.InitialMicGain);
            }
            bool sceneGraph=config.Layouts!=null||config.BreakImage!=null||config.EndingImage!=null||config.CameraDevice!=null;
            if(sceneGraph)
            {
                if(config.BreakImage!=null||config.EndingImage!=null||config.CameraDevice!=null)
                {
                    var reservation=new TcpListener(IPAddress.Loopback,0);
                    reservation.Start();
                    breakPort=((IPEndPoint)reservation.LocalEndpoint).Port;
                    reservation.Stop();
                    breakFeeds=feeds.Select(f=>f.Vertical).Distinct().Count();
                }
                int cameraInput=-1, breakInput=-1,endingInput=-1;
                if(config.CameraDevice!=null)
                {
                    cameraInput=nextInput++;
                    if(config.CameraBackground==CameraEffect.None)
                    {
                        args.AddRange(CaptureInputOptions.Queue(config.InputQueueSupported,128));
                        args.AddRange(new[]{"-f","dshow","-i","video="+config.CameraDevice});
                    }
                    else
                    {
                        var listener=new TcpListener(IPAddress.Loopback,0);
                        effectListener=listener;listener.Start(1);
                        var port=((IPEndPoint)listener.LocalEndpoint).Port;
                        if(config.PhoneEffects!=null)
                        {
                            args.AddRange(CaptureInputOptions.Queue(config.InputQueueSupported,8));
                            args.AddRange(new[]{"-f","mjpeg","-framerate",CameraEffects.Fps.ToString(),"-i",$"tcp://127.0.0.1:{port}"});
                        }
                        else args.AddRange(CaptureInputOptions.RawVideo(config.InputQueueSupported,8,CameraEffects.Width,CameraEffects.Height,CameraEffects.Fps,"rgb24",$"tcp://127.0.0.1:{port}"));
                        jobs.Add(Task.Run(async ()=>{
                            try
                            {
                                if(config.PhoneEffects!=null)
                                {
                                    status("Camera AI: paired Android phone · local Wi-Fi/USB only.");
                                    await config.PhoneEffects.PublishAsync(config.Ffmpeg,config.CameraDevice,listener,ct,config.InputQueueSupported);
                                }
                                else
                                {
                                    status("Camera AI: local PC processing.");
                                    await CameraEffects.PublishAsync(config.Ffmpeg,config.CameraDevice,config.CameraBackground,config.BlurStrength,listener,ct,config.InputQueueSupported);
                                }
                            }
                            catch when(ct.IsCancellationRequested){}
                            catch {status("Camera background processor failed; stopping capture rather than exposing the raw camera.");Stop(StopInitiator.Privacy,StopReason.WorkerFailed);}
                        }));
                    }
                }
                if(config.BreakImage!=null)
                {
                    breakInput=nextInput++;
                    args.AddRange(new[]{"-i",config.BreakImage});
                }
                if(config.EndingImage!=null){endingInput=nextInput++;args.AddRange(new[]{"-i",config.EndingImage});}
                var layouts=config.Layouts??SceneLayouts.Default();
                var compositions=new List<LayoutFeed>();
                foreach(var vertical in feeds.Select(f=>f.Vertical).Distinct())
                {
                    var scene=layouts.For(vertical);scene.Validate();
                    var media=new Dictionary<int,int>();
                    for(int j=0;j<scene.Layers.Count;j++)
                    {
                        var layer=scene.Layers[j];
                        if(!layer.Visible||layer.Source is not (LayoutSource.Image or LayoutSource.Gif))continue;
                        media[j]=nextInput++;
                        args.AddRange(CaptureInputOptions.Queue(config.InputQueueSupported,layer.Source==LayoutSource.Gif?8:2));
                        if(layer.Source==LayoutSource.Gif)
                            args.AddRange(new[]{"-stream_loop","-1","-ignore_loop","1","-f","gif","-i",layer.Path!});
                        else args.AddRange(new[]{"-f","image2","-pattern_type","none","-i",layer.Path!});
                    }
                    compositions.Add(new LayoutFeed(scene,media));
                }
                string videoGraph=SceneComposition.Build(compositions,cameraInput,breakInput,breakPort,config.Layouts==null,endingInput,config.InitialBreak,config.InitialCamera,config.InitialEnding,config.OutputHeight);
                args.AddRange(new[]{"-filter_complex_threads","2","-filter_complex",videoGraph+";"+BitrateGroups.SplitComposed(groups)+(audioMixer?";"+audioGraph:"")});
            }
            else if(config.ExperimentalGpu)args.AddRange(new[]{"-filter_complex_threads","2","-filter_complex",ExperimentalCapture.SharedVideoGraph(groups,config.VideoPipeline,config.OutputHeight,config.Encoder)+(audioMixer?";"+audioGraph:"")});
            else if(audioMixer)args.AddRange(new[]{"-filter_complex_threads","2","-filter_complex",audioGraph});
            for(int i=0;i<feeds.Count;i++)
            {
                var feed=feeds[i];
                var (w,h)=GpuVideoPipeline.Size(feed.Vertical,config.OutputHeight);
                args.AddRange(new[] {"-map",!sceneGraph&&!config.ExperimentalGpu?"0:v:0":$"[enc{i}]"});
                if(!config.PhoneRawEncoding)args.AddRange(new[]{"-map",audioMixer?$"[aout{i}]":"1:a:0"});
                if(!sceneGraph&&!config.ExperimentalGpu)
                {
                    var filter=GpuVideoPipeline.Filter(config.VideoPipeline,w,h,config.Encoder);
                    if(filter.Length>0)args.AddRange(new[]{"-vf",filter});
                }
                if(config.PhoneRawEncoding)
                {
                    args.AddRange(new[]{"-an","-r",config.Fps.ToString(),"-pix_fmt","yuv420p","-c:v","rawvideo","-threads","1","-f","rawvideo",FeedUrl(feed)});
                    var audioReceiver=new TcpListener(IPAddress.Loopback,0);rawListener=audioReceiver;audioReceiver.Start(1);
                    args.AddRange(new[]{"-map",audioMixer?$"[aout{i}]":"1:a:0","-vn","-ac","2","-ar","48000","-c:a","pcm_s16le","-f","s16le",$"tcp://127.0.0.1:{((IPEndPoint)audioReceiver.LocalEndpoint).Port}"});
                    status($"Phone raw test: {w}x{h} {config.Fps} FPS plus 48 kHz stereo PCM; no platform publishing.");
                    jobs.Add(Task.Run(async ()=>{
                        try{await PhoneRawVideo.RunAsync(route,feed.Listener,w,h,config.Fps,feed.Kbps,status,(raw,kbps,fps)=>{
                            if(fps>0)Interlocked.Exchange(ref lastVideoAt,Environment.TickCount64);
                            linkHealth["Phone hardware encoder"]=$"{fps} encoded FPS · raw input {raw/1000.0:F1} Mbps · encoded {kbps} kbps";
                            ReportHealth(targets[0],new RelayMetrics("discarding",0,0,0,0,kbps,0,-1));
                        },ct);}
                        catch when(ct.IsCancellationRequested){}
                        catch(Exception e){status($"Phone video encoding stopped ({e.GetType().Name}); no fallback.");Stop(StopInitiator.Engine,StopReason.WorkerFailed,e.HResult);}
                    }));
                    jobs.Add(Task.Run(async ()=>{
                        try{await PhoneRawAudio.RunAsync(route,audioReceiver,(kbps,peak)=>{audioControlReady=true;linkHealth["Phone AAC encoder"]=$"{kbps} kbps · PCM peak {peak}";},status,ct);}
                        catch when(ct.IsCancellationRequested){}
                        catch(Exception e){status($"Phone audio encoding stopped ({e.GetType().Name}); no fallback.");Stop(StopInitiator.Engine,StopReason.WorkerFailed,e.HResult);}
                    }));
                }
                else
                {
                    args.AddRange(CaptureEncoding.Output(config.Encoder,config.Fps,feed.Kbps,GpuVideoPipeline.HardwareFrames(config.VideoPipeline),config.ExperimentalGpu,config.VideoPipeline==VideoPipeline.NvencRgb));
                    args.Add(FeedUrl(feed));
                }
            }
            capture.Add(CaptureAsync(args, ct));
            await Task.WhenAll(capture);
        }
        catch (Exception) when (ct.IsCancellationRequested) {}
        catch (Exception e)
        {
            var abort=e as RecoveryAbortedException??e.InnerException as RecoveryAbortedException;
            RecordStop(abort!=null?StopInitiator.Recovery:StopInitiator.Engine,abort?.Reason??StopReason.WorkerFailed,e.HResult);
            status(config.NativeFull?"Session failed: native experimental path stopped ("+e.GetType().Name+"); export native diagnostics. No FFmpeg fallback.":"Session failed: " + e.GetType().Name + ". Check FFmpeg installation and capture settings.");
        }
        finally
        {
            // A session that ends with no recorded request ended by itself; detail 1 distinguishes that from a Stop() caller.
            RecordStop(StopInitiator.Unknown,StopReason.Unspecified,1);
            audioControlReady=false;
            powerGuard?.Dispose();
            lifetime.Cancel();
            if(config.NativeFull)NativeDiagnosticLog.Write("native.relay.stop",0,feeds.Count);
            Preview.Dispose();
            pushToTalkGate?.SetArmed(false);effectListener?.Stop();appListener?.Stop();pttListener?.Stop();appAudioListener?.Stop();rawListener?.Stop();
            config.PhoneEffects?.Dispose();
            foreach (var feed in feeds) { feed.Listener.Stop(); foreach (var sink in feed.Sinks) { sink.Queue.Writer.TryComplete();if(config.NativeFull&&!sink.Record){lock(sink.Gate)sink.Recovery?.Abort();} } }
            // A broken recording must never leave the session waiting indefinitely.
            try { await Task.WhenAll(jobs).WaitAsync(TimeSpan.FromSeconds(8)); }
            catch { foreach (var feed in feeds) foreach (var sink in feed.Sinks) sink.Cancel.Cancel(); try { await Task.WhenAll(jobs); } catch {} }
            foreach (var feed in feeds) foreach (var sink in feed.Sinks) sink.Cancel.Dispose();
            lifetime.Dispose();
            status("Session ended.");
        }
    }
    private static async Task SampleNativeProcessAsync(CancellationToken ct)
    {
        try
        {
            using var process=Process.GetCurrentProcess();using var timer=new PeriodicTimer(TimeSpan.FromSeconds(5));
            var cpu=process.TotalProcessorTime;long at=Stopwatch.GetTimestamp();
            while(await timer.WaitForNextTickAsync(ct))
            {
                process.Refresh();var now=process.TotalProcessorTime;long tick=Stopwatch.GetTimestamp();
                double elapsed=Stopwatch.GetElapsedTime(at,tick).TotalMilliseconds;
                if(elapsed>0)NativeDiagnosticLog.SampleProcess(Math.Max(0,(now-cpu).TotalMilliseconds/elapsed*100/Environment.ProcessorCount),process.WorkingSet64,process.Threads.Count);
                cpu=now;at=tick;
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}catch{}
    }
    private static string FeedUrl(Feed feed) => $"tcp://127.0.0.1:{((IPEndPoint)feed.Listener.LocalEndpoint).Port}";
    private async Task DistributeAsync(Feed feed, CancellationToken ct)
    {
        try {
            using var client = await feed.Listener.AcceptTcpClientAsync(ct);
            feed.Listener.Stop();
            var input = client.GetStream();
            if (ReferenceEquals(feed,previewFeed)||feed.Sinks.Any(s => s.Reconnect||s.PhoneRecovery))
            {
                var flv = await FlvStream.OpenAsync(input, ct);
                foreach (var sink in feed.Sinks.Where(s => !s.Reconnect&&!s.PhoneRecovery)) OfferBytes(sink, flv.Header);
                while (!ct.IsCancellationRequested && await flv.ReadAsync(ct) is { } packet)
                {
                    if(packet.Type==9&&packet.Raw[12]==1)Interlocked.Exchange(ref lastVideoAt,Environment.TickCount64);
                    if(packet.Type==8&&packet.Raw[12]==1)audioControlReady=true;
                    if(ReferenceEquals(feed,previewFeed))Preview.Offer(flv,packet);
                    foreach (var sink in feed.Sinks)
                    {
                        if(sink.PhoneRecovery||sink.Reconnect){lock(sink.Gate)sink.Recovery?.Offer(flv,packet);continue;}
                        OfferBytes(sink,packet.Raw);
                    }
                }
            }
            else
            {
                while (!ct.IsCancellationRequested)
                {
                    byte[] buffer = new byte[32768];
                    int read = await input.ReadAsync(buffer, ct);
                    if (read == 0) break;
                    if (read != buffer.Length) Array.Resize(ref buffer, read);
                    foreach (var sink in feed.Sinks) OfferBytes(sink, buffer);
                }
            }
        } catch when (ct.IsCancellationRequested) {}
        catch { status("Capture feed disconnected."); }
        finally { foreach (var sink in feed.Sinks) { lock (sink.Gate) { sink.InputEnded = true; sink.Recovery?.Abort(); sink.Queue.Writer.TryComplete(); } } }
    }
    private void OfferBytes(Sink sink, byte[] bytes)
    {
        if (sink.Cancel.IsCancellationRequested) return;
        for (int offset=0; offset<bytes.Length; offset+=32768)
        {
            var chunk = bytes.Length <= 32768 ? bytes : bytes.AsSpan(offset,Math.Min(32768,bytes.Length-offset)).ToArray();
            if (sink.Queue.Writer.TryWrite(chunk)) continue;
            // Never drop a partial tag into a live publisher. Isolate this stalled output.
            status(sink.Label + ": output stalled; isolated from other destinations.");
            sink.Cancel.Cancel(); sink.Queue.Writer.TryComplete();
            break;
        }
    }
    private async Task FanoutAsync(Target[] selected, Sink sink)
    {
        var ct=sink.Cancel.Token;
        int retry=0;
        try
        {
            while(!ct.IsCancellationRequested&&!sink.InputEnded)
            {
                await using var attempt=new RecoveryMediaQueue(ct);
                lock(sink.Gate)sink.Recovery=attempt;
                var began=Environment.TickCount64;
                try
                {
                    linkHealth[sink.Label]=retry==0?"connecting":"reconnecting";
                    await PhoneFanout.PublishAsync(route,selected,attempt,status,(i,m)=>{
                        var pc=attempt.Stats;
                        linkHealth[sink.Label]=$"connected · PC queue {pc.Bytes/1024} KiB / {pc.AgeMilliseconds} ms · {pc.DroppedTags} tags discarded this attempt";
                        ReportHealth(selected[i],route.RelayTest?LocalRelayQuality.WithPcQueue(m,pc):m);
                    },attempt.Token);
                    if(!ct.IsCancellationRequested&&!sink.InputEnded)throw new IOException("Relay ended.");
                }
                catch when(ct.IsCancellationRequested||sink.InputEnded){break;}
                catch(Exception ex)
                {
                    if(ex is RelayHandshakeException handshake)status(sink.Label+": "+handshake.Diagnostic);
                    if(Environment.TickCount64-began>30000)retry=0;
                    retry=Math.Min(retry+1,6);
                    linkHealth[sink.Label]="reconnecting";
                    status(sink.Label+": reconnecting on the same protected adapter.");
                }
                finally
                {
                    lock(sink.Gate)if(ReferenceEquals(sink.Recovery,attempt))sink.Recovery=null;
                    attempt.Abort();
                }
                if(!ct.IsCancellationRequested&&!sink.InputEnded)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30,1<<Math.Max(0,retry-1))),ct);
            }
        }
        catch when(ct.IsCancellationRequested){}
        finally{linkHealth[sink.Label]="ended";sink.Cancel.Cancel();sink.Queue.Writer.TryComplete();}
    }
    private async Task PublishAsync(Target target, Sink sink)
    {
        var ct=sink.Cancel.Token;
        int retries=0;
        try
        {
            while(!ct.IsCancellationRequested&&!sink.InputEnded)
            {
                await using var recovery=new RecoveryMediaQueue(ct);
                lock(sink.Gate)sink.Recovery=recovery;
                var began=Environment.TickCount64;
                try
                {
                    await using var tunnel=new NetworkTunnel(route,target,recovery.Token);
                    string app=target.Server.AbsolutePath.Trim('/');
                    string tcUrl=target.Server.GetLeftPart(UriPartial.Path).TrimEnd('/');
                    var args=new[]{"-hide_banner","-nostdin","-loglevel","error","-f","flv","-i","pipe:0","-map","0:v:0","-map","0:a:0?","-c","copy",
                        "-f","flv","-rtmp_app",app,"-rtmp_tcurl",tcUrl,"-rtmp_playpath",target.Key,$"rtmp://127.0.0.1:{tunnel.Port}/local/stream"};
                    linkHealth[target.Label]="connecting · waiting for fresh keyframe";
                    status(target.Label+": waiting for fresh keyframe.");
                    using var reportStop=CancellationTokenSource.CreateLinkedTokenSource(recovery.Token);
                    var reportTask=ReportPcHealth(target,tunnel,recovery,reportStop.Token);
                    try{if(config.NativeRtmp)await PumpNativeRecoveryAsync(target,tunnel,recovery);else await PumpRecoveryAsync(args,recovery,tunnel.Completion);}
                    finally{reportStop.Cancel();try{await reportTask;}catch(OperationCanceledException){}}
                    if(!ct.IsCancellationRequested&&!sink.InputEnded)throw new IOException("Publisher ended.");
                }
                catch when(ct.IsCancellationRequested||sink.InputEnded){break;}
                catch
                {
                    if(Environment.TickCount64-began>=30000)retries=0;
                    retries=Math.Min(retries+1,6);
                    linkHealth[target.Label]=$"reconnecting · retry in {Math.Min(30,1<<Math.Max(0,retries-1))}s";
                    status(target.Label+": reconnecting on the configured route.");
                }
                finally
                {
                    lock(sink.Gate)if(ReferenceEquals(sink.Recovery,recovery))sink.Recovery=null;
                    recovery.Abort();
                }
                if(!ct.IsCancellationRequested&&!sink.InputEnded)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30,1<<Math.Max(0,retries-1))),ct);
            }
        }
        catch when(ct.IsCancellationRequested){}
        finally{linkHealth[target.Label]="ended";sink.Cancel.Cancel();sink.Queue.Writer.TryComplete();}
    }
    private async Task ReportPcHealth(Target target,NetworkTunnel tunnel,RecoveryMediaQueue recovery,CancellationToken ct)
    {
        long previous=0,at=Environment.TickCount64;
        while(!ct.IsCancellationRequested)
        {
            await Task.Delay(1000,ct);
            long now=Environment.TickCount64,bytes=tunnel.UploadBytes;
            long kbps=(bytes-previous)*8/Math.Max(1,now-at);
            var q=recovery.Stats;
            linkHealth[target.Label]=$"{(kbps>0?"sending":"waiting for upload progress")} · {kbps} kbps transport writes · {q.Bytes/1024} KiB / {q.AgeMilliseconds} ms queued · {q.DroppedTags} tags discarded";
            previous=bytes;at=now;
        }
    }
    private async Task PumpNativeRecoveryAsync(Target target,NetworkTunnel tunnel,RecoveryMediaQueue recovery)
    {
        var ct=recovery.Token;
        using var client=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
        using var close=ct.Register(client.Dispose);
        await client.ConnectAsync(IPAddress.Loopback,tunnel.Port,ct);
        using var publisher=new NativeRtmpPublisher(client.GetStream());
        try
        {
            await publisher.ConnectAsync(target.Server.AbsolutePath.Trim('/'),target.Server.GetLeftPart(UriPartial.Path).TrimEnd('/'),target.Key,ct);
            NativeDiagnosticLog.Write("rtmp.connected");recovery.Ready();
            async Task Send()
            {
                bool header=true;
                await foreach(var bytes in recovery.ReadAll(ct))
                {
                    if(header)
                    {
                        if(bytes.Length<13||!bytes.AsSpan(0,3).SequenceEqual("FLV"u8))throw new InvalidDataException("Missing FLV bootstrap header.");
                        header=false;continue;
                    }
                    await publisher.PublishFlvTagAsync(bytes,ct);
                }
            }
            var sending=Send();var control=publisher.RunControlAsync(ct);
            try{await await Task.WhenAny(sending,control,tunnel.Completion);}
            finally{recovery.Abort();client.Dispose();try{await Task.WhenAll(sending,control);}catch{}}
        }
        catch{NativeDiagnosticLog.Write("rtmp.failure");throw;}
    }
    private async Task PumpRecoveryAsync(IEnumerable<string> args,RecoveryMediaQueue recovery,Task tunnel)
    {
        var ct=recovery.Token;
        using var process=Launch(args,true);
        using var kill=ct.Register(()=>Kill(process));
        var exit=process.WaitForExitAsync();
        recovery.Ready();
        async Task Write()
        {
            await foreach(var bytes in recovery.ReadAll(ct))
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                using var abort=deadline.Token.Register(()=>Kill(process));
                await process.StandardInput.BaseStream.WriteAsync(bytes,deadline.Token);
            }
        }
        var writing=Write();
        try{await await Task.WhenAny(writing,exit,tunnel);}
        finally{recovery.Abort();Kill(process);try{await writing;}catch{}}
    }
    private async Task RecordAsync(Sink sink)
    {
        try {
            if(config.NativeFull)
            {
                using var output=new FileStream(config.Recording!,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                if(config.Recording!.EndsWith(".mkv",StringComparison.OrdinalIgnoreCase))
                {
                    using var input=new ChannelReadStream(sink.Queue.Reader);
                    var (w,h)=GpuVideoPipeline.Size(false,config.OutputHeight);
                    var result=await NativeMatroskaMuxer.WriteAsync(input,output,w,h,sink.Cancel.Token);
                    NativeDiagnosticLog.Write("native.record.complete",1,result.Video,result.Audio,output.Length);
                }
                else
                {
                    await foreach(var bytes in sink.Queue.Reader.ReadAllAsync(sink.Cancel.Token))await output.WriteAsync(bytes,sink.Cancel.Token);
                    await output.FlushAsync(sink.Cancel.Token);NativeDiagnosticLog.Write("native.record.complete",0,output.Length);
                }
            }
            else await PumpAsync(new[] {"-hide_banner","-nostdin","-loglevel","error","-f","flv","-i","pipe:0","-map","0","-c","copy","-n","-f","matroska",config.Recording!},sink,null);
            status("Recording ended.");
        } catch when (sink.Cancel.IsCancellationRequested) {}
        catch (Exception ex) { if(config.NativeFull)NativeDiagnosticLog.Write("native.record.failure",ex.HResult);status("Recording failed; verify output file and disk space."); }
        finally { sink.Cancel.Cancel(); sink.Queue.Writer.TryComplete(); }
    }
    private Process Launch(IEnumerable<string> args, bool input, Action<string>? captureDiagnostic=null)
    {
        var info = new ProcessStartInfo(config.Ffmpeg) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardInput=input };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var p = Process.Start(info) ?? throw new InvalidOperationException("FFmpeg failed to start.");
        // Drain stderr, but never write FFmpeg's potentially secret-bearing messages to logs.
        p.ErrorDataReceived += (_, e) => { if(e.Data is {} line)captureDiagnostic?.Invoke(line); };
        p.BeginErrorReadLine();
        return p;
    }
    private static void Kill(Process p) { try { if (!p.HasExited) p.Kill(entireProcessTree:true); } catch {} }
    private async Task SampleCaptureCpuAsync(Process process,CancellationToken ct)
    {
        try
        {
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
            var lastCpu=process.TotalProcessorTime.TotalMilliseconds;
            var clock=Stopwatch.StartNew();long last=clock.ElapsedMilliseconds;
            while(await timer.WaitForNextTickAsync(ct))
            {
                process.Refresh();
                if(process.HasExited)break;
                var cpu=process.TotalProcessorTime.TotalMilliseconds;long now=clock.ElapsedMilliseconds;
                var value=ExperimentalCapture.CpuPercent(cpu-lastCpu,now-last,Environment.ProcessorCount);
                Volatile.Write(ref captureCpu,value??-1);
                lastCpu=cpu;last=now;
            }
        }
        catch{} // Diagnostics must never affect capture.
    }
    private async Task CaptureAsync(IEnumerable<string> args, CancellationToken ct)
    {
        try {
            var diagnostics=new System.Collections.Concurrent.ConcurrentDictionary<string,byte>();
            var details=new System.Collections.Concurrent.ConcurrentQueue<string>();
            var sensitive=new List<string>{config.Ffmpeg,config.AudioDevice,config.MicrophoneDevice??"",config.CameraDevice??"",config.BreakImage??"",config.EndingImage??"",config.Recording??"",route.Token,route.Fingerprint};
            foreach(var target in targets){sensitive.Add(target.Key);sensitive.Add(target.Server.ToString());}
            if(config.Layouts!=null)foreach(var layout in new[]{config.Layouts.Horizontal,config.Layouts.Vertical})foreach(var layer in layout.Layers)if(layer.Path!=null)sensitive.Add(layer.Path);
            using var process = Launch(args, false,line=>{
                var message=CaptureDiagnostics.Classify(line);if(message!=null)diagnostics.TryAdd(message,0);
                if(details.Count<24){var detail=CaptureDiagnostics.RedactDetail(line,sensitive);if(detail.Length>0)details.Enqueue(detail);}
            });
            using var kill = ct.Register(() => Kill(process));
            if(config.GamePriority)
            {
                try{process.PriorityClass=ProcessPriorityClass.BelowNormal;status("Capture FFmpeg priority: BelowNormal.");}
                catch{status("Capture priority unavailable; normal priority retained.");}
            }
            using var sampleStop=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var sampling=SampleCaptureCpuAsync(process,sampleStop.Token);
            try{await process.WaitForExitAsync();}
            finally{sampleStop.Cancel();await sampling;Volatile.Write(ref captureCpu,-1);}
            if (process.ExitCode != 0 && !ct.IsCancellationRequested)
            {
                status("Capture process failed (exit " + process.ExitCode + ").");
                foreach(var message in diagnostics.Keys.OrderBy(x=>x.StartsWith("FFmpeg reported an invalid argument",StringComparison.Ordinal)?1:0).Take(8))status("FFmpeg: "+message);
                foreach(var detail in details.Distinct().Take(16))status("Capture detail: "+detail);
                if(diagnostics.IsEmpty&&details.IsEmpty)status("FFmpeg returned no usable error details.");
                Stop(StopInitiator.Capture,StopReason.CaptureProcessFailed,process.ExitCode);
            }
        } catch when (ct.IsCancellationRequested) {}
        catch { status("Could not start FFmpeg capture."); Stop(StopInitiator.Capture,StopReason.StartupFailed); }
    }
    private async Task PumpAsync(IEnumerable<string> args, Sink sink, Task? tunnel)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(sink.Cancel.Token);
        var ct = attempt.Token;
        using var process = Launch(args, true);
        using var kill = ct.Register(() => Kill(process));
        var exit = process.WaitForExitAsync();
        async Task WriteAsync()
        {
            await foreach (var bytes in sink.Queue.Reader.ReadAllAsync(ct))
                await process.StandardInput.BaseStream.WriteAsync(bytes, ct);
            process.StandardInput.Close();
        }
        var writing = WriteAsync();
        try
        {
            var first = tunnel == null ? await Task.WhenAny(writing,exit) : await Task.WhenAny(writing,exit,tunnel);
            if (first == writing) { await writing; await exit.WaitAsync(TimeSpan.FromSeconds(5), ct); }
            else if (first == tunnel) { await tunnel!; throw new IOException("Publisher transport ended."); }
            else if (!writing.IsCompleted) throw new IOException("Publisher exited early.");
            else await writing;
            if (process.ExitCode != 0) throw new IOException("FFmpeg output failed.");
        }
        finally { attempt.Cancel(); Kill(process); try { await writing; } catch {} }
    }
}

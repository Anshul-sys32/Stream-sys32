using StreamSys32.Studio;

void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
DnsParserTests.Run();
NativeEnginePackageTests.Run();
using(var widgetDoc=System.Text.Json.JsonDocument.Parse("""{"playerSearchUrl":"https://tracker.gg/valorant","editorUrl":"https://tracker.gg/overlays","viewportWidth":800,"viewportHeight":200,"refreshFps":1}"""))
{
    var widgetConfig=TrackerWidgetConfiguration.Read(widgetDoc.RootElement);
    Check(widgetConfig.ViewportWidth==800&&widgetConfig.ViewportHeight==200&&widgetConfig.RefreshFps==1,"Tracker package supplies the widget preset.");
    foreach(var invalidWidget in new[]{widgetConfig with {EditorUrl="https://example.com/overlays"},widgetConfig with {PlayerSearchUrl="https://tracker.gg.evil.example/valorant"},widgetConfig with {RefreshFps=60},widgetConfig with {ViewportWidth=0}})
    {
        try{invalidWidget.Validate();throw new Exception("Invalid tracker package configuration accepted.");}catch(ArgumentException){}
    }
    var widgetRoundTrip=System.Text.Json.JsonSerializer.Deserialize<TrackerWidgetConfiguration>(System.Text.Json.JsonSerializer.Serialize(widgetConfig));
    Check(widgetRoundTrip==widgetConfig,"Tracker widget configuration persists without changing provider URLs or viewport.");
}
Check(TrackerOverlayUrl.IsAllowed("https://tracker.gg/overlays/widget-example")&&TrackerOverlayUrl.IsAllowed("https://overlay.tracker.gg/widget-example"),"Official widget URL shapes accepted.");
foreach(var unsafeTrackerUrl in new[]{"https://tracker.gg/valorant/profile/riot/test/overview","https://tracker.gg/overlays","https://tracker.gg/overlays/editor","https://tracker.gg.evil.example/overlays/widget","http://tracker.gg/overlays/widget","https://user@tracker.gg/overlays/widget","https://overlay.tracker.gg/login","https://tracker.gg:444/overlays/widget"})
    Check(!TrackerOverlayUrl.IsAllowed(unsafeTrackerUrl),"Reject unrelated, profile, credential-bearing or insecure tracker URLs.");
// Simulate a non-divisible QPC frequency and recurring late wakeups without sleeping.
const long sampleClockFreq=10_000_003, sampleClockEpoch=123_456;
var sampleClock=new PcmSampleClock(sampleClockFreq,sampleClockEpoch);
long simulatedNow=sampleClockEpoch;
for(int tick=1;tick<=180_000;tick++)
{
    long due=sampleClock.Next(simulatedNow,out bool reset);
    Check(!reset&&due==sampleClockEpoch+tick/50*sampleClockFreq+tick%50*sampleClockFreq/50,"PCM sample deadlines do not accumulate timer jitter.");
    simulatedNow=due+sampleClockFreq/1000*(tick%4);
}
long stalledNow=simulatedNow+sampleClockFreq;
long recoveredDue=sampleClock.Next(stalledNow,out bool recovered);
Check(recovered&&recoveredDue==stalledNow+sampleClockFreq/50,"PCM sample clock bounds catch-up after a long stall.");
Check(sampleClock.Next(recoveredDue,out recovered)==stalledNow+2*sampleClockFreq/50&&!recovered,"PCM clock resumes normal cadence after re-anchoring.");
var shortLateClock=new PcmSampleClock(10_000_000,0);
Check(shortLateClock.Next(250_000,out bool shortReset)==200_000&&!shortReset,"Short lateness catches up to the original sample timeline.");
Check(shortLateClock.Next(250_000,out shortReset)==400_000&&!shortReset,"A short delay does not shift subsequent deadlines.");
var shape=CameraLayerMask.Create(new LayerCrop(),50);
Check(shape[0]==0&&shape[96*192+96]==255,"Rounded camera clips corners, preserves center.");
var opaqueShape=CameraLayerMask.Create(new LayerCrop(),0);
Check(opaqueShape.All(x=>x==255),"Zero camera rounding is opaque.");
var combinedShape=new byte[192*192];CameraLayerMask.Multiply(Enumerable.Repeat((byte)128,192*192).ToArray(),shape,combinedShape);
Check(combinedShape[0]==0&&combinedShape[96*192+96]==128,"Rounded mask preserves segmentation alpha.");
var roundedLayer=SceneLayout.Default(false).Layers[1] with {CameraRoundness=25};
roundedLayer.Validate(1920,1080);
Check(System.Text.Json.JsonSerializer.Deserialize<LayoutLayer>(System.Text.Json.JsonSerializer.Serialize(roundedLayer))!.CameraRoundness==25,"Camera roundness persists.");
try{(roundedLayer with {CameraRoundness=51}).Validate(1920,1080);throw new Exception("Invalid rounding accepted.");}catch(ArgumentException){}


Check(LocalStressFeeds.Select(0,4500,()=>Array.Empty<BitrateFeed>()).SequenceEqual(new[]{new BitrateFeed(false,4500)}),"Empty destination list defaults to horizontal stress test.");
Check(LocalStressFeeds.Select(1,4500,()=>throw new Exception("Platform settings accessed")).Single()==new BitrateFeed(false,4500),"Explicit horizontal stress feed ignores destination fields.");
Check(LocalStressFeeds.Select(2,4500,()=>throw new Exception("Platform settings accessed")).Single()==new BitrateFeed(true,4500),"Explicit portrait stress feed ignores destination fields.");
Check(BitrateGroups.Plan(LocalStressFeeds.Select(3,4500,()=>throw new Exception("Platform settings accessed"))).SequenceEqual(new[]{new BitrateFeed(false,4500),new BitrateFeed(true,4500)}),"Dual local feed uses the production group planner.");
Check(LocalStressFeeds.Select(0,4500,()=>new[]{new BitrateFeed(true,6000)}).Single()==new BitrateFeed(true,6000),"Match mode retains configured orientation and rate.");


foreach(var (id,family) in new (string?,BrowserFamily)[]{
    ("BraveHTML",BrowserFamily.Brave),("ChromeHTML.abc",BrowserFamily.Chrome),("MSEdgeHTM",BrowserFamily.Edge),
    ("VivaldiHTM",BrowserFamily.Vivaldi),("OperaStable",BrowserFamily.Opera),("OperaGXStable",BrowserFamily.OperaGx),
    ("FirefoxURL-308046B0AF4A39CB",BrowserFamily.Firefox),(null,BrowserFamily.Unknown),("Unrecognized",BrowserFamily.Unknown)})
    Check(BrowserCompatibility.Classify(id)==family,"Default browser classification: "+id);
Check(BrowserCompatibility.Select(new[]{BrowserFamily.Edge},new[]{BrowserFamily.Brave})==BrowserFamily.Brave,"Stale Edge registration resolves sole installed Brave.");
Check(BrowserCompatibility.Select(new[]{BrowserFamily.Edge,BrowserFamily.Brave},new[]{BrowserFamily.Brave,BrowserFamily.Chrome})==BrowserFamily.Brave,"HTTP association resolves stale HTTPS association.");
Check(BrowserCompatibility.Select(new[]{BrowserFamily.Edge},new[]{BrowserFamily.Brave,BrowserFamily.Chrome})==BrowserFamily.Unknown,"Ambiguous installations require explicit preference.");
Check(BrowserCompatibility.Select(new[]{BrowserFamily.Firefox},new[]{BrowserFamily.Brave})==BrowserFamily.Unknown,"Unsupported default remains bundled.");
Check(BrowserCompatibility.Select(new[]{BrowserFamily.Chrome},new[]{BrowserFamily.Brave,BrowserFamily.Chrome})==BrowserFamily.Chrome,"Valid registered browser takes priority.");
var browserSource=new BrowserSceneSource("https://example.com/overlay?token=test",800,450,5);
browserSource.Validate();
var browserLayer=new LayoutLayer(LayoutSource.Browser,"Browser",0,0,800,450,new(),Browser:browserSource);
var browserLayout=SceneLayout.Default(false) with {Layers=SceneLayout.Default(false).Layers.Append(browserLayer).ToArray()};
browserLayout.Validate();
var browserJson=System.Text.Json.JsonSerializer.Serialize(browserLayout);
var browserRestored=System.Text.Json.JsonSerializer.Deserialize<SceneLayout>(browserJson)!;
browserRestored.Validate();
Check(browserRestored.Layers.Last().Browser==browserSource,"Browser scene URL and viewport round-trip.");
Check(BrowserSceneSource.Collect(new[]{browserLayout,browserLayout}).Length==1,"Shared browser sources deduplicate across orientations/groups.");
Check(BrowserSceneSource.Allowed(new Uri("https://cdn.example.com/image.png"),new Uri(browserSource.Url)),"HTTPS overlay resources are supported.");
Check(!BrowserSceneSource.Allowed(new Uri("http://127.0.0.1:9000/"),new Uri(browserSource.Url))&&!BrowserSceneSource.Allowed(new Uri("https://192.168.1.1/"),new Uri(browserSource.Url)),"Remote overlay requests cannot directly target literal private addresses.");
var localBrowser=new BrowserSceneSource("http://localhost:9000/overlay");localBrowser.Validate();
Check(BrowserSceneSource.Allowed(new Uri("http://localhost:9000/widget"),new Uri(localBrowser.Url))&&!BrowserSceneSource.Allowed(new Uri("http://localhost:9001/widget"),new Uri(localBrowser.Url)),"Explicit loopback overlay is limited to its own origin.");
foreach(var rejected in new[]{browserSource with {Url="file:///C:/secret.html"},browserSource with {Url="http://example.com"},browserSource with {Url="https://user:password@example.com"},browserSource with {RefreshFps=60},browserSource with {ViewportWidth=1920,ViewportHeight=1920}})
{
    try{rejected.Validate();throw new Exception("Invalid browser source accepted.");}catch(ArgumentException){}
}
try{(browserLayer with {Browser=null}).Validate(1920,1080);throw new Exception("Missing browser settings accepted.");}catch(ArgumentException){}
try{BrowserSceneSource.Collect(Enumerable.Range(0,5).Select(n=>browserLayout with {Layers=browserLayout.Layers.Select(l=>l.Browser==null?l:l with {Browser=browserSource with {Url="https://example.com/"+n}}).ToArray()}));throw new Exception("Browser source budget bypassed.");}catch(ArgumentException){}


var trackerStats=new ValorantTrackerStats("Diamond 3",64,3,1,21,13,6);
var trackerValues=new SceneLiveValues(ValorantTrackerStats.Keys.Concat(new[]{"studio.title"}));
trackerValues.ApplyJson(System.Text.Encoding.UTF8.GetBytes("""{"schema":1,"values":{"studio.title":"Stream","valorant.rank":"Gold 1"}}"""));
trackerValues.ApplyJson(trackerStats.Snapshot(),true);
var trackerSnapshot=trackerValues.Snapshot().Values;
Check(trackerSnapshot["valorant.rank"]=="Diamond 3"&&trackerSnapshot["valorant.rank_icon"]=="diamond_3"&&trackerSnapshot["valorant.winrate"]=="75.0%"&&trackerSnapshot["valorant.kda"]=="21/13/6"&&trackerSnapshot["studio.title"]=="Stream","Tracker publishes rank, match stats and preserves unrelated external keys.");
trackerValues.SetManual("valorant.rank","Override");
trackerValues.ApplyJson((trackerStats with {Rank="Diamond 2"}).Snapshot(),true);
Check(trackerValues.Snapshot().Values["valorant.rank"]=="Override"&&trackerValues.Snapshot().Values["valorant.rank_icon"]=="diamond_2","Manual override remains highest priority and rank-down changes icon.");
trackerValues.SetManual("valorant.rank",null);
Check(trackerValues.Snapshot().Values["valorant.rank"]=="Diamond 2","Clearing override restores tracker value.");
trackerValues.ApplyJson(System.Text.Encoding.UTF8.GetBytes("""{"schema":1,"values":{"studio.title":"Do not overwrite","valorant.rank":"Ascendant 1"}}"""),true);
Check(trackerValues.Snapshot().Values["studio.title"]=="Stream"&&trackerValues.Snapshot().Values["valorant.rank"]=="Ascendant 1","Provider cannot overwrite unrelated keys.");
try{(trackerStats with {Wins=-1}).Snapshot();throw new Exception("Invalid tracker stats accepted.");}catch(ArgumentException){}


var mixerRoot=Path.Combine(Path.GetTempPath(),"ss32-mixer-test-"+Guid.NewGuid().ToString("N"));
try
{
    Check(StreamSys32.Desktop.AudioMixerExtensionStore.Load(mixerRoot)==StreamSys32.Desktop.AudioMixerExtensionState.Uninstalled,"Missing mixer state is uninstalled; no automatic installation.");
    var mixerDefault=StreamSys32.Desktop.AudioMixerExtensionState.Defaults;
    StreamSys32.Desktop.AudioMixerExtensionStore.Save(mixerDefault,mixerRoot);
    Check(StreamSys32.Desktop.AudioMixerExtensionStore.Load(mixerRoot)==mixerDefault,"Explicit installation enables the mixer at unity gain.");
    var mixerSaved=mixerDefault with {GameGainDb=-7,MicGainDb=4,ShowInLiveControls=false};
    StreamSys32.Desktop.AudioMixerExtensionStore.Save(mixerSaved,mixerRoot);
    Check(StreamSys32.Desktop.AudioMixerExtensionStore.Load(mixerRoot)==mixerSaved,"Persist independent mixer gains and visibility across reload.");
    try{StreamSys32.Desktop.AudioMixerExtensionStore.Save(mixerSaved with {MicGainDb=21},mixerRoot);throw new Exception("Out-of-range mixer gain accepted.");}catch(InvalidDataException){}
    Check(StreamSys32.Desktop.AudioMixerExtensionStore.Load(mixerRoot)==mixerSaved,"Rejected gain leaves previous settings intact.");
    StreamSys32.Desktop.AudioMixerExtensionStore.Save(StreamSys32.Desktop.AudioMixerExtensionState.Uninstalled,mixerRoot);
    Check(StreamSys32.Desktop.AudioMixerExtensionStore.Load(mixerRoot)==StreamSys32.Desktop.AudioMixerExtensionState.Uninstalled,"Uninstall tombstone persists; unity gain and no shortcut.");
    StreamSys32.Desktop.AudioMixerExtensionStore.Save(mixerDefault,mixerRoot);
    Check(StreamSys32.Desktop.AudioMixerExtensionStore.Load(mixerRoot)==mixerDefault,"Reinstall returns default mixer settings.");
}
finally{if(Directory.Exists(mixerRoot))Directory.Delete(mixerRoot,true);}


var pcmQueue=new PcmBlockQueue<string?>(4,3,5,200);
var pcmOut=new byte[4];
var pcmSource=new byte[]{1,2,3,4};
pcmQueue.Offer(pcmSource,"mic",0);pcmSource[0]=99;
pcmQueue.Offer(new byte[]{5,6,7,8},"mic",20);
Check(!pcmQueue.Take(pcmOut,25,out _)&&pcmOut.All(b=>b==0),"PCM jitter reservoir waits for prefill.");
pcmQueue.Offer(new byte[]{9,10,11,12},"mic",40);
Check(pcmQueue.Take(pcmOut,40,out var pcmIdentity)&&pcmIdentity=="mic"&&pcmOut[0]==1,"PCM queue copies reusable capture buffers and keeps FIFO order.");
Check(pcmQueue.Take(pcmOut,60,out _)&&pcmOut[0]==5,"PCM burst does not overwrite prior block.");
Check(pcmQueue.Take(pcmOut,80,out _)&&pcmOut[0]==9,"PCM blocks drain in order.");
Check(!pcmQueue.Take(pcmOut,100,out _)&&pcmQueue.Counters.Underflows==1&&pcmOut.All(b=>b==0),"PCM underrun returns silence and re-primes.");
for(int i=0;i<6;i++)pcmQueue.Offer(new byte[]{(byte)i},"mic",100+i);
Check(pcmQueue.Counters.Overflows==1&&pcmQueue.Take(pcmOut,110,out _)&&pcmOut[0]==1&&pcmOut[1]==0,"PCM capacity bounded; oldest block dropped and partial input zero-padded.");
pcmQueue.Offer(new byte[]{55},"other",120);
Check(!pcmQueue.Take(pcmOut,120,out _)&&pcmOut.All(b=>b==0),"Source change flushes previous captured PCM.");
pcmQueue.Clear();
pcmQueue.Offer(new byte[]{77},"mic",150);
Check(!pcmQueue.Take(pcmOut,400,out _)&&pcmQueue.Counters.Expired==1,"Expired audio is not replayed.");
pcmQueue.Clear();
Check(!pcmQueue.Take(pcmOut,401,out _)&&pcmOut.All(b=>b==0),"Mute and stop clear pending PCM.");
Console.WriteLine("PCM jitter queue tests passed.");

Check(ShortcutRules.Valid(0,0x41)&&ShortcutRules.Valid(0,0x05)&&ShortcutRules.Valid(0,0x09)&&ShortcutRules.Valid(4,0x70)&&ShortcutRules.Valid(0,0xA0),"Single, mouse, Tab, Shift chord and modifier-only shortcuts.");
Check(!ShortcutRules.Valid(16,0x41)&&!ShortcutRules.Valid(4,0xA0),"Reject invalid or self-modified shortcut.");
Check(ShortcutRules.Conflict(0,0xA0,4,0x70)&&!ShortcutRules.Conflict(0,0x41,2,0x41),"Modifier overlap and distinct chords.");
Check(!ShortcutRules.UseRegistration(0,0x41)&&!ShortcutRules.UseRegistration(2,5)&&ShortcutRules.UseRegistration(3,0x41),"Non-consuming single and mouse bindings.");
var shortcutGate=new ShortcutPressGate();
Check(!shortcutGate.Observe(true,true)&&!shortcutGate.Observe(false,true)&&shortcutGate.Observe(true,true)&&!shortcutGate.Observe(true,true),"Held-at-start and repeat protection.");
shortcutGate.Observe(false,true);Check(!shortcutGate.Observe(true,false)&&!shortcutGate.Observe(true,true),"Changing modifiers while key held must not trigger.");
var modifierGate=new ShortcutPressGate(true);
Check(!modifierGate.Observe(false,true)&&!modifierGate.Observe(true,true)&&modifierGate.Observe(false,true),"Modifier-only shortcut triggers once on release.");
Check(!modifierGate.Observe(true,true)&&!modifierGate.Observe(true,false)&&!modifierGate.Observe(true,true)&&!modifierGate.Observe(false,true),"Multi-modifier chord cancels modifier-only shortcut.");

var liveTextTest=new SceneLiveValues(new[]{"valorant.wins","valorant.rank"});
liveTextTest.ApplyJson(System.Text.Encoding.UTF8.GetBytes("""{"schema":1,"values":{"valorant.wins":"3","valorant.rank":"Diamond 2","unbound.secret":"ignored"}}"""));
Check(SceneLiveValues.Resolve("Wins: {{valorant.wins}} | {{valorant.rank}}",liveTextTest.Snapshot().Values)=="Wins: 3 | Diamond 2","Live text template resolution.");
Check(!liveTextTest.Snapshot().Values.ContainsKey("unbound.secret")&&!liveTextTest.SetManual("unbound.secret","value"),"Only declared keys can update.");
Check(liveTextTest.SetManual("valorant.wins","5"),"Manual override.");
liveTextTest.ApplyJson(System.Text.Encoding.UTF8.GetBytes("""{"schema":1,"values":{"valorant.wins":"4"}}"""));
Check(SceneLiveValues.Resolve("{{valorant.wins}} / {{valorant.rank}}",liveTextTest.Snapshot().Values)=="5 / —","Manual overrides and absent fields.");
liveTextTest.SetManual("valorant.wins",null);
Check(liveTextTest.Snapshot().Values["valorant.wins"]=="4","Clear override restores producer value.");
try{liveTextTest.ApplyJson(System.Text.Encoding.UTF8.GetBytes("""{"schema":1,"values":{"valorant.wins":"1","valorant.wins":"2"}}"""));throw new Exception("Duplicate field accepted.");}catch(ArgumentException){}
Check(liveTextTest.Snapshot().Values["valorant.wins"]=="4","Invalid snapshots never replace last valid data.");
var rankAssets=new Dictionary<string,string>{{"diamond_2",Path.GetFullPath("diamond2.png")},{"diamond_3",Path.GetFullPath("diamond3.png")}};
var rankBinding=new SceneImageBinding("valorant.rank_icon",rankAssets,"diamond_2");rankBinding.Validate();
var rankData=new SceneLiveValues(new[]{rankBinding.Key});
Check(rankBinding.Select(rankData.Snapshot().Values)=="diamond_2","Image fallback for missing data.");
rankData.SetManual(rankBinding.Key,"diamond_3");Check(rankBinding.Select(rankData.Snapshot().Values)=="diamond_3","Rank-up changes the selected image.");
rankData.SetManual(rankBinding.Key,"diamond_2");Check(rankBinding.Select(rankData.Snapshot().Values)=="diamond_2","Rank-down changes the selected image.");
rankData.SetManual(rankBinding.Key,"../../secret.png");Check(rankBinding.Select(rankData.Snapshot().Values)=="diamond_2","Runtime input cannot specify paths.");
Check((rankBinding with {Fallback=null}).Select(rankData.Snapshot().Values)==null,"Unknown asset can be transparent.");


Check(NativeAudioGap.Plan(4800)==default,"Small native drift is smoothed.");
Check(NativeAudioGap.Plan(11591.7072)==new NativeAudioGap.Decision(11592,false,false),"Recover observed 241.5 ms stall with silence.");
Check(NativeAudioGap.Plan(-6000)==new NativeAudioGap.Decision(0,true,false),"Drop ahead-of-clock block.");
Check(NativeAudioGap.Plan(36000)==new NativeAudioGap.Decision(36000,false,false),"Bounded silence recovery.");
Check(NativeAudioGap.Plan(36001).Fatal&&NativeAudioGap.Plan(-36001).Fatal&&NativeAudioGap.Plan(double.NaN).Fatal,"Fail closed outside bounded recovery.");

var nativeScheduleTest=new NativeFrameSchedule(60000);
Check(nativeScheduleTest.Plan(0,60)==(0L,0),"Native initial frame is immediately due.");
nativeScheduleTest.Started(0);
Check(nativeScheduleTest.Plan(700,60)==(1000L,0),"Native start spacing.");
nativeScheduleTest.Started(1300);
Check(nativeScheduleTest.Plan(1400,60)==(2300L,0),"No catch-up burst after delayed wake.");
Check(nativeScheduleTest.Plan(5600,60)==(5600L,3),"Native missed slot count.");
nativeScheduleTest.Started(5600);
Check(nativeScheduleTest.Plan(5700,30)==(7600L,0),"Cadence changes respect the last start.");
var nativeAutoTest=new NativeAdaptiveRate(4500);
var nativeSlow=new RelayMetrics("publishing",1000000,150,1500,0,2800,0);
var nativeHealthy=new RelayMetrics("publishing",100,1,100,0,4500,0);
for(int n=0;n<30;n++)Check(nativeAutoTest.Observe(n*1000L,4500,false,new[]{nativeSlow})==null,"Native adaptive cooldown.");
Check(nativeAutoTest.Observe(30000,4500,false,new[]{nativeSlow}) is int reduced&&reduced<4500,"Native shared congestion reduction.");
Check(nativeAutoTest.Observe(31000,4500,true,new[]{nativeSlow})==null,"No overlap with pending rate request.");
for(int n=32;n<121;n++)Check(nativeAutoTest.Observe(n*1000L,2000,false,new[]{nativeHealthy})==null,"Native slow recovery.");
Check(nativeAutoTest.Observe(121000,2000,false,new[]{nativeHealthy}) is int restored&&restored>2000&&restored<=4500,"Native bounded recovery.");
var nativeIsolation=new NativeAdaptiveRate(4500);
for(int n=0;n<60;n++)Check(nativeIsolation.Observe(n*1000L,4500,false,new[]{nativeSlow,nativeHealthy})==null,"Do not reduce for isolated congestion.");

await NativeRtmpTests.Run();
await NativeStartupTests.Run();
SessionResilienceTests.Run();
Check(RelayMetrics.TryParse("M 0 discarding 0 0 0 0 4500 0 -1",1,out var testIndex,out var testReport)&&testIndex==0&&testReport?.State=="discarding"&&testReport.UploadKbps==4500,"Local discard telemetry is distinct from publishing.");
Check(!RelayMetrics.TryParse("M 1 discarding 0 0 0 0 4500 0 -1",1,out _,out _),"Reject out-of-range discard telemetry.");
var localSlow=LocalRelayQuality.WithPcQueue(new RelayMetrics("discarding",0,0,0,0,2800,0),new RecoveryBufferStats(1000000,150,1500,0));
var localAdvisor=new RecoveryQualityAdvisor(4500,null,true);
var publishAdvisor=new RecoveryQualityAdvisor(4500);
for(int i=0;i<5;i++){localAdvisor.Observe([localSlow]);publishAdvisor.Observe([localSlow]);}
Check(localAdvisor.ReadyToApply&&localAdvisor.RecommendedKbps<4500,"Local test advice uses actual PC queue age and receipt rate.");
Check(!publishAdvisor.ReadyToApply&&publishAdvisor.RecommendedKbps==4500,"Discard metrics cannot drive production rate advice.");
var localRestore=new RecoveryQualityAdvisor(2000,4500,true);
for(int i=0;i<90;i++)localRestore.Observe([new RelayMetrics("discarding",0,0,0,0,2000,0)]);
Check(localRestore.ReadyToApply&&localRestore.RecommendedKbps>2000,"Local test rate recovers with stable receipt.");

var expRates=new[]{new BitrateFeed(false,8000),new BitrateFeed(false,4500),new BitrateFeed(true,4500)};
var expGraph=ExperimentalCapture.SharedVideoGraph(expRates,VideoPipeline.Compatible,720,"h264_nvenc");
Check(expGraph.Contains("[0:v]split=2[src0][src1]")&&expGraph.Contains("split=2[enc0][enc1]")&&expGraph.Contains("[enc2]")&&expGraph.Split("scale=").Length==3,"Scale once per orientation.");
Check(ExperimentalCapture.SharedVideoGraph(expRates.Take(2).ToArray(),VideoPipeline.NvencRgb,720,"h264_nvenc")=="[0:v]null,split=2[enc0][enc1]","RGB path avoids software resize and color conversion.");
Check(!GpuVideoPipeline.HardwareFrames(VideoPipeline.NvencRgb)&&GpuVideoPipeline.Filter(VideoPipeline.NvencRgb,1280,720,"h264_nvenc")=="","RGB is host input, not zero-copy hardware frames.");
var expOptions=CaptureEncoding.Output("h264_nvenc",30,4500,experimental:true,rgbInput:true);
Check(expOptions.Contains("bgr0")&&expOptions.Contains("p2")&&expOptions.Contains("yuv420")&&!expOptions.Contains("nv12"),"Experimental RGB input and NVENC preset.");
Check(!CaptureEncoding.Output("h264_nvenc",30,4500).Contains("p2"),"Default encoding unchanged.");
bool rejectsCpu=false;try{CaptureEncoding.Output("libx264",30,4500,experimental:true);}catch(ArgumentException){rejectsCpu=true;}Check(rejectsCpu,"No CPU encoder in experimental mode.");
Check(ExperimentalCapture.AppSourceFps(60,20)==20&&ExperimentalCapture.AppSourceFps(30,30)==30,"Explicit source FPS limit.");
Check(ExperimentalCapture.AppSourceFps(60,60)==60&&ExperimentalCapture.AppSourceFps(60,45)==45&&ExperimentalCapture.AppSourceFps(37,0)==37,"GPU source presets, custom and match output.");
Check(ExperimentalCapture.AppSourceFps(60,60,false)==30&&ExperimentalCapture.AppSourceFps(24,60)==24,"Compatibility source and output caps.");
Check(!ExperimentalCapture.ValidOutputFps(0)&&!ExperimentalCapture.ValidOutputFps(61)&&!ExperimentalCapture.ValidSourceLimit(-1)&&ExperimentalCapture.ValidOutputFps(15),"FPS boundaries.");
var customRateOptions=CaptureEncoding.Output("h264_nvenc",37,7350);
Check(customRateOptions.Contains("37")&&customRateOptions.Contains("74")&&customRateOptions.Contains("7350k"),"Manual FPS and bitrate reach encoder arguments.");
Check(ExperimentalCapture.CpuPercent(6000,1000,12)==50&&ExperimentalCapture.CpuPercent(1,0,12)==null,"CPU capacity normalization.");
Console.WriteLine("Experimental GPU capture planning passed.");
static double RelativeLuminance(string hex)
{
    double Linear(int offset)
    {
        double c=Convert.ToInt32(hex.Substring(offset,2),16)/255.0;
        return c<=0.04045?c/12.92:Math.Pow((c+0.055)/1.055,2.4);
    }
    return 0.2126*Linear(1)+0.7152*Linear(3)+0.0722*Linear(5);
}
static double PaletteContrast(string a,string b)
{
    var x=RelativeLuminance(a);var y=RelativeLuminance(b);
    return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);
}
foreach(var themeId in new[]{"studio","crimson","teal","light","midnight","graphite"})
{
    var palette=StudioPalette.Get(themeId);
    Check(palette.Count==16,"All semantic palette tokens present.");
    foreach(var pair in new[]{("InkBrush","CanvasBrush"),("InkBrush","SurfaceBrush"),("InkBrush","FieldBrush"),("MutedBrush","SurfaceBrush"),("MutedBrush","FieldBrush"),("AccentBrush","SurfaceBrush"),("OnPrimaryBrush","PrimaryBrush"),("OnAccentBrush","AccentBrush"),("OnDangerBrush","DangerBrush"),("WarningBrush","SurfaceBrush"),("SuccessBrush","SurfaceBrush")})
        Check(PaletteContrast(palette[pair.Item1],palette[pair.Item2])>=4.5,$"{themeId}: contrast for {pair.Item1}/{pair.Item2}.");
}
var defaultPalette=StudioPalette.Get(StudioPalette.DefaultId);
Check(defaultPalette["PrimaryBrush"]=="#7043D8"&&StudioPalette.Get("teal")["AccentBrush"]=="#5EEAD4","Violet default and classic teal preserved.");
Check(PaletteContrast(defaultPalette["BorderBrush"],defaultPalette["SurfaceBrush"])>=3,"Default control borders distinguish surfaces.");
foreach(var themeId in new[]{"studio","crimson","teal","light","midnight","graphite"})
{
    var palette=StudioPalette.Get(themeId);var derived=StudioPalette.Derive(themeId);
    Check(derived.Count==6&&derived.Values.All(v=>System.Text.RegularExpressions.Regex.IsMatch(v,"^#([0-9A-F]{6}|[0-9A-F]{8})$")),$"{themeId}: derived gradient colors are well formed.");
    Check(StudioPalette.Contrast(palette["OnPrimaryBrush"],derived["AuroraEndColor"])>=4.5,$"{themeId}: text on the gradient end stays readable.");
    foreach(var tint in new[]{"CardTintColor","SidebarTintColor","CanvasWashColor"})
    {
        Check(StudioPalette.Contrast(palette["InkBrush"],derived[tint])>=4.5&&StudioPalette.Contrast(palette["MutedBrush"],derived[tint])>=4.5,$"{themeId}: body text contrast on {tint}.");
    }
}
Console.WriteLine("Studio palette contrast passed.");
Check(StreamShareLinks.YouTube("aBcd_12-xyz","public")=="https://www.youtube.com/watch?v=aBcd_12-xyz","Public broadcast viewer URL.");
Check(StreamShareLinks.YouTube("aBcd_12-xyz","unlisted")!=null&&StreamShareLinks.YouTube("aBcd_12-xyz","private")==null&&StreamShareLinks.YouTube("aBcd_12-xyz","unknown")==null,"Never construct a share link for private or unknown visibility.");
Check(StreamShareLinks.YouTube("../evil.com","public")==null,"Reject invalid broadcast ID.");
Check(StreamShareLinks.Channel("Twitch","channel_1")=="https://www.twitch.tv/channel_1"&&StreamShareLinks.Channel("Kick","channel-1")=="https://kick.com/channel-1","Canonical channel viewer URLs.");
foreach(var invalidShareSlug in new[]{"","../other","a?key=secret","https://example.com","user/name","-bad"})
    Check(StreamShareLinks.Channel("Kick",invalidShareSlug)==null&&StreamShareLinks.Channel("Twitch",invalidShareSlug)==null,"Reject unsafe channel URL segments.");
Check(StreamShareLinks.Channel("Custom","channel")==null,"Unknown platform cannot create viewer links.");
Console.WriteLine("Viewer share link validation passed.");
var independent=new[]{new BitrateFeed(false,17000),new BitrateFeed(false,6000),new BitrateFeed(false,6000),new BitrateFeed(true,8000)};
var independentGroups=BitrateGroups.Plan(independent);
Check(independentGroups.Length==3&&independentGroups[0].Kbps==17000&&independentGroups[2].Vertical,"Group distinct orientation and rate.");
Check(BitrateGroups.Plan(independent,4500).Length==4,"Recording uses its own default rate group.");
Check(BitrateGroups.SplitComposed(independentGroups)=="[out0]split=2[enc0][enc1];[out1]null[enc2]","Share composed layout per orientation.");
Check(MicrophoneMix.BuildMixer(2,0,false,true,4).Contains("asplit=4[aout0][aout1][aout2][aout3]"),"One mixer supplies four rate groups.");
var independentBandwidth=BandwidthPlan.Estimate(independent,160,true,false);
Check(Math.Abs(independentBandwidth.PcUplinkMbps-31.48)<0.001&&Math.Abs(independentBandwidth.CellularUplinkMbps-37.64)<0.001,"Phone groups vs per-destination publishing bandwidth.");
Check(BitrateGroups.ParseOverride("")==null&&BitrateGroups.ParseOverride("6000")==6000,"Optional rate override.");
foreach(var invalid in new[]{"499","25001","bad"}){bool failed=false;try{BitrateGroups.ParseOverride(invalid);}catch(ArgumentException){failed=true;}Check(failed,"Invalid bitrate rejected.");}
bool tooManyGroups=false;try{BitrateGroups.Plan(Enumerable.Range(1,5).Select(i=>new BitrateFeed(false,i*1000)));}catch(ArgumentException){tooManyGroups=true;}Check(tooManyGroups,"Bound distinct encoder groups.");
Console.WriteLine("Independent bitrate planning passed.");
Check(YouTubeStudioLinks.LiveControlRoom("aBcd_12-xyz")=="https://studio.youtube.com/video/aBcd_12-xyz/livestreaming","Open exact YouTube broadcast control room.");
foreach (var invalidId in new string?[]{null,"","short","../evil.com","aBcd?12-xyz","https://example.com"})
    Check(YouTubeStudioLinks.LiveControlRoom(invalidId)=="https://www.youtube.com/livestreaming","Invalid or absent broadcast ID must use trusted fallback.");
Console.WriteLine("YouTube Studio link validation passed.");
var approvedWindow=new AppWindowIdentity(100,12,123456,7,"GameWindow");
var otherWindow=approvedWindow with {Handle=101};
var recycled=approvedWindow with {ProcessStartedUtcTicks=123457};
var endingGraph=SceneComposition.Build(new[]{new LayoutFeed(SceneLayouts.Default().Horizontal,new Dictionary<int,int>())},breakInput:2,endingInput:3,endingEnabled:true);
Check(endingGraph.Contains("overlay@break0=enable=0")&&endingGraph.Contains("overlay@ending0=enable=1")&&endingGraph.IndexOf("overlay@ending0")>endingGraph.IndexOf("overlay@break0"),"Ending scene must cover break and restore initial state.");
var appAllowlist=new[]{approvedWindow};
Check(AppAudioPolicy.MayForward(approvedWindow,approvedWindow,approvedWindow),"Approved process audio passes.");
Check(!AppAudioPolicy.MayForward(approvedWindow,approvedWindow,otherWindow)&&!AppAudioPolicy.MayForward(approvedWindow,null,null)&&!AppAudioPolicy.MayForward(recycled,approvedWindow,approvedWindow),"App audio must mute on focus change or reused process.");
Check(AppAudioPolicy.BlockBytes==3528&&!AppAudioPolicy.InputArguments(false,"tcp://127.0.0.1:1234").Contains("-thread_queue_size"),"App audio PCM input compatibility.");
Check(AppPrivacyPolicy.MayPublish(approvedWindow,approvedWindow,1000,900,appAllowlist),"Approved fresh foreground window should be visible.");
Check(!AppPrivacyPolicy.MayPublish(otherWindow,approvedWindow,1000,900,appAllowlist),"Unapproved foreground must hide immediately.");
Check(!AppPrivacyPolicy.MayPublish(null,approvedWindow,1000,900,appAllowlist),"No foreground must hide.");
Check(!AppPrivacyPolicy.MayPublish(approvedWindow,approvedWindow,1100,900,appAllowlist),"Stale capture must hide.");
Check(!AppPrivacyPolicy.MayPublish(recycled,recycled,1000,900,appAllowlist),"Reused handle from a different process lifetime must hide.");
Check(!AppPrivacyPolicy.MayPublish(approvedWindow,otherWindow,1000,900,appAllowlist),"Never show a previous app after switching.");
Check(!AppPrivacyPolicy.MayPublish(approvedWindow,null,1000,900,appAllowlist),"Missing capture must hide.");
Check(AppPrivacyPolicy.MayPublish(otherWindow,otherWindow,1000,900,new[]{approvedWindow,otherWindow}),"Multiple approved windows can switch.");
Check(AppPrivacyPolicy.IsApproved(recycled,@"C:\Games\Valorant.exe",Array.Empty<AppWindowIdentity>(),new[]{@"c:\games\valorant.exe"}),"Installed app can start later.");
Check(!AppPrivacyPolicy.IsApproved(recycled,@"D:\Other\Valorant.exe",Array.Empty<AppWindowIdentity>(),new[]{@"C:\Games\Valorant.exe"}),"Do not trust process names.");
Check(!AppPrivacyPolicy.IsApproved(recycled,null,new[]{approvedWindow},Array.Empty<string>()),"Unreadable executable cannot authorize reused HWND.");
Check(!AppPrivacyPolicy.FreshMatch(recycled,approvedWindow,1000,900),"New window cannot publish old frame.");
Console.WriteLine("App privacy policy smoke tests passed.");
var source = new Source(Guid.NewGuid(), "Game", SourceKind.Window);
var scene = new Scene(Guid.NewGuid(), "Gameplay", new[] { new Layer(source.Id, 0, 0, 1920, 1080) });
var canvas = new Canvas(Guid.NewGuid(), "Landscape", 1920, 1080, scene.Id);
var portrait = new Canvas(Guid.NewGuid(), "Portrait", 1080, 1920, scene.Id);
var mix = new AudioMix(Guid.NewGuid(), "Live");
var profile = new EncodeProfile("h264", 1920, 1080, 60, 6000, "aac", 160);
var a = new Destination(Guid.NewGuid(), "A", canvas.Id, mix.Id, profile, PublishPath.Direct);
var b = a with { Id = Guid.NewGuid(), Name = "B", Path = PublishPath.AndroidRelay };
var c = a with { Id = Guid.NewGuid(), Name = "C", CanvasId = portrait.Id, Encoding = profile with { Width = 1080, Height = 1920 } };
var disabled = a with { Id = Guid.NewGuid(), Enabled = false };
var project = new StudioProject(new[] { source }, new[] { scene }, new[] { canvas, portrait }, new[] { mix }, new[] { a,b,c,disabled });
var plan = OutputPlanner.Plan(project);
Check(plan.Count == 2, "Compatible destinations must share; distinct canvas must split.");
Check(plan.Any(g => g.DestinationIds.Count == 2 && g.DestinationIds.Contains(a.Id) && g.DestinationIds.Contains(b.Id)), "Direct and relay should share compatible encoding.");
Check(!plan.SelectMany(g => g.DestinationIds).Contains(disabled.Id), "Disabled output excluded.");
Check(OutputPlanner.Plan(project with { Destinations = new[] { a, b with { Encoding = profile with { VideoKbps = 3500 } } } }).Count == 2, "Different bitrate requires separate group.");
try
{
    OutputPlanner.Plan(project with { Sources = Array.Empty<Source>() });
    throw new Exception("Missing source should be rejected.");
}
catch (ArgumentException) { }
Console.WriteLine("Studio model smoke tests passed.");

var yt1 = new StreamingAccount(Guid.NewGuid(), "youtube", "channel-a", "Main", Guid.NewGuid());
var yt2 = new StreamingAccount(Guid.NewGuid(), "youtube", "channel-b", "Gaming", Guid.NewGuid());
var twitch = new StreamingAccount(Guid.NewGuid(), "twitch", "user-a", "Main", Guid.NewGuid());
var registry = new[] { yt1, yt2, twitch };
var accountBindings = new[] { new AccountDestination(a.Id, yt1.Id), new AccountDestination(b.Id, yt2.Id), new AccountDestination(c.Id, twitch.Id) };
var accountPlan = AccountPlanner.Plan(project, registry, accountBindings);
Check(accountPlan.Publishers.Count == 3 && accountPlan.Encoders.Count == 2, "Distinct accounts on one provider share compatible encoders.");
try
{
    AccountPlanner.Plan(project, registry, new[] { accountBindings[0], accountBindings[1] with { AccountId = yt1.Id }, accountBindings[2] });
    throw new Exception("Duplicate active account should be rejected.");
}
catch (ArgumentException) { }
try
{
    AccountPlanner.Plan(project, registry, accountBindings.Take(1).ToArray());
    throw new Exception("Missing enabled destination binding should be rejected.");
}
catch (ArgumentException) { }
Console.WriteLine("Account planner smoke tests passed.");

var groupId = Guid.NewGuid();
var horizontal = new AccountDestination(a.Id, yt1.Id, YouTubeFormat.CustomDualHorizontal, groupId, Guid.NewGuid());
var vertical = new AccountDestination(c.Id, yt1.Id, YouTubeFormat.CustomDualVertical, groupId, Guid.NewGuid());
var dualProject = project with { Destinations = new[] { a, c } };
var dual = AccountPlanner.Plan(dualProject, registry, new[] { horizontal, vertical });
Check(dual.Publishers.Count == 2 && dual.Encoders.Count == 2, "Linked YouTube dual formats require two encoders.");
var auto = AccountPlanner.Plan(project with { Destinations = new[] { a } }, registry,
    new[] { new AccountDestination(a.Id, yt1.Id, YouTubeFormat.AutomaticDual) });
Check(auto.Publishers.Count == 1 && auto.Encoders.Count == 1, "YouTube automatic dual uses one feed.");
var verticalOnly = AccountPlanner.Plan(project with { Destinations = new[] { c } }, registry,
    new[] { new AccountDestination(c.Id, yt1.Id, YouTubeFormat.VerticalOnly) });
Check(verticalOnly.Publishers.Count == 1, "Vertical only is supported.");
void Reject(Action test)
{
    try { test(); }
    catch (ArgumentException) { return; }
    throw new Exception("Invalid dual-format plan accepted.");
}
Reject(() => AccountPlanner.Plan(dualProject, registry, new[] { horizontal, vertical with { StreamKeyRef = horizontal.StreamKeyRef } }));
Reject(() => AccountPlanner.Plan(dualProject, registry, new[] { horizontal, vertical with { BroadcastGroupId = Guid.NewGuid() } }));
Reject(() => AccountPlanner.Plan(dualProject, registry, new[] { horizontal with { AccountId = twitch.Id }, vertical with { AccountId = twitch.Id } }));
Reject(() => AccountPlanner.Plan(project with { Destinations = new[] { a } }, registry, new[] { horizontal }));
Reject(() => AccountPlanner.Plan(project with { Destinations = new[] { a } }, registry, new[] { new AccountDestination(a.Id, yt1.Id, YouTubeFormat.VerticalOnly) }));
Console.WriteLine("YouTube format planner smoke tests passed.");

var portable = new StreamingProfile(1,"obs","h264_nvenc",4500,60,"",new[] { new ProfileOutput("Channel","rtmps://a.rtmps.youtube.com/live2",false,true) });
var json = ProfileCodec.Encode(portable);
var roundTrip = ProfileCodec.Decode(json);
Check(ProfileCodec.Decode(ProfileCodec.Encode(portable with { Fps=37,BitrateKbps=7350 })).Fps==37,"Manual FPS round trips in profiles.");
Reject(()=>ProfileCodec.Encode(portable with { Fps=61 }));
Check(!json.Contains("BitrateOverride"),"Default-rate profile remains compatible with older readers.");
var rateProfile=portable with {Outputs=new[]{portable.Outputs[0] with {BitrateOverride=6000}}};
Check(ProfileCodec.Decode(ProfileCodec.Encode(rateProfile)).Outputs[0].BitrateOverride==6000,"Destination rate round trips without credentials.");
Check(roundTrip.Outputs.Count==1 && roundTrip.Outputs[0]==portable.Outputs[0] && roundTrip.BitrateKbps==4500,"Portable profile round trip.");
Reject(()=>ProfileCodec.Encode(portable with { BitrateKbps=0 }));
Reject(()=>ProfileCodec.Encode(portable with { Outputs=new[]{new ProfileOutput("Bad","rtmps://user:secret@example.com/live",false,true)} }));
try
{
    ProfileCodec.Decode(json.TrimEnd()[..^1]+",\"StreamKey\":\"secret\"}");
    throw new Exception("Unknown credential field should be rejected.");
}
catch(System.Text.Json.JsonException) { }
Console.WriteLine("Portable profile smoke tests passed.");

var pin = new string('a', 64);
var pairingSecret = new string('Z', 43) + "=";
var payload = $"192.168.43.1:9443\n{pin}\n{pairingSecret}";
Check(PhonePairing.TryParse(payload, out var pairAddress, out var pairPin, out var pairToken), "Valid Android pairing.");
Check(pairAddress == "192.168.43.1:9443" && pairPin == pin && pairToken == pairingSecret, "Pairing round trip.");
Check(PhonePairing.TryParse(payload.Replace("\n","\r\n"), out _, out _, out _), "Windows clipboard line endings.");
foreach (var bad in new[] { "", payload.Replace("192.168.43.1","8.8.8.8"), payload.Replace("9443","443"), payload.Replace("192.168.43.1","192.168.043.1"), payload.Replace("192.168.43.1","192.168.43.256"), payload.Replace(pin,"invalid"), payload.Replace(pairingSecret,"short"), payload+"\nextra", new string('x',513) })
{
    Check(!PhonePairing.TryParse(bad, out var badAddress, out var badPin, out var badToken), "Malformed pairing rejected.");
    Check(badAddress == "" && badPin == "" && badToken == "", "No partial pairing data returned.");
}
Console.WriteLine("Android pairing parser smoke tests passed.");

Check(ReleaseVersion.TryParse("1.10.0", out var updateNew) && ReleaseVersion.TryParse("1.9.9", out _), "Numeric release parsing.");
Check(updateNew > new Version(1,9,9), "Numeric ordering, not lexicographic.");
foreach (var malformed in new[] { "", "v1.0.0", "01.0.0", "1.2", "1.2.3.4", "1.2.3-beta", "1.1000.0", "-1.0.0" })
    Check(!ReleaseVersion.TryParse(malformed, out _), "Malformed version rejected.");
var releaseJson = """{"tag_name":"v1.10.0","draft":false,"prerelease":false,"assets":[{"name":"Stream-sys32-Windows-x64.zip"}]}""";
Check(ReleaseVersion.ParseLatest(releaseJson,"Stream-sys32-Windows-x64.zip") == new Version(1,10,0), "Stable release with platform asset.");
foreach (var badRelease in new[] { releaseJson.Replace("\"draft\":false","\"draft\":true"), releaseJson.Replace("\"prerelease\":false","\"prerelease\":true"), releaseJson.Replace("v1.10.0","v1.10.0-beta"), releaseJson.Replace("Stream-sys32-Windows-x64.zip","wrong.zip") })
{
    try { ReleaseVersion.ParseLatest(badRelease,"Stream-sys32-Windows-x64.zip"); throw new Exception("Invalid release accepted."); }
    catch (FormatException) { }
}
Console.WriteLine("Stable release version tests passed.");

void RejectUpdate(Action action)
{
    try{action();throw new Exception("Unsafe update accepted.");}
    catch(InvalidDataException){}
}
string hashText=new string('A',64);
Check(WindowsUpdatePackage.ParseChecksum(hashText+"  "+WindowsUpdatePackage.ArchiveName+"\n")==hashText,"Exact Windows package checksum.");
RejectUpdate(()=>WindowsUpdatePackage.ParseChecksum(hashText+"  another.zip"));
RejectUpdate(()=>WindowsUpdatePackage.ParseChecksum(hashText+"  "+WindowsUpdatePackage.ArchiveName+"\n"+hashText+" *"+WindowsUpdatePackage.ArchiveName));
foreach(var unsafePath in new[]{"../Desktop.exe","a/../../x","C:/x","/x","a\\b","a:stream","CON.dll","a/..","name.","a//b"})
    RejectUpdate(()=>WindowsUpdatePackage.RelativePath(unsafePath));
var updateTestRoot=Path.Combine(Path.GetTempPath(),"ss32-update-test-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(updateTestRoot);
try
{
    string[] packageFiles={"Desktop.exe","Desktop.dll","Desktop.deps.json","Desktop.runtimeconfig.json","StudioCore.dll","runtimes/win-x64/native/test.dll"};
    string MakePackage(string name,string? extra=null,bool manifestMismatch=false,bool link=false)
    {
        var path=Path.Combine(updateTestRoot,name+".zip");
        using var zip=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Create);
        void Entry(string file,string value,bool isLink=false)
        {
            var entry=zip.CreateEntry(file);
            if(isLink)entry.ExternalAttributes=unchecked((int)0xA0000000);
            using var writer=new StreamWriter(entry.Open());writer.Write(value);
        }
        foreach(var file in packageFiles)Entry(file,"fixture");
        Entry(WindowsUpdatePackage.ManifestName,System.Text.Json.JsonSerializer.Serialize(manifestMismatch?packageFiles[..^1]:packageFiles));
        if(extra!=null)Entry(extra,"extra",link);
        return path;
    }
    string good=MakePackage("good");
    string goodHash;
    using(var file=File.OpenRead(good))goodHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
    WindowsUpdatePackage.VerifyHash(good,goodHash);
    RejectUpdate(()=>WindowsUpdatePackage.VerifyHash(good,new string('0',64)));
    string stage=Path.Combine(updateTestRoot,"valid");
    WindowsUpdatePackage.Extract(good,stage,default);
    Check(WindowsUpdatePackage.ReadManifest(stage).Length==packageFiles.Length+1&&File.Exists(Path.Combine(stage,"Desktop.exe")),"Valid bounded package extracts.");
    RejectUpdate(()=>WindowsUpdatePackage.Extract(MakePackage("traversal","../escaped.txt"),Path.Combine(updateTestRoot,"bad1"),default));
    Check(!File.Exists(Path.Combine(updateTestRoot,"escaped.txt")),"Traversal wrote no outside file.");
    RejectUpdate(()=>WindowsUpdatePackage.Extract(MakePackage("duplicate","desktop.EXE"),Path.Combine(updateTestRoot,"bad2"),default));
    RejectUpdate(()=>WindowsUpdatePackage.Extract(MakePackage("mismatch",manifestMismatch:true),Path.Combine(updateTestRoot,"bad3"),default));
    RejectUpdate(()=>WindowsUpdatePackage.Extract(MakePackage("link","link.dll",link:true),Path.Combine(updateTestRoot,"bad4"),default));
    RejectUpdate(()=>WindowsUpdatePackage.Extract(MakePackage("unexpected","extra.dll"),Path.Combine(updateTestRoot,"bad5"),default));
}
finally{Directory.Delete(updateTestRoot,true);}
Console.WriteLine("Windows update checksum and archive validation tests passed.");


byte[] FlvTag(byte type, uint ts, byte[] payload)
{
    var raw = new byte[payload.Length+15];
    raw[0] = type; raw[1]=(byte)(payload.Length>>16); raw[2]=(byte)(payload.Length>>8); raw[3]=(byte)payload.Length;
    raw[4]=(byte)(ts>>16); raw[5]=(byte)(ts>>8); raw[6]=(byte)ts; raw[7]=(byte)(ts>>24);
    payload.CopyTo(raw,11);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(raw.Length-4),(uint)(payload.Length+11));
    return raw;
}
byte[] flvHeader = [70,76,86,1,5,0,0,0,9,0,0,0,0];
byte[] avc = FlvTag(9,100,[0x17,0,0,0,0,1]);
byte[] aac = FlvTag(8,100,[0xaf,0,0x12,0x10]);
byte[] interframe = FlvTag(9,120,[0x27,1,0,0,0,2]);
byte[] keyframe = FlvTag(9,150,[0x17,1,0,0,0,3]);
using var flvBytes = new MemoryStream(flvHeader.Concat(avc).Concat(aac).Concat(interframe).Concat(keyframe).ToArray());
var flvReader = await FlvStream.OpenAsync(flvBytes,default);
Check((await flvReader.ReadAsync(default))!.Raw.SequenceEqual(avc),"FLV AVC config framing.");
Check((await flvReader.ReadAsync(default))!.Raw.SequenceEqual(aac),"FLV AAC config framing.");
Check(!(await flvReader.ReadAsync(default))!.IsKeyframe,"Interframe cannot bootstrap reconnect.");
var recoveryKey = (await flvReader.ReadAsync(default))!;
Check(recoveryKey.IsKeyframe && recoveryKey.Timestamp==150,"Keyframe recognized.");
var boot = flvReader.Bootstrap(recoveryKey).ToArray();
Check(boot.Length==4 && boot[0].SequenceEqual(flvHeader),"Reconnect sends header and both codec configs.");
using var recoveryBytes = new MemoryStream(boot.SelectMany(b=>b).ToArray());
var recoveryReader = await FlvStream.OpenAsync(recoveryBytes,default);
Check((await recoveryReader.ReadAsync(default))!.Timestamp==0 && (await recoveryReader.ReadAsync(default))!.Timestamp==0 &&
    (await recoveryReader.ReadAsync(default))!.IsKeyframe,"Bootstrap timestamps reset and begin at keyframe.");
Check(await recoveryReader.ReadAsync(default)==null,"Clean FLV end.");
var malformedTag = (byte[])keyframe.Clone(); malformedTag[^1] ^= 1;
using var malformedFlv = new MemoryStream(flvHeader.Concat(malformedTag).ToArray());
var malformedReader = await FlvStream.OpenAsync(malformedFlv,default);
try { await malformedReader.ReadAsync(default); throw new Exception("Malformed FLV accepted."); }
catch (InvalidDataException) {}
Check(Enumerable.Range(1,PublisherRetry.MaxRetries).Select(i=>PublisherRetry.Delay(i).TotalSeconds).SequenceEqual(new double[]{1,2,4,8}),"Bounded retry delays.");
Console.WriteLine("FLV recovery framing and retry policy smoke tests passed.");

    
// Exercise the in-process muxer against the existing FLV reader and reconnect logic.
byte[] nativeSps = [0x67, 0x42, 0x00, 0x1e, 0x80];
byte[] nativePps = [0x68, 0xce, 0x06];
var nativeVideoConfig = NativeFlvMuxer.AvcConfig(nativeSps,nativePps);
var nativeAudioConfig = NativeFlvMuxer.AacConfig();
uint nativeDts = 0x01020304;
var nativeKey = NativeFlvMuxer.AvcAccessUnit(new byte[][] { [0x06, 0x80], [0x65, 0x88, 0x80] },nativeDts,-2);
var nativeDelta = NativeFlvMuxer.AvcAccessUnit(new byte[][] { [0x41, 0x80] },nativeDts+33,3);
var nativeAudio = NativeFlvMuxer.AacAccessUnit(new byte[] { 0x21, 0x10 },nativeDts+21);
Check(NativeFlvMuxer.Header().SequenceEqual(flvHeader)&&NativeFlvMuxer.Header(false)[4]==1,"Native mux header flags.");
Check(nativeVideoConfig.Raw.Skip(11).Take(24).SequenceEqual(new byte[] {
    0x17,0,0,0,0,1,0x42,0,0x1e,0xff,0xe1,0,5,0x67,0x42,0,0x1e,0x80,1,0,3,0x68,0xce,0x06
}),"Native AVC decoder configuration bytes.");
Check(nativeAudioConfig.Raw.Skip(11).Take(4).SequenceEqual(new byte[] {0xaf,0,0x11,0x90}),"AAC-LC 48 kHz stereo configuration.");
Check(nativeKey.Raw.Skip(11).Take(18).SequenceEqual(new byte[] {
    0x17,1,0xff,0xff,0xfe,0,0,0,2,0x06,0x80,0,0,0,3,0x65,0x88,0x80
}),"Native AVC NAL lengths and signed composition timestamp.");
Check(nativeDelta.Raw.Skip(13).Take(3).SequenceEqual(new byte[] {0,0,3}),"Positive composition timestamp.");
Check(nativeAudio.Raw.Skip(11).Take(4).SequenceEqual(new byte[] {0xaf,1,0x21,0x10}),"Raw AAC frame.");
using var nativeFlv = new MemoryStream(NativeFlvMuxer.Header().Concat(nativeVideoConfig.Raw).Concat(nativeAudioConfig.Raw)
    .Concat(nativeKey.Raw).Concat(nativeAudio.Raw).Concat(nativeDelta.Raw).ToArray());
var nativeReader = await FlvStream.OpenAsync(nativeFlv,default);
Check((await nativeReader.ReadAsync(default))!.Raw.SequenceEqual(nativeVideoConfig.Raw),"Native AVC config accepted.");
Check((await nativeReader.ReadAsync(default))!.Raw.SequenceEqual(nativeAudioConfig.Raw),"Native AAC config accepted.");
var nativeReadKey = (await nativeReader.ReadAsync(default))!;
Check(nativeReadKey.IsKeyframe&&nativeReadKey.Timestamp==nativeDts,"Native IDR and extended timestamp.");
Check(nativeReader.Bootstrap(nativeReadKey).Count()==4,"Native stream supports existing reconnect bootstrap.");
Check((await nativeReader.ReadAsync(default))!.Raw.SequenceEqual(nativeAudio.Raw),"Native AAC frame accepted.");
Check(!(await nativeReader.ReadAsync(default))!.IsKeyframe&&await nativeReader.ReadAsync(default)==null,"Native delta frame and clean end.");
Reject(()=>NativeFlvMuxer.AvcConfig(new byte[] {0,0,0,1},nativePps));
Reject(()=>NativeFlvMuxer.AvcAccessUnit(new byte[][] { [0x67, 0x80] },0));
Reject(()=>NativeFlvMuxer.AvcAccessUnit(new byte[][] { [0x65, 0x80], [0x41, 0x80] },0));
Reject(()=>NativeFlvMuxer.AvcAccessUnit(new byte[][] { [0x65, 0x80] },0,8388608));
Reject(()=>NativeFlvMuxer.AacAccessUnit(Array.Empty<byte>(),0));
Reject(()=>NativeFlvMuxer.AacAccessUnit(new byte[FlvStream.MaxTagSize],0));
Console.WriteLine("Native FLV framing tests passed.");

var mediaClock = new NativeMediaClock(100000,10000000);
Check(mediaClock.VideoMilliseconds(100000+333333)==33,"Shared media clock video origin.");
Check(mediaClock.AudioMilliseconds(100000+100000,48000)==1010,"Audio offset and exact sample counting.");
Check(mediaClock.AudioMilliseconds(100000,48000L*3600)==3600000,"No cumulative audio timestamp rounding.");
Reject(()=>mediaClock.VideoMilliseconds(99999));
var interleave = new NativePacketInterleaver();
FlvPacket V(uint t,bool key=false)=>NativeFlvMuxer.AvcAccessUnit(new byte[][] { [key?(byte)0x65:(byte)0x41,0x80] },t);
FlvPacket A(uint t)=>NativeFlvMuxer.AacAccessUnit(new byte[]{0x21,0x10},t);
Check(interleave.Offer(V(0,true)).Count==0,"Wait for initial audio watermark.");
Check(interleave.Offer(A(0)).Select(p=>p.Type).SequenceEqual(new byte[]{9,8}),"Initial packets ordered.");
Check(interleave.Offer(V(33)).Count==0,"Hold leading video until audio catches up.");
Check(interleave.Offer(A(21)).Single().Timestamp==21,"Earlier audio released first.");
Check(interleave.Offer(A(42)).Single().Timestamp==33,"Video released once audio advances.");
Check(interleave.CompleteTrack(9).Single().Timestamp==42&&interleave.PendingBytes==0,"Normal video EOF flushes audio.");
var videoOnly = new NativePacketInterleaver(false);
Check(videoOnly.Offer(V(0,true)).Single().IsKeyframe,"Video-only does not wait for audio.");
void RejectInterleave(Action run)
{
    try { run(); } catch(InvalidOperationException) { return; }
    throw new Exception("Invalid native interleave accepted.");
}
RejectInterleave(()=>new NativePacketInterleaver().Offer(V(0)));
videoOnly.Offer(V(10000,true));
RejectInterleave(()=>videoOnly.Offer(V(1)));
var tinyInterleave = new NativePacketInterleaver(maxPackets:1);
tinyInterleave.Offer(V(0,true));
RejectInterleave(()=>tinyInterleave.Offer(V(33)));
Check(tinyInterleave.PendingPackets==0&&tinyInterleave.PendingBytes==0,"Overflow clears pending media.");
RejectInterleave(()=>tinyInterleave.Offer(A(0)));
var skewInterleave = new NativePacketInterleaver(maxSkewMilliseconds:100);
RejectInterleave(()=>skewInterleave.Offer(V(101,true)));
Console.WriteLine("Native media clock and DTS interleaving tests passed.");
var annex = NativeAnnexB.Parse(new byte[]{0,0,0,1,0x67,0x42,0x80,0,0,1,0x68,0x80,0,0,0,1,0x65,0x88,0x80,0,0});
Check(annex.Length==3&&annex[0].SequenceEqual(new byte[]{0x67,0x42,0x80})&&annex[2].SequenceEqual(new byte[]{0x65,0x88,0x80}),"Native Annex B mixed start codes and trailing padding.");
Reject(()=>NativeAnnexB.Parse(new byte[]{0,0,1,0,0,1,0x65}));
Reject(()=>NativeAnnexB.Parse(new byte[]{1,2,3,4}));




var cellularPlan = BandwidthPlan.Estimate(2,1,5840,160,true,false);
Check(cellularPlan.PcUplinkMbps==12 && cellularPlan.CellularUplinkMbps==18 && cellularPlan.EncodedFeeds==2,"Phone fanout saves duplicate PC traffic only.");
Check(Math.Abs(cellularPlan.SuggestedCellularMbps-23.4)<.001,"Bandwidth headroom.");
var directPlan = BandwidthPlan.Estimate(2,1,5840,160,false,false);
Check(directPlan.PcUplinkMbps==18 && directPlan.CellularUplinkMbps==0,"Direct publishing aggregate.");
var compatibilityPlan = BandwidthPlan.Estimate(3,0,5840,160,false,true);
Check(compatibilityPlan.PcUplinkMbps==18 && compatibilityPlan.CellularUplinkMbps==18,"Compatibility tunnel does not deduplicate.");
Reject(()=>BandwidthPlan.Estimate(17,0,6000,160,true,false));
Console.WriteLine("Bandwidth planning smoke tests passed.");

var qrNonce = new string('a',64);
var qrResponse = $"{PhonePairing.ResponseProtocol}\n{qrNonce}\n{payload}";
var phonePeer = System.Net.IPAddress.Parse("192.168.43.1");
Check(PhonePairing.TryParseResponse(qrResponse,qrNonce,phonePeer,out var qrAddress,out var qrPin,out var qrToken) &&
    qrAddress==pairAddress && qrPin==pairPin && qrToken==pairToken,"QR response returns existing validated relay details.");
foreach (var invalid in new[] { qrResponse.Replace(qrNonce,new string('b',64)),qrResponse.Replace(PhonePairing.ResponseProtocol,"camrelay/pair/1"),qrResponse.Replace("9443","443"),qrResponse+"\nextra" })
    Check(!PhonePairing.TryParseResponse(invalid,qrNonce,phonePeer,out _,out _,out _),"Reject invalid QR pairing response.");
Check(!PhonePairing.TryParseResponse(qrResponse,qrNonce,System.Net.IPAddress.Parse("192.168.43.2"),out _,out _,out _),"Reject claimed phone IP not matching socket peer.");
Check(!PhonePairing.TryParseResponse(qrResponse,qrNonce,System.Net.IPAddress.Loopback,out _,out _,out _),"Reject nonlocal or loopback relay identity.");
Console.WriteLine("QR pairing response validation smoke tests passed.");

var migrationBase = new StreamingProfile(1,"obs","h264_nvenc",4500,60,"",Array.Empty<ProfileOutput>());
var obsIni = "[Output]\nMode=Simple\n[Video]\nFPSType=0\nFPSCommon=30\nOutputCX=1080\nOutputCY=1920\n[SimpleOutput]\nVBitrate=6000\nStreamEncoder=x264\n";
var obsService = """{"settings":{"server":"rtmps://a.rtmps.youtube.com/live2","key":"DO-NOT-IMPORT-KEY","password":"DO-NOT-IMPORT-PASS"}}""";
var obsMigration=ExternalProfile.Obs(obsIni,obsService,null,migrationBase);
Check(obsMigration.Profile.Capture=="desktop" && obsMigration.Profile.BitrateKbps==6000 && obsMigration.Profile.Fps==30 && obsMigration.Profile.Encoder=="libx264","OBS simple output migration.");
Check(obsMigration.Profile.Outputs.Count==1 && obsMigration.Profile.Outputs[0].Vertical && !obsMigration.Profile.Outputs[0].Enabled,"Imported OBS destination requires explicit review.");
Check(!ProfileCodec.Encode(obsMigration.Profile).Contains("DO-NOT-IMPORT"),"External secrets excluded.");
var obsAdvanced=ExternalProfile.Obs("[Output]\nMode=Advanced\n[Video]\nFPSType=2\nFPSNum=30000\nFPSDen=1001\n[AdvOut]\nEncoder=obs_nvenc_h264_tex",null,"{\"bitrate\":7000}",migrationBase);
Check(obsAdvanced.Profile.BitrateKbps==7000 && obsAdvanced.Profile.Fps==60 && obsAdvanced.Profile.Encoder=="h264_nvenc","OBS advanced bitrate and unsupported FPS fallback.");
foreach(var unsafeServer in new[]{"rtmp://user:secret@example.com/live","rtmps://example.com/live/key","rtmp://example.com/live?key=secret","rtmp://example.com/unknownsecret","auto"})
{
    var j=System.Text.Json.JsonSerializer.Serialize(new {settings=new {server=unsafeServer}});
    Check(ExternalProfile.Obs(obsIni,j,null,migrationBase).Profile.Outputs.Count==0,"Reject possibly credential-bearing external endpoint.");
}
var meldJson="""{"session":{"scenes":[{"name":"Gameplay"}],"video":{"fps":30},"stream":{"bitrateKbps":5500,"encoder":"h264_nvenc"},"outputs":[{"server":"rtmps://a.rtmps.youtube.com/live2","orientation":"portrait","key":"SECRET"},{"server":"rtmp://example.com/live/secret"}]}}""";
var meldMigration=ExternalProfile.Meld(meldJson,migrationBase);
Check(meldMigration.Profile.Capture=="desktop" && meldMigration.Profile.BitrateKbps==5500 && meldMigration.Profile.Fps==30 && meldMigration.SceneCount==1 && meldMigration.Profile.Outputs.Count==1 && meldMigration.Profile.Outputs[0].Vertical,"Supported Meld JSON subset.");
Check(!ProfileCodec.Encode(meldMigration.Profile).Contains("SECRET"),"Meld secrets excluded.");
Check(!meldMigration.Profile.Outputs[0].Enabled,"Meld output requires review.");
Reject(()=>ExternalProfile.Meld("""{"scenes":[{"name":"Unsupported"}]}""",migrationBase));
Reject(()=>ExternalProfile.Meld("""{"sources":[],"scene_order":[],"outputs":[]}""",migrationBase));
Console.WriteLine("External profile migration tests passed.");

/* Exercise the same server certificate as the production Windows QR listener.
   This catches Schannel key acquisition failures that parser tests miss. */
async Task PairingTlsRoundTrip(bool correctPin)
{
    using var cert=PairingCertificate.Create(System.Net.IPAddress.Loopback);
    var expected=System.Security.Cryptography.SHA256.HashData(cert.RawData);
    if(!correctPin) expected[0]^=1;
    var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
    listener.Start();
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    try
    {
        async Task Server()
        {
            using var peer=await listener.AcceptTcpClientAsync(timeout.Token);
            using var stream=new System.Net.Security.SslStream(peer.GetStream(),false);
            await stream.AuthenticateAsServerAsync(new System.Net.Security.SslServerAuthenticationOptions {
                ServerCertificate=cert,
                EnabledSslProtocols=System.Security.Authentication.SslProtocols.Tls12|System.Security.Authentication.SslProtocols.Tls13
            },timeout.Token);
            await stream.WriteAsync(new byte[]{42},timeout.Token);
            await stream.FlushAsync(timeout.Token);
        }
        var server=Server();
        using var client=new System.Net.Sockets.TcpClient();
        await client.ConnectAsync(System.Net.IPAddress.Loopback,((System.Net.IPEndPoint)listener.LocalEndpoint).Port,timeout.Token);
        using var tls=new System.Net.Security.SslStream(client.GetStream(),false,(_,presented,_,_)=>PairingCertificate.Matches(presented,expected));
        bool accepted=false;
        try
        {
            await tls.AuthenticateAsClientAsync(RelayTls.Options(System.Net.IPAddress.Loopback),timeout.Token);
            var bytes=new byte[1];
            await tls.ReadExactlyAsync(bytes,timeout.Token);
            accepted=bytes[0]==42;
        }
        catch(System.Security.Authentication.AuthenticationException) when(!correctPin) {}
        finally
        {
            tls.Dispose();
            try {await server;} catch when(!correctPin) {}
        }
        Check(accepted==correctPin,"Pairing TLS must accept the exact certificate and reject a mismatched pin.");
    }
    finally { listener.Stop(); }
}
await PairingTlsRoundTrip(true);
await PairingTlsRoundTrip(false);
if(Environment.GetEnvironmentVariable("STREAM_SYS32_JSSE_TEST")=="1")await RelayInteropTests.Run();
Console.WriteLine("QR pairing TLS handshake and mismatched-pin tests passed.");
Check(CaptureDiagnostics.Classify("[dshow] Could not find audio only device with name PRIVATE_DEVICE")?.Contains("not found")==true,"Classifies missing capture audio.");
Check(CaptureDiagnostics.Classify("Error parsing a filter description around: PRIVATE_FILTER")?.Contains("PRIVATE_FILTER")==false,"Filter diagnostic never exposes input data.");
Check(CaptureDiagnostics.Classify("rtmps://example.test/live/PRIVATE_KEY")==null,"Unclassified raw URLs are not logged.");
Check(CaptureInputOptions.Queue(false,128).Length==0,"Unsupported input queue omitted.");
Check(CaptureInputOptions.Queue(true,2).SequenceEqual(new[]{"-thread_queue_size","2"}),"Supported input queue emitted.");
Check(!CaptureInputOptions.RawVideo(false,2,32,32,30,"bgr0","tcp://127.0.0.1:1234").Contains("-thread_queue_size"),"Selected apps use safe input arguments.");
Check(MicrophoneMix.GainCommand(true,6)=="volume@micgain volume 6dB"&&MicrophoneMix.MuteCommand(true)=="volume@microphone volume 0","Gain and mute target different filters.");
Check(!MicrophoneMix.ValidGain(21)&&!MicrophoneMix.ValidGain(-31),"Gain range validation.");
var ptt=new PushToTalkGate();
Check(!ptt.Observe(true,false)&&!ptt.Observe(true,true),"PTT held at startup must remain silent.");
Check(!ptt.Observe(false,true)&&ptt.Observe(true,true)&&ptt.IsOpen,"PTT opens only on a new hold.");
long bufferedPttRevision=ptt.Revision;
Check(!ptt.Observe(false,true)&&!ptt.IsOpen,"Release closes PTT.");
Check(ptt.Revision!=bufferedPttRevision,"PTT release invalidates buffered GPU microphone audio.");
Check(ptt.Observe(true,true),"PTT supports repeated presses.");
Check(ptt.Revision!=bufferedPttRevision,"A new press cannot authorize PCM from a previous hold.");
long heldRevision=ptt.Revision;Check(ptt.Observe(true,true)&&ptt.Revision==heldRevision,"Unchanged PTT state preserves its epoch.");
ptt.SetArmed(false);
Check(!ptt.IsOpen&&!ptt.Observe(true,true),"Disarming silences immediately.");
ptt.SetArmed(true);
Check(!ptt.Observe(true,true)&&!ptt.Observe(false,true)&&ptt.Observe(true,true),"Rearm requires release and fresh press.");
Check(!ptt.Observe(true,false)&&!ptt.Observe(true,true),"Loss of readiness closes and requires release.");
Check(PushToTalkGate.ValidKey(PushToTalkGate.DefaultKey)&&!PushToTalkGate.ValidKey(0),"PTT key validation.");
var mouseBindings=new[]{(Vk:0x01,Label:"Mouse 1 (left)"),(Vk:0x02,Label:"Mouse 2 (right)"),(Vk:0x04,Label:"Mouse 3 (middle)"),(Vk:0x05,Label:"Mouse 4 (X1)"),(Vk:0x06,Label:"Mouse 5 (X2)")};
foreach(var binding in mouseBindings)
{
    Check(PushToTalkGate.IsMouseButton(binding.Vk)&&PushToTalkGate.ValidKey(binding.Vk)&&PushToTalkGate.KeyLabel(binding.Vk)==binding.Label,"Mouse PTT binding and label.");
    var mouseGate=new PushToTalkGate();
    Check(!mouseGate.Observe(true,true)&&!mouseGate.Observe(false,true)&&mouseGate.Observe(true,true)&&!mouseGate.Observe(false,true),"Mouse PTT must require a new hold and mute on release.");
}
Check(!PushToTalkGate.ValidKey(0x03)&&!PushToTalkGate.ValidKey(0x07),"Reject unsupported mouse virtual keys.");
Check(PushToTalkGate.PhysicalMouseKey(1,true)==2&&PushToTalkGate.PhysicalMouseKey(2,true)==1&&PushToTalkGate.PhysicalMouseKey(5,true)==5&&PushToTalkGate.PhysicalMouseKey(1,false)==1,"Preserve physical mouse identity when Windows swaps primary buttons.");
Check(PushToTalkGate.KeyLabel(0x77)=="F8"&&PushToTalkGate.KeyLabel(0x56)=="V","Existing keyboard bindings preserved.");
var sample=new byte[]{42,43,44,45};
Check(!ptt.FilterBlock(sample,true,true,true)&&sample.All(b=>b==0),"Unarmed startup hold filters PCM to silence.");
ptt.Observe(false,true);
sample=new byte[]{42,43,44,45};
Check(ptt.FilterBlock(sample,ptt.Observe(true,true),true,true)&&sample.SequenceEqual(new byte[]{42,43,44,45}),"Held key passes unchanged PCM.");
Check(!ptt.FilterBlock(sample,true,false,true)&&sample.All(b=>b==0),"Release silences a partially authorized block.");
sample=new byte[]{42,43,44,45};
Check(!ptt.FilterBlock(sample,false,true,true)&&sample.All(b=>b==0),"New press must not open a block begun before the press.");
ptt.SetArmed(false);
sample=new byte[]{42,43,44,45};
Check(!ptt.FilterBlock(sample,true,true,true)&&sample.All(b=>b==0),"Disarm overrides a pending block.");
Check(MicrophoneMix.BuildMixer(-1,0,false,true,1).Contains("volume@gamegain=0dB"),"Game-only mixer.");
Check(GpuVideoPipeline.Size(false,720)==(1280,720)&&GpuVideoPipeline.Size(true,720)==(720,1280),"720p orientations.");
Check(!GpuVideoPipeline.DesktopEligible(true,false,true,false,1,1920,1080,720)&&!GpuVideoPipeline.DesktopEligible(false,false,true,false,2,1920,1080,720),"No desktop GPU path for selected apps or ambiguous monitor.");
Check(GpuVideoPipeline.Candidates("h264_nvenc",true,true,false).First()==VideoPipeline.DesktopD3D11Scale&&GpuVideoPipeline.Candidates("libx264",true,true,true).SequenceEqual(new[]{VideoPipeline.Compatible}),"GPU path selection.");
Check(!CaptureEncoding.Output("h264_nvenc",30,4500,true).Contains("-pix_fmt"),"Hardware frames must not force a software pixel format.");
Check(EncoderCompatibility.Candidates("auto").SequenceEqual(new[]{"h264_nvenc","h264_amf","h264_qsv","libx264"}),"Automatic encoder order.");
Check(EncoderCompatibility.Candidates("h264_nvenc").SequenceEqual(new[]{"h264_nvenc"}),"Explicit encoder never changes type.");
Check(EncoderCompatibility.RequiresOlderNvenc("Driver does not support the required nvenc API version"),"NVENC API mismatch recognized.");
Check(CaptureEncoding.PixelFormat("h264_amf")=="nv12"&&CaptureEncoding.PixelFormat("h264_nvenc")=="nv12","Hardware output pixel format.");
Check(CaptureEncoding.Output("libx264",30,5500).Contains("no_duration_filesize"),"Non-seekable FLV metadata flags.");
var redacted=CaptureDiagnostics.RedactDetail("Input error PRIVATE_DEVICE rtmps://example.test/live/PRIVATE_KEY",new[]{"PRIVATE_DEVICE","PRIVATE_KEY"});
Check(!redacted.Contains("PRIVATE_DEVICE")&&!redacted.Contains("PRIVATE_KEY")&&!redacted.Contains("example.test"),"Capture details remove known secrets and URLs.");
Check(!RelayTls.Options(System.Net.IPAddress.Loopback).AllowTlsResume,"Phone connections must perform fresh certificate authentication.");

Check(RelayTls.Options(System.Net.IPAddress.Parse("192.168.43.1")).TargetHost=="192.168.43.1","Relay uses actual IP as TLS target.");
Check(RelayTls.Options(System.Net.IPAddress.Loopback).EnabledSslProtocols==(System.Security.Authentication.SslProtocols.Tls12|System.Security.Authentication.SslProtocols.Tls13),"Consistent secure relay TLS protocol negotiation.");

Check(YouTubeOAuth.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")=="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM","OAuth RFC 7636 S256 test vector.");
var oauthCallback=YouTubeOAuth.ParseCallback("/?state=test&code=abc%2Bdef","test");
Check(oauthCallback.ValidState&&oauthCallback.Code=="abc+def"&&!oauthCallback.Error,"OAuth validates state and decodes authorization code.");
Check(!YouTubeOAuth.ParseCallback("/?code=x&state=bad","test").ValidState,"OAuth rejects invalid state.");
Check(!YouTubeOAuth.ParseCallback("/?state=test&state=bad&code=x","test").ValidState,"OAuth rejects duplicate state.");
Check(!YouTubeOAuth.ParseCallback("/evil?state=test&code=x","test").ValidState,"OAuth rejects other callback path.");
Check(YouTubeOAuth.ParseCallback("/?state=test&error=access_denied","test").Error,"OAuth recognizes denied consent.");
var oauthConfig=YouTubeClientConfig.Parse("""{"installed":{"client_id":"test.apps.googleusercontent.com","client_secret":"test-secret","token_uri":"https://evil.example/token"}}""");
Check(oauthConfig.ClientId=="test.apps.googleusercontent.com","OAuth accepts desktop client configuration; endpoints are fixed.");
Reject(()=>YouTubeClientConfig.Parse("""{"web":{"client_id":"test.apps.googleusercontent.com"}}"""));
Check(YouTubeOAuth.SafeIngest("rtmps://a.rtmps.youtube.com/live2"),"OAuth allows clean YouTube RTMPS endpoint.");
foreach(var bad in new[]{"rtmp://a.rtmps.youtube.com/live2","rtmps://a.rtmps.youtube.com.evil.example/live2","rtmps://a.rtmps.youtube.com/live2/secret","rtmps://a.rtmps.youtube.com/live2?key=secret","rtmps://a.rtmps.youtube.com:1935/live2"})
    Check(!YouTubeOAuth.SafeIngest(bad),"OAuth rejects unsafe ingest endpoint.");
Console.WriteLine("YouTube OAuth PKCE, callback and ingest validation passed.");

Check(PlatformOAuth.TwitchRedirect!=PlatformOAuth.KickRedirect,"Provider callbacks must use different ports.");
Check(PlatformOAuth.SafeIngest("rtmps://ingest.global-contribute.live-video.net/app",false),"Twitch secure ingest.");
Check(PlatformOAuth.SafeIngest("rtmps://fa723fc1b171.global-contribute.live-video.net:443/app",true),"Kick per-channel secure ingest.");
Check(PlatformOAuth.SafeIngest("rtmps://stream.kick.com/1234567890",true),"Kick documented stream URL.");
foreach(var unsafeUrl in new[]{"rtmp://ingest.global-contribute.live-video.net/app","rtmps://ingest.global-contribute.live-video.net.evil.example/app","rtmps://user@ingest.global-contribute.live-video.net/app","rtmps://ingest.global-contribute.live-video.net/app?key=x","rtmps://ingest.global-contribute.live-video.net:1935/app","rtmps://127.0.0.1/app","rtmps://ingest.global-contribute.live-video.net/app/key","rtmps://fa723fc1b171.global-contribute.live-video.net:444/app"})
    Check(!PlatformOAuth.SafeIngest(unsafeUrl,false)&&!PlatformOAuth.SafeIngest(unsafeUrl,true),"Reject unsafe platform ingest.");
Check(!PlatformOAuth.SafeIngest("rtmps://fa723fc1b171.global-contribute.live-video.net/app",false),"Twitch imports cannot use Kick channel endpoints.");
Console.WriteLine("Platform OAuth endpoint validation passed.");

Check(KickDirectChat.ValidRoom("123456")&&!KickDirectChat.ValidRoom("0")&&!KickDirectChat.ValidRoom("12.v2")&&!KickDirectChat.ValidRoom("1\n"),"Direct room validates numeric IDs.");
Check(KickDirectChat.ValidSlug("test-channel")&&!KickDirectChat.ValidSlug("../private"),"Direct lookup validates channel slugs.");
string kickChannel=KickDirectChat.Channel("123456");
var kickPayload=System.Text.Json.JsonSerializer.Serialize(new {id="chat-1",content="GG",sender=new {username="viewer"}});
using(var packet=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new {@event=@"App\Events\ChatMessageEvent",channel=kickChannel,data=kickPayload})))
{
    Check(KickDirectChat.TryParseMessage(packet.RootElement,kickChannel,out var line)&&line?.Author=="viewer"&&line.Text=="GG","Parse valid Pusher chat envelope.");
    Check(!KickDirectChat.TryParseMessage(packet.RootElement,KickDirectChat.Channel("999"),out _),"Ignore unrelated chatrooms.");
}
foreach(var malformed in new[]{"{}", "{\"event\":42}", System.Text.Json.JsonSerializer.Serialize(new {@event=@"App\Events\ChatMessageEvent",channel=kickChannel,data="bad json"}),System.Text.Json.JsonSerializer.Serialize(new {@event="pusher:ping",channel=kickChannel,data=kickPayload})})
{
    using var doc=System.Text.Json.JsonDocument.Parse(malformed);
    Check(!KickDirectChat.TryParseMessage(doc.RootElement,kickChannel,out _),"Ignore malformed/non-chat frames.");
}
Console.WriteLine("Kick direct chat validation and parsing passed.");

long recoveryClock=100;
await using(var media=new RecoveryMediaQueue(default,maxBytes:1024,maxTags:16,maxAgeMilliseconds:2500,clock:()=>recoveryClock))
{
    media.Offer(flvReader,recoveryKey);
    Check(media.Stats.Bytes==0,"Connecting queue discards media.");
    media.Ready();
    media.Offer(flvReader,new FlvPacket(interframe,9,120));
    Check(media.Stats.Bytes==0,"Recovery waits for an IDR.");
    media.Offer(flvReader,recoveryKey);
    Check(media.Stats.Tags==4,"Reconnect atomically bootstraps codec headers and keyframe.");
    recoveryClock+=2500;
    media.Offer(flvReader,new FlvPacket(interframe,9,160));
    Check(media.Token.IsCancellationRequested&&media.Stats.Bytes==0,"Stale queue cancels isolated attempt and frees bytes.");
}
await using(var tiny=new RecoveryMediaQueue(default,maxBytes:16))
{
    tiny.Ready();tiny.Offer(flvReader,recoveryKey);
    Check(tiny.Token.IsCancellationRequested&&tiny.Stats.Tags==0,"Oversize bootstrap aborts without partial FLV writes.");
}
await using(var healthy=new RecoveryMediaQueue(default))
{
    healthy.Ready();healthy.Offer(flvReader,recoveryKey);
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(2));
    await using var read=healthy.ReadAll(deadline.Token).GetAsyncEnumerator();
    Check(await read.MoveNextAsync()&&read.Current.SequenceEqual(flvHeader),"Fresh connection starts at FLV header.");
    Check(await read.MoveNextAsync()&&read.Current.Length==avc.Length,"Fresh connection has AVC config.");
    Check(!healthy.Token.IsCancellationRequested,"Other recovery queue remains independent.");
}
Check(RelayMetrics.TryParse("M 0 publishing 1024 20 100 22 4200 2 300",2,out int metricIndex,out var relayMetric)&&metricIndex==0&&relayMetric?.PeerAckAgeMilliseconds==300,"Relay telemetry validates expected fields.");
foreach(var badMetric in new[]{"M 2 publishing 0 0 0 0 0 0 -1","M 0 publishing 99999999 0 0 0 0 0 -1","M 0 nonsense 0 0 0 0 0 0 -1","M 0 publishing 0 0 0 -1 0 0 -1"})
    Check(!RelayMetrics.TryParse(badMetric,2,out _,out _),"Reject malformed relay metrics.");
var slowMetric=new RelayMetrics("publishing",1000000,150,1500,0,2800,0);
var healthyMetric=new RelayMetrics("publishing",100,1,100,0,4500,0);
var advisor=new RecoveryQualityAdvisor(4500);
for(int i=0;i<8;i++)advisor.Observe([slowMetric,healthyMetric]);
Check(advisor.RecommendedKbps==4500&&!advisor.ReadyToApply,"Isolated outage cannot lower shared bitrate.");
for(int i=0;i<5;i++)advisor.Observe([slowMetric,slowMetric]);
Check(advisor.ReadyToApply&&advisor.RecommendedKbps<4500&&advisor.RecommendedKbps>=500,"Sustained shared congestion recommends conservative rate.");
var restore=new RecoveryQualityAdvisor(2000,4500);
for(int i=0;i<90;i++)restore.Observe([healthyMetric,healthyMetric]);
Check(restore.ReadyToApply&&restore.RecommendedKbps==2200,"Stable recovery probes bitrate gradually.");
Console.WriteLine("Recovery queues, telemetry, and adaptive quality policy passed.");

var layouts=SceneLayouts.Default();
layouts.Validate();
Check(layouts.Horizontal.Width==1920&&layouts.Horizontal.Height==1080&&layouts.Vertical.Width==1080&&layouts.Vertical.Height==1920,"Fixed canvas dimensions.");
var screenLayer=layouts.Vertical.Layers[0] with {X=40,Y=360,Width=1000,Height=600,Crop=new(10,5,15,5)};
var pipLayer=layouts.Vertical.Layers[1] with {X=700,Y=1100,Width=320,Height=180,Visible=true};
string localFile=System.IO.Path.GetFullPath("synthetic.png");
var overlayLayer=new LayoutLayer(LayoutSource.Image,"Test asset",32,32,200,160,new(),localFile);
var verticalLayout=new SceneLayout(true,new[]{screenLayer,pipLayer,overlayLayer});
verticalLayout.Validate();
var graph=SceneComposition.Build(new[]{new LayoutFeed(layouts.Horizontal,new Dictionary<int,int>()),new LayoutFeed(verticalLayout,new Dictionary<int,int>{{2,4}})},2,3,12345);
Check(graph.Contains("pad=1080:1920:0:0:color=black")&&graph.Contains("pad=1920:1080:0:0:color=black")&&graph.Contains("overlay=x=40:y=360"),"Layer size and position do not change output canvas.");
Check(graph.Contains("overlay=x=700:y=1100")&&graph.Contains("overlay=x=32:y=32")&&graph.Contains("overlay@camera1=enable=0")&&graph.Contains("overlay@break1=enable=0"),"Layer ordering and legacy scene controls.");
Check(graph.Contains("[out0]")&&graph.Contains("[out1]")&&graph.Contains("cpip1")&&!graph.Contains("cpip0"),"Independent orientation camera visibility.");
Check(!graph.Contains(localFile),"Media file paths never appear in filter graph.");
Reject(()=> (screenLayer with {Width=1082}).Validate(1080,1920));
Reject(()=> (screenLayer with {Crop=new(60,0,40,0)}).Validate(1080,1920));
new SceneLayout(true,new[]{pipLayer,screenLayer}).Validate();
Reject(()=>new SceneLayout(true,new[]{pipLayer,pipLayer}).Validate());
Reject(()=>SceneComposition.Build(new[]{new LayoutFeed(verticalLayout,new Dictionary<int,int>())},2));
var hidden=screenLayer with {Visible=false};
Check(LayoutFilters.Background(1080,1920).Contains("drawbox"),"Hidden display is rendered as black rather than leaking capture.");
Console.WriteLine("Scene layout validation and compositor graph passed.");

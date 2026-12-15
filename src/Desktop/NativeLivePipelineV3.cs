using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed record NativeOutputSpec(int Port,bool Vertical,NativeRateControl Rate);
internal sealed record NativeVideoSample(int Group,double Fps,int TargetFps,int Misses,int Skipped,int Repeated,int Slates,double EncodeMs,double MaxEncodeMs,double Gpu,double Encoder);

internal sealed partial class NativeEngineModule
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int SlateCall(IntPtr source);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int LayoutCall(IntPtr source,float x,float y,float w,float h,float sx,float sy,float sw,float sh);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int MemoryCall(IntPtr source,out ulong usage,out ulong budget);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int EncodeExCall(IntPtr encoder,int idr,[Out]byte[] output,int capacity,out int length,out int stage,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int BitrateCall(IntPtr encoder,int kbps,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int LayerCall(IntPtr source,int index,[In]byte[] bytes,int sw,int sh,int length,float x,float y,float w,float h,float sx,float sy,float cw,float ch);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int SceneCall(IntPtr source,int scene);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int PreviewCall(IntPtr source,[Out]byte[] bytes,int length);

    internal void RunV3Video(CaptureConfig config,NativeOutputSpec spec,int index,AppWindowCapture.Approval? approval,
        Task<AppWindowIdentity> chosen,TaskCompletionSource<bool> warm,Task<long> commonOrigin,TaskCompletionSource<NativeVideoStart> started,
        Action<FlvPacket> emit,Action<string> state,Action<string> status,NativeSceneControl? scenes,StreamPreview preview,NativeCameraMailbox? camera,Func<bool> takeIdr,Action<NativeVideoSample> sample,CancellationToken ct)
    {
        var (w,h)=GpuVideoPipeline.Size(spec.Vertical,config.OutputHeight);
        bool monitorMode=config.ApprovedApps==null;
        var openCapture=Export<TextureCaptureOpen>(MultiVendor?(monitorMode?"ss32_gpu_monitor_open_auto":"ss32_gpu_texture_open_auto"):(monitorMode?"ss32_gpu_monitor_open":"ss32_gpu_texture_open"));
        bool v4=config.NativeEngine?.Version is "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
        // Extended repeat is limited to the approved, camera-free composed target.
        bool extended=RecomposeEngine||ResilientEngine&&camera==null;
        int freshnessLimit=BufferedAudioEngine?500:extended?350:180;
        var invalidate=RecomposeEngine?Export<SlateCall>("ss32_gpu_texture_invalidate"):null;
        var readTexture=Export<TextureRead>(RecomposeEngine?"ss32_gpu_texture_recompose":extended?"ss32_gpu_texture_read_bounded":v4?"ss32_gpu_texture_read_ex":"ss32_gpu_texture_read");
        var layerUpload=v4?Export<LayerCall>("ss32_gpu_texture_layer"):null;
        var screenZ=v4?Export<SceneCall>("ss32_gpu_texture_screen_z"):null;
        var sceneRender=v4?Export<SceneCall>("ss32_gpu_texture_scene"):null;
        var previewRead=v4?Export<PreviewCall>("ss32_gpu_texture_preview"):null;
        var clear=Export<SlateCall>("ss32_gpu_texture_slate");
        var layout=Export<LayoutCall>("ss32_gpu_texture_layout");
        var memory=Export<MemoryCall>("ss32_gpu_texture_memory");
        var openEncoder=Export<TextureEncoderOpen>(MultiVendor?(config.NativeAsync?"ss32_encoder_texture_open_async":"ss32_encoder_texture_open"):(config.NativeAsync?"ss32_nvenc_texture_open_async":"ss32_nvenc_texture_open"));
        var encode=Export<EncodeExCall>(MultiVendor?"ss32_encoder_texture_frame":"ss32_nvenc_texture_frame_ex");
        var reconfigure=Export<BitrateCall>(MultiVendor?"ss32_encoder_texture_bitrate":"ss32_nvenc_texture_bitrate");
        var closeEncoder=Export<CloseCall>(MultiVendor?"ss32_encoder_texture_close":"ss32_nvenc_texture_close");
        IntPtr source=IntPtr.Zero,encoder=IntPtr.Zero;
        var encoded=new byte[4*1024*1024];
        using var pacer=new NativeFramePacer(ResilientEngine);
        using var telemetry=index==0&&(!MultiVendor||Export<IntCall>("ss32_gpu_preferred_vendor")()==0x10de)?new NativeGpuTelemetry():null;
        var cadence=new NativeAdaptiveCadence(config.Fps);
        long startup=Stopwatch.GetTimestamp(),lastReport=startup,lastFresh=0,origin=0,bytes=0;
        int stage=0,error=0,frames=0,misses=0,late=0,slates=0,discarded=0,repeated=0;
        long lastPreview=0;bool previewFailed=false;byte[]? previewPixels=null;
        double elapsed=0,max=0,maxAge=0;
        int? previousScene=null;bool forceIdr=true,needFresh=true,wasApproved=false;
        uint? previous=null;byte[]? sps=null,pps=null;
        int cameraUploads=0;double cameraUploadMs=0,cameraUploadMax=0;
        Action? updateCamera=null;bool cameraLayerFresh=false;long cameraSeen=0;int cameraSlot=-1;byte[]? cameraPixels=null,cameraMask=null;
        SceneRasterWorker? raster=null;
        int slotTenMode=1;long customRevision=-1;var textUploads=new List<Action>();
        NativeSceneMedia.Animation? animation=null;Action<int>? uploadAnimation=null;int animationFrame=-1;
        try
        {
            var id=chosen.WaitAsync(ct).GetAwaiter().GetResult();
            IntPtr monitor=monitorMode?config.Display!.ResolveHandle():IntPtr.Zero;
            if(monitorMode&&monitor==IntPtr.Zero)throw new IOException("Selected monitor no longer exists.");
            bool Approved()=>monitorMode?config.Display!.Matches(monitor):AppWindowCapture.Foreground(approval!)==id;
            stage=1;source=openCapture(monitorMode?monitor:new IntPtr(id.Handle),w,h,config.BorderlessCapture?1:0);
            NativeDiagnosticLog.Write("native.source.mode",index,monitorMode?1:0,config.NativeAsync?1:0);
            if(source==IntPtr.Zero){error=Error();throw new IOException("Native GPU capture initialization failed.");}
            var liveFilters=config.LiveEnhancement;
            var applyFilter=liveFilters!=null||config.Enhancement!=null?Export<VideoFilterCall>("ss32_gpu_texture_filters"):null;
            long filterRevision=0;
            if(config.Enhancement is {} filter)
            {
                stage=18;var apply=applyFilter!;
                if(apply(source,filter.Scale,filter.Sharpen,filter.Brightness,filter.Contrast,filter.Saturation)!=1){error=Error();throw new IOException("Native video enhancement initialization failed.");}
                NativeDiagnosticLog.Write("native.video.filters",index,filter.Scale,filter.Sharpen,filter.Brightness,filter.Contrast,filter.Saturation);
            }
            NativeDiagnosticLog.Write("native.group.capture.ready",index,w,h,Stopwatch.GetElapsedTime(startup).TotalMilliseconds,pacer.HighResolution?1:0);
            void UploadPixels(int slot,byte[] pixels,int width,int height,float x,float y,float dw,float dh,float sx,float sy,float cw,float ch)
            {
                stage=16;
                if(layerUpload==null||layerUpload(source,slot,pixels,width,height,pixels.Length,x,y,dw,dh,sx,sy,cw,ch)!=1){error=Error();throw new IOException("Native GPU image upload failed.");}
            }
            void Upload(int slot,string path,float x,float y,float dw,float dh,float sx,float sy,float cw,float ch)
            {
                var image=NativeSceneMedia.Decode(path);
                try{UploadPixels(slot,image.Pixels,image.Width,image.Height,x,y,dw,dh,sx,sy,cw,ch);
                    NativeDiagnosticLog.Write("native.layer.upload",index,slot,image.Width,image.Height,image.Pixels.Length);}
                finally{Array.Clear(image.Pixels);}
            }
            if(v4)
            {
                if(config.BreakImage!=null)Upload(10,config.BreakImage,0,0,1,1,0,0,1,1);
                if(config.EndingImage!=null)Upload(11,config.EndingImage,0,0,1,1,0,0,1,1);
                if(config.CustomScenes is {Count:>0}||config.Layouts?.For(spec.Vertical).Layers.Any(l=>l.Visible&&(l.Source is LayoutSource.Text or LayoutSource.DynamicImage or LayoutSource.Browser))==true)
                    raster=new SceneRasterWorker(config,spec.Vertical,index,ct);
            }
            if(config.Layouts!=null)
            {
                var scene=config.Layouts.For(spec.Vertical);scene.Validate();
                var layer=scene.Layers.Single(x=>x.Source==LayoutSource.Screen);
                if(!layer.Visible||scene.Layers.Any(x=>x.Visible&&x.Source!=LayoutSource.Screen&&(!v4||x.Source is not (LayoutSource.Image or LayoutSource.Gif or LayoutSource.Text or LayoutSource.DynamicImage or LayoutSource.Browser)&&!(config.NativeEngine?.Version is ("0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8")&&x.Source==LayoutSource.Camera))))throw new IOException("Unsupported native layout.");
                var c=layer.Crop;
                if(layout(source,(float)layer.X/scene.Width,(float)layer.Y/scene.Height,(float)layer.Width/scene.Width,(float)layer.Height/scene.Height,
                    c.Left/100f,c.Top/100f,(100-c.Left-c.Right)/100f,(100-c.Top-c.Bottom)/100f)!=1)throw new IOException("Native GPU layout rejected.");
                if(v4)for(int z=0;z<scene.Layers.Count;z++)
                {
                    var item=scene.Layers[z];if(item.Source==LayoutSource.Screen){if(screenZ!(source,z)!=1)throw new IOException("Native screen ordering rejected.");continue;}
                    if(!item.Visible)continue;var crop=item.Crop;
                    if(item.Source==LayoutSource.Camera)
                    {
                        if(camera==null)continue;
                        if(cameraSlot>=0)throw new IOException("Only one native camera layer is supported.");
                        cameraSlot=z;int slot=z;cameraPixels=new byte[NativeCameraMailbox.Bytes];cameraMask=new byte[NativeCameraMailbox.MaskBytes];
                        var shape=item.CameraRoundness>0?CameraLayerMask.Create(crop,item.CameraRoundness):null;
                        var shaped=shape==null?null:new byte[NativeCameraMailbox.MaskBytes];
                        if(shape!=null&&config.CameraBackground==CameraEffect.Blur)throw new IOException("Rounded camera with background blur is not supported by this native engine.");
                        var fx=config.CameraBackground==CameraEffect.None&&shape==null?null:Export<CameraLayerCall>("ss32_gpu_camera_layer");
                        updateCamera=()=>{
                            if(!camera.Copy(cameraPixels,cameraMask,ref cameraSeen,out bool changed))
                            {
                                if(cameraLayerFresh){if(Export<SceneCall>("ss32_gpu_texture_layer_clear")(source,slot)!=1)throw new IOException("Native camera layer clear failed.");cameraLayerFresh=false;if(!RecomposeEngine)needFresh=true;NativeDiagnosticLog.Write("native.camera.stale",index);status($"Native camera frame stale; camera layer cleared on encoder group {index+1}.");}
                                cameraSeen=0;return;
                            }
                            if(!changed&&cameraLayerFresh)return;
                            long begin=Stopwatch.GetTimestamp();stage=17;
                            float x=(float)item.X/scene.Width,y=(float)item.Y/scene.Height,dw=(float)item.Width/scene.Width,dh=(float)item.Height/scene.Height,sx=crop.Left/100f,sy=crop.Top/100f,cw=(100-crop.Left-crop.Right)/100f,ch=(100-crop.Top-crop.Bottom)/100f;
                            if(fx==null)UploadPixels(slot,cameraPixels,640,360,x,y,dw,dh,sx,sy,cw,ch);
                            else{
                                if(shape!=null)CameraLayerMask.Multiply(cameraMask,shape,shaped!);
                                var alpha=shaped??cameraMask;
                                int mode=shape!=null?2:(int)config.CameraBackground;
                                if(fx(source,slot,cameraPixels,cameraPixels.Length,alpha,alpha.Length,mode,config.BlurStrength,x,y,dw,dh,sx,sy,cw,ch)!=1){error=Error();throw new IOException("Native GPU camera effect failed.");}
                            }
                            double ms=Stopwatch.GetElapsedTime(begin).TotalMilliseconds;cameraUploads++;cameraUploadMs+=ms;cameraUploadMax=Math.Max(cameraUploadMax,ms);
                            if(!cameraLayerFresh){NativeDiagnosticLog.Write("native.camera.layer",index,slot,(int)config.CameraBackground,ms);status($"Native camera layer ready on encoder group {index+1}.");}
                            cameraLayerFresh=true;
                        };
                    }
                    else if(item.Source is LayoutSource.Text or LayoutSource.DynamicImage or LayoutSource.Browser)
                    {
                        int slot=z;long seen=-1;
                        void UpdateText(){var frame=raster?.Text(slot);if(frame==null||frame.Revision==seen)return;
                            UploadPixels(slot,frame.Pixels,frame.Width,frame.Height,(float)item.X/scene.Width,(float)item.Y/scene.Height,(float)item.Width/scene.Width,(float)item.Height/scene.Height,crop.Left/100f,crop.Top/100f,(100-crop.Left-crop.Right)/100f,(100-crop.Top-crop.Bottom)/100f);
                            seen=frame.Revision;NativeDiagnosticLog.Write(item.Source==LayoutSource.Browser?"native.browser.layer":item.Source==LayoutSource.DynamicImage?"native.image.layer":"native.text.layer",index,slot);}
                        UpdateText();textUploads.Add(UpdateText);
                    }
                    else if(item.Source==LayoutSource.Gif)
                    {
                        if(animation!=null)throw new IOException("Only one native GIF overlay per encoder group is supported.");
                        var gif=NativeSceneMedia.DecodeGif(item.Path!);animation=gif;
                        int slot=z;
                        uploadAnimation=frame=>UploadPixels(slot,gif.Pixels(frame),gif.Width,gif.Height,(float)item.X/scene.Width,(float)item.Y/scene.Height,(float)item.Width/scene.Width,(float)item.Height/scene.Height,crop.Left/100f,crop.Top/100f,(100-crop.Left-crop.Right)/100f,(100-crop.Top-crop.Bottom)/100f);
                        uploadAnimation(0);animationFrame=0;
                        NativeDiagnosticLog.Write("native.gif.ready",index,slot,gif.Width,gif.Height,gif.Count,gif.Duration);
                    }
                    else Upload(z,item.Path!,(float)item.X/scene.Width,(float)item.Y/scene.Height,(float)item.Width/scene.Width,(float)item.Height/scene.Height,crop.Left/100f,crop.Top/100f,(100-crop.Left-crop.Right)/100f,(100-crop.Top-crop.Bottom)/100f);
                }
            }
            void ReportTiming()
            {
                long now=Stopwatch.GetTimestamp();
                if(origin!=0&&Stopwatch.GetElapsedTime(lastReport,now).TotalSeconds>=5)
                {
                    double seconds=Stopwatch.GetElapsedTime(lastReport,now).TotalSeconds;
                    var avg=frames==0?0:elapsed/frames;
                    NativeDiagnosticLog.Write("native.group.timing",index,frames/seconds,misses,late,slates,discarded,bytes*8/seconds/1000,avg,max,maxAge,cadence.Current,repeated);
                    if(index==0)NativeDiagnosticLog.Write("video.live.timing",frames/seconds,misses,bytes*8/seconds/1000,avg,max);
                    if(camera!=null){NativeDiagnosticLog.Write("native.camera.layer.timing",index,cameraUploads/seconds,cameraUploads==0?0:cameraUploadMs/cameraUploads,cameraUploadMax);cameraUploads=0;cameraUploadMs=cameraUploadMax=0;}
                    if(memory(source,out ulong used,out ulong budget)==1)NativeDiagnosticLog.Write("native.gpu.memory",index,used/1048576.0,budget/1048576.0);
                    var gpu=telemetry?.Sample()??(-1d,-1d,-1d,-1d);
                    if(index==0)NativeDiagnosticLog.Write("native.gpu.load",gpu.Item1,gpu.Item2,gpu.Item3,gpu.Item4);
                    sample(new(index,frames/seconds,config.Fps,misses,late,repeated,slates,avg,max,gpu.Item1,gpu.Item2));
                    if(config.GamePriority)
                    {
                        bool overload=frames==0||gpu.Item1>=95||gpu.Item2>=95||late>cadence.Current*seconds/4||avg>800.0/cadence.Current;
                        bool healthy=(gpu.Item1<0||gpu.Item1<=80)&&(gpu.Item2<0||gpu.Item2<=80)&&late<cadence.Current*seconds/20&&frames>0&&avg<500.0/cadence.Current;
                        int old=cadence.Current,next=cadence.Observe(overload,healthy);
                        if(next!=old){NativeDiagnosticLog.Write("native.cadence.change",index,old,next);status($"Native encoder group {index+1}: game-priority capture cadence {next} FPS.");}
                    }
                    frames=misses=late=slates=discarded=repeated=0;bytes=0;elapsed=max=maxAge=0;lastReport=now;
                }
            }
            while(!ct.IsCancellationRequested)
            {
                ReportTiming();
                late+=pacer.Wait(cadence.Current,ct);
                if(liveFilters?.Snapshot is {} change&&change.Revision!=filterRevision)
                {
                    // Calls must remain on the D2D capture owner's thread. Neutral settings disable the chain.
                    var liveFilter=change.Filter??new VideoEnhancement(0,0,0,1,1);
                    bool ok=false;
                    try{ok=applyFilter!(source,liveFilter.Scale,liveFilter.Sharpen,liveFilter.Brightness,liveFilter.Contrast,liveFilter.Saturation)==1;}catch{}
                    filterRevision=change.Revision;
                    if(ok){needFresh=true;lastFresh=0;forceIdr=true;}
                    liveFilters.Acknowledge(index,change.Revision,ok);
                    NativeDiagnosticLog.Write("native.video.filters",index,liveFilter.Scale,liveFilter.Sharpen,liveFilter.Brightness,liveFilter.Contrast,liveFilter.Saturation,ok?1:0);
                    if(!ok)status($"Native encoder group {index+1}: video filter change rejected; restoring prior settings.");
                }
                var request=scenes?.Snapshot??new NativeSceneControl.State(0,0);
                raster?.Check();raster?.Select(request.Mode>=4?request.Mode-4:-1);
                bool approved=Approved();
                if(monitorMode&&!approved){NativeDiagnosticLog.Write("native.display.change",index);throw new IOException("Selected monitor identity or geometry changed.");}
                if(!approved||request.Mode!=0){needFresh=true;lastFresh=0;invalidate?.Invoke(source);}
                if(approved&&!wasApproved&&RecomposeEngine){invalidate?.Invoke(source);needFresh=true;lastFresh=0;}
                wasApproved=approved;
                int r=0,age=1000;IntPtr texture=IntPtr.Zero;
                if(approved&&(request.Mode==0||encoder==IntPtr.Zero))
                {
                    updateCamera?.Invoke();foreach(var updateText in textUploads)updateText();
                    if(camera!=null&&!cameraLayerFresh&&encoder==IntPtr.Zero&&!RecomposeEngine)continue;
                    if(animation!=null&&origin!=0&&request.Mode==0)
                    {
                        int frame=animation.FrameAt((long)Stopwatch.GetElapsedTime(origin).TotalMilliseconds);
                        if(frame!=animationFrame){uploadAnimation!(frame);animationFrame=frame;}
                    }
                    stage=2;r=readTexture(source,out texture,out age);
                    approved=Approved();
                    if(!approved){invalidate?.Invoke(source);needFresh=true;lastFresh=0;wasApproved=false;}
                    if(r<0&&approved){error=Error();throw new IOException("Native GPU frame capture failed.");}
                }
                long now=Stopwatch.GetTimestamp();
                bool fresh=approved&&r==1&&texture!=IntPtr.Zero&&age>=0&&age<=(RecomposeEngine?freshnessLimit:180);
                if(fresh){lastFresh=BufferedAudioEngine?now-(long)(age*Stopwatch.Frequency/1000.0):now;maxAge=Math.Max(maxAge,age);needFresh=false;}else misses++;
                bool repeat=v4&&approved&&r==2&&texture!=IntPtr.Zero&&age>=0&&age<=freshnessLimit&&!needFresh&&previousScene==0;
                if(encoder==IntPtr.Zero)
                {
                    if(!fresh)continue;
                    encoder=openEncoder(texture,w,h,config.Fps,spec.Rate.Applied,out stage,out error);
                    if(encoder==IntPtr.Zero)throw new IOException("Native hardware encoder initialization failed.");
                    NativeDiagnosticLog.Write("native.group.encoder.ready",index,Stopwatch.GetElapsedTime(startup).TotalMilliseconds,config.NativeAsync?1:0);
                    warm.TrySetResult(true);
                    // The first frame used to open NVENC may be stale by the time initialization returns.
                    lastFresh=0;needFresh=true;continue;
                }
                if(!commonOrigin.IsCompletedSuccessfully)continue;
                if(origin==0){origin=commonOrigin.GetAwaiter().GetResult();lastReport=Stopwatch.GetTimestamp();misses=late=0;}
                // v4 may repeat only a native-validated, still-fresh approved texture.
                // Manual scenes use only explicitly uploaded local images; no desktop acquisition.
                int scene=request.Mode!=0?request.Mode:!approved||(!fresh&&!repeat&&(lastFresh==0||Stopwatch.GetElapsedTime(lastFresh,now).TotalMilliseconds>=freshnessLimit||previousScene is >0))?3:0;
                if(scene==0&&!fresh&&!repeat)continue;
                if(scene!=0)
                {
                    stage=13;needFresh=true;lastFresh=0;
                    if(scene>=4)
                    {
                        var image=raster?.Custom(scene-4)??throw new IOException("Custom scene raster unavailable.");
                        if(slotTenMode!=scene||customRevision!=image.Revision)
                        {
                            UploadPixels(10,image.Pixels,image.Width,image.Height,0,0,1,1,0,0,1,1);
                            if(slotTenMode!=scene)NativeDiagnosticLog.Write("native.custom.scene",index,scene-4,request.Generation);
                            slotTenMode=scene;customRevision=image.Revision;
                        }
                    }
                    else if(scene==1&&slotTenMode!=1)
                    {
                        Upload(10,config.BreakImage??throw new IOException("Break scene unavailable."),0,0,1,1,0,0,1,1);slotTenMode=1;
                    }
                    if((scene==3?clear(source):sceneRender!(source,scene>=4?1:scene))!=1){error=Error();throw new IOException("Native scene rendering failed.");}
                }
                if(scene==0&&!Approved()){invalidate?.Invoke(source);wasApproved=false;forceIdr=true;lastFresh=0;needFresh=true;if(index==0)preview.ClearNative();continue;}
                int requested=spec.Rate.Requested;
                if(requested!=spec.Rate.Applied)
                {
                    stage=14;
                    if(reconfigure(encoder,requested,out error)!=1){NativeDiagnosticLog.Write("native.bitrate.failure",index,requested,error);throw new IOException("Native bitrate reconfigure failed.");}
                    spec.Rate.Confirm(requested);forceIdr=true;NativeDiagnosticLog.Write("native.bitrate.applied",index,requested);
                    status($"Native encoder group {index+1}: bitrate applied {requested} kbps without reconnect.");
                }
                if(takeIdr())forceIdr=true;
                bool transition=previousScene!=scene;
                long tick=Stopwatch.GetTimestamp();
                var clock=new NativeMediaClock(origin,Stopwatch.Frequency);
                uint timestamp=clock.VideoMilliseconds(Math.Max(origin,tick));
                if(previous.HasValue&&timestamp<=previous.Value)timestamp=checked(previous.Value+1);
                long began=Stopwatch.GetTimestamp();
                if(encode(encoder,(forceIdr||transition)?1:0,encoded,encoded.Length,out int length,out stage,out error)!=1||length<=0||length>encoded.Length)
                    throw new IOException("Native video encode failed.");
                double ms=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                // Never emit a captured window frame when identity changed during capture/encode.
                // Black slate is independent of foreground. Invalidate references after any discard.
                if(scene==0&&!Approved()){invalidate?.Invoke(source);wasApproved=false;forceIdr=true;lastFresh=0;needFresh=true;discarded++;if(index==0)preview.ClearNative();continue;}
                var units=NativeAnnexB.Parse(encoded.AsSpan(0,length));
                foreach(var nal in units)
                {
                    if((nal[0]&31)==7){if(sps!=null&&!sps.SequenceEqual(nal))throw new IOException("Native AVC configuration changed.");sps=nal;}
                    if((nal[0]&31)==8){if(pps!=null&&!pps.SequenceEqual(nal))throw new IOException("Native AVC configuration changed.");pps=nal;}
                }
                var packet=NativeFlvMuxer.AvcAccessUnit(units,timestamp);
                if((forceIdr||transition)&&!packet.IsKeyframe){stage=15;throw new IOException("Native transition did not produce a fresh IDR.");}
                if(!started.Task.IsCompleted)
                {
                    if(!packet.IsKeyframe||sps==null||pps==null)throw new IOException("Native group missing IDR configuration.");
                    emit(packet);started.TrySetResult(new(origin,id,sps,pps));
                    NativeDiagnosticLog.Write("native.group.first",index,timestamp,length,Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
                }
                else emit(packet);
                scenes?.Confirm(index,request.Generation);
                if(transition)
                {
                    NativeDiagnosticLog.Write("native.privacy.transition",index,scene==3?1:0,timestamp,approved?1:0);
                    if(scene==3)NativeDiagnosticLog.Write("native.capture.slate",index,approved?1:0,r,age,fresh?1:0,repeat?1:0);
                    NativeDiagnosticLog.Write("native.scene.transition",index,scene,timestamp,request.Generation);
                    if(index==0)
                    {
                        preview.ClearNative();
                        string label=scene switch{1=>"Native break screen active.",2=>"Native ending screen active.",3=>approved?$"Native privacy slate active; approved {(monitorMode?"monitor":"window")} has no fresh frame (read {r}, age {age} ms, limit {freshnessLimit} ms).":"Native privacy slate active; waiting for the session-approved window.",>=4=>"Native custom scene active.",_=>monitorMode?"Native selected-monitor capture active.":"Native approved-window capture resumed."};
                        state(label);status(label);
                    }
                }
                if(index==0&&previewRead!=null&&!previewFailed&&preview.NativeWanted&&Stopwatch.GetElapsedTime(lastPreview).TotalMilliseconds>=500)
                {
                    lastPreview=Stopwatch.GetTimestamp();
                    try
                    {
                        int pw=spec.Vertical?270:480,ph=spec.Vertical?480:270;
                        previewPixels??=new byte[pw*ph*4];
                        if(previewRead(source,previewPixels,previewPixels.Length)!=1)throw new IOException("Native preview readback failed.");
                        if(scene!=0||Approved())
                        {
                            var jpeg=NativeSceneMedia.PreviewJpeg(previewPixels,pw,ph);
                            if(scene!=0||Approved())preview.OfferNative(jpeg);else preview.ClearNative();
                        }
                        else preview.ClearNative();
                        NativeDiagnosticLog.Write("native.preview.sample",Stopwatch.GetElapsedTime(lastPreview).TotalMilliseconds);
                    }
                    catch(Exception ex){previewFailed=true;preview.ClearNative();NativeDiagnosticLog.Write("native.preview.failure",ex.HResult);status("Native preview unavailable; streaming continues.");}
                    finally{if(previewPixels!=null)Array.Clear(previewPixels);}
                }
                previousScene=scene;previous=timestamp;forceIdr=false;frames++;if(scene!=0)slates++;if(scene==0&&repeat)repeated++;bytes+=length;elapsed+=ms;max=Math.Max(max,ms);

            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex){NativeDiagnosticLog.Write("native.group.failure",index,stage,error,ex.HResult);throw;}
        finally{if(encoder!=IntPtr.Zero)closeEncoder(encoder);if(source!=IntPtr.Zero)close(source);animation?.Dispose();raster?.Dispose();if(cameraPixels!=null)Array.Clear(cameraPixels);if(cameraMask!=null)Array.Clear(cameraMask);Array.Clear(encoded);}
    }
}

internal static partial class NativeLivePipeline
{
    private sealed class V3Feed(NativeOutputSpec spec)
    {
        internal NativeOutputSpec Spec=>spec;
        internal readonly TaskCompletionSource<bool> Warm=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<NativeVideoStart> Start=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly NativeStartupBarrier MuxReady=new();
        internal readonly Channel<FlvPacket> Queue=Channel.CreateBounded<FlvPacket>(new BoundedChannelOptions(128){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
        internal long Bytes;internal int Packets;private int idr;
        internal void RequestIdr()=>Interlocked.Exchange(ref idr,1);
        internal bool TakeIdr()=>Interlocked.Exchange(ref idr,0)!=0;
        internal void Emit(FlvPacket packet,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Packets);
            if(Interlocked.Add(ref Bytes,packet.Raw.Length)>8*1024*1024||!Queue.Writer.TryWrite(packet))
            {Interlocked.Decrement(ref Packets);Interlocked.Add(ref Bytes,-packet.Raw.Length);throw new IOException("Native output queue overflow.");}
        }
    }
    internal static async Task RunV3Async(CaptureConfig config,IReadOnlyList<NativeOutputSpec> specs,PushToTalkGate? ptt,Func<bool> audioControlReady,Func<bool> muted,Func<int> gameDb,Func<int> micDb,
        Action<string> appState,Action<string> audioState,Action<string> status,Action mediaReady,NativeSceneControl? scenes,StreamPreview preview,Action<NativeVideoSample> sample,Func<bool> stopRequested,CancellationToken ct)
    {
        if(specs.Count is <1 or >2)throw new ArgumentException("Native v0.1.3 supports one or two encoder groups.");
        var install=config.NativeEngine??throw new ArgumentException("Native extension missing.");
        var approval=config.ApprovedApps==null?null:AppWindowCapture.CreateApproval(config.ApprovedApps);
        if(approval==null&&(install.Version is not ("0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8")||config.Display==null))throw new ArgumentException("Approved window or explicit monitor required.");
        var camera=config.CameraDevice==null?null:new NativeCameraMailbox();
        if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new IOException("Previous native GPU session is still releasing resources.");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);var token=stop.Token;
        var feeds=specs.Select(s=>new V3Feed(s)).ToArray();
        var audioBarrier=new NativeStartupBarrier();var origin=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure=new NativeWorkerFailure();var tasks=new List<Task>();
        long startup=Stopwatch.GetTimestamp();
        void Report(int worker,Exception e)
        {
            if(!token.IsCancellationRequested&&!(stopRequested()&&(e is IOException or OperationCanceledException or ObjectDisposedException or SocketException))&&failure.TryReport(worker,e))
            {
                NativeDiagnosticLog.Write("native.worker.failure",worker,e.HResult,e is OperationCanceledException?1:0,Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
                status($"Native worker {worker} failed (HRESULT 0x{e.HResult:X8}); export diagnostics.");
            }
        }
        async Task Observe(int worker,Func<Task> run)
        {
            try{await run();if(!token.IsCancellationRequested)throw new IOException("Native worker ended unexpectedly.");}
            catch(Exception e){Report(worker,e);throw;}
        }
        async Task<AppWindowIdentity> SelectWindow()
        {
            if(approval==null)return default;
            long began=Stopwatch.GetTimestamp();
            while(Stopwatch.GetElapsedTime(began).TotalSeconds<15)
            {
                token.ThrowIfCancellationRequested();
                if(AppWindowCapture.Foreground(approval) is {} id)return id;
                await Task.Delay(25,token);
            }
            throw new IOException("No approved foreground window.");
        }
        try
        {
            if(camera!=null)
            {
                if(config.PhoneCameraRoute is {} phoneRoute)tasks.Add(Observe(7,()=>Task.Run(()=>PhoneCameraClient.RunAsync(phoneRoute,camera,config.CameraBackground,status,token))));
                else tasks.Add(Observe(7,()=>Worker(()=>{using var module=new NativeEngineModule(install);module.RunNativeCamera(config,camera,status,token);})));
            }
            var selected=SelectWindow();
            for(int i=0;i<feeds.Length;i++)
            {
                int index=i;var f=feeds[index];
                tasks.Add(Observe(10+index,()=>Worker(()=>{using var module=new NativeEngineModule(install);module.RunV3Video(config,f.Spec,index,approval,selected,f.Warm,origin.Task,f.Start,p=>f.Emit(p,token),appState,status,scenes,preview,camera,f.TakeIdr,sample,token);})));
                tasks.Add(Observe(20+index,async ()=>{
                    using var client=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
                    using var close=token.Register(client.Dispose);
                    await client.ConnectAsync(IPAddress.Loopback,f.Spec.Port,token);
                    var begin=await f.Start.Task.WaitAsync(token);var output=client.GetStream();var interleave=new NativePacketInterleaver(recoverStalls:true);int recoveryCount=0,dropped=0;
                    async Task Write(byte[] data)
                    {
                        token.ThrowIfCancellationRequested();using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(3));
                        await output.WriteAsync(data,deadline.Token);
                    }
                    // Every encoded video packet has been checked by the owning capture worker.
                    // Already approved packets may drain; no unapproved window is ever acquired.
                    await Write(NativeFlvMuxer.Header());await Write(NativeFlvMuxer.AvcConfig(begin.Sps,begin.Pps).Raw);await Write(NativeFlvMuxer.AacConfig().Raw);
                    long last=Stopwatch.GetTimestamp();
                    await foreach(var packet in f.Queue.Reader.ReadAllAsync(token))
                    {
                        Interlocked.Decrement(ref f.Packets);Interlocked.Add(ref f.Bytes,-packet.Raw.Length);
                        IReadOnlyList<FlvPacket> ready;
                        try{ready=interleave.Offer(packet);}catch{NativeDiagnosticLog.Write("native.group.mux.failure",index,packet.Type,packet.Timestamp,interleave.FailureCode);throw;}
                        if(interleave.InVideoGap)f.RequestIdr();
                        if(recoveryCount!=interleave.RecoveryCount||dropped!=interleave.DroppedPackets){if(recoveryCount!=interleave.RecoveryCount)status($"Native group {index+1}: recovering a bounded A/V gap.");recoveryCount=interleave.RecoveryCount;dropped=interleave.DroppedPackets;NativeDiagnosticLog.Write("native.mux.recovery",index,recoveryCount,dropped,packet.Timestamp);}
                        foreach(var item in ready){await Write(item.Raw);f.MuxReady.MarkWritten(item.Type);}
                        if(Stopwatch.GetElapsedTime(last).TotalSeconds>=1){NativeDiagnosticLog.Write("native.group.queue",index,Volatile.Read(ref f.Packets),Interlocked.Read(ref f.Bytes),interleave.PendingPackets,interleave.PendingBytes,packet.Timestamp);last=Stopwatch.GetTimestamp();}
                    }
                }));
            }
            tasks.Add(Observe(2,async ()=>{
                using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start(1);
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                var mixer=Observe(2,()=>Task.Run(()=>GpuAudioPipeline.RunAsync(config,listener,ptt,audioControlReady,muted,gameDb,micDb,audioState,status,token)));
                using var peer=new TcpClient(AddressFamily.InterNetwork){NoDelay=true,ReceiveTimeout=25000};
                using var dispose=token.Register(peer.Dispose);
                try
                {
                    await peer.ConnectAsync(IPAddress.Loopback,port,token);
                    var aac=Observe(3,()=>Worker(()=>{using var module=new NativeEngineModule(install);module.RunLiveAac(peer.GetStream(),feeds[0].Start.Task,audioBarrier,p=>{foreach(var f in feeds)f.Emit(p,token);},token,true);}));
                    try{await await Task.WhenAny(mixer,aac);}
                    finally{stop.Cancel();peer.Dispose();try{await Task.WhenAll(mixer,aac);}catch{}}
                }
                catch(Exception e){Report(2,e);throw;}
                finally{stop.Cancel();listener.Stop();try{await mixer;}catch{}}
            }));
            tasks.Add(Observe(5,async ()=>{
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(30));
                await Task.WhenAll(feeds.Select(f=>(Task)f.Warm.Task).Append(audioBarrier.AudioReady)).WaitAsync(deadline.Token);
                origin.TrySetResult(Stopwatch.GetTimestamp());
                await Task.WhenAll(feeds.Select(f=>f.MuxReady.MediaReady)).WaitAsync(deadline.Token);
                NativeDiagnosticLog.Write("native.session.ready",Stopwatch.GetElapsedTime(startup).TotalMilliseconds,feeds.Length);
                mediaReady();status("All native encoder groups and shared AAC ready; opening outputs.");
                await Task.Delay(Timeout.InfiniteTimeSpan,token);
            }));
            await Task.WhenAny(tasks.Append(failure.Signal));
            if(stopRequested())return;
            ct.ThrowIfCancellationRequested();failure.ThrowIfReported();throw new IOException("Native worker ended unexpectedly.");
        }
        catch(Exception e) when(!ct.IsCancellationRequested){Report(6,e);failure.ThrowIfReported();throw;}
        finally
        {
            NativeDiagnosticLog.Write("native.session.stop",ct.IsCancellationRequested?1:0,failure.Worker,Stopwatch.GetElapsedTime(startup).TotalMilliseconds);
            stop.Cancel();foreach(var f in feeds)f.Queue.Writer.TryComplete();
            var all=Task.WhenAll(tasks);try{await all.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            if(all.IsCompleted)Interlocked.Exchange(ref busy,0);else _=all.ContinueWith(t=>{_=t.Exception;Interlocked.Exchange(ref busy,0);},TaskScheduler.Default);
        }
    }
}

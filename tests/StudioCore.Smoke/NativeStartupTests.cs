using StreamSys32.Studio;

internal static class NativeStartupTests
{
    internal static async Task Run()
    {
        var barrier=new NativeStartupBarrier();
        if(barrier.AudioReady.IsCompleted||barrier.MediaReady.IsCompleted)throw new Exception("Startup initially blocked.");
        if(!barrier.MarkAudioReady()||barrier.MarkAudioReady()||!barrier.AudioReady.IsCompletedSuccessfully||barrier.MediaReady.IsCompleted)
            throw new Exception("PCM warm-up must not release relay output.");
        if(barrier.MarkWritten(9)||barrier.MarkWritten(9)||barrier.MarkWritten(18)||barrier.MediaReady.IsCompleted)
            throw new Exception("Video-only media must not release relay output.");
        if(!barrier.MarkWritten(8)||!barrier.MediaReady.IsCompletedSuccessfully||barrier.MarkWritten(9))
            throw new Exception("Both encoded tracks must release relay output exactly once.");
        var reverse=new NativeStartupBarrier();
        if(reverse.MarkWritten(8)||!reverse.MarkWritten(9))throw new Exception("Either encoded track may be written first.");
        var scene=new NativeSceneControl(2);
        var show=scene.Request(false,true);var state=scene.Snapshot;
        if(state.Mode!=1||show.IsCompleted)throw new Exception("Native break request must await both groups.");
        scene.Confirm(0,state.Generation);if(show.IsCompleted)throw new Exception("One group must not confirm a multi-group scene.");
        scene.Confirm(1,state.Generation);if(!await show)throw new Exception("Scene confirmation failed.");
        var ending=scene.Request(true,true);state=scene.Snapshot;
        if(state.Mode!=2)throw new Exception("Ending must supersede break.");
        scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await ending)throw new Exception();
        var resume=scene.Request(true,false);state=scene.Snapshot;
        if(state.Mode!=1)throw new Exception("Ending disable must restore previous break.");
        scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await resume)throw new Exception();
        var custom=scene.RequestCustom(2);state=scene.Snapshot;
        if(state.Mode!=6||custom.IsCompleted)throw new Exception("Custom scene request must wait for both groups.");
        scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await custom)throw new Exception();
        var cover=scene.Request(true,true);state=scene.Snapshot;scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await cover||state.Mode!=2)throw new Exception();
        var uncover=scene.Request(true,false);state=scene.Snapshot;scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await uncover||state.Mode!=6)throw new Exception("Ending must restore custom scene.");
        var pauseCustom=scene.Request(false,true);state=scene.Snapshot;scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await pauseCustom||state.Mode!=1)throw new Exception();
        var resumeCustom=scene.Request(false,false);state=scene.Snapshot;scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await resumeCustom||state.Mode!=6)throw new Exception("Break must restore custom scene.");
        var reset=scene.RequestCustom(-1);state=scene.Snapshot;scene.Confirm(0,state.Generation);scene.Confirm(1,state.Generation);if(!await reset||state.Mode!=0)throw new Exception();
        using(var wave=new MemoryStream())
        {
            const int frames=1000;
            using(var w=new BinaryWriter(wave,System.Text.Encoding.ASCII,true))
            {
                w.Write("RIFF"u8);w.Write(36+frames*4);w.Write("WAVEfmt "u8);w.Write(16);
                w.Write((short)1);w.Write((short)2);w.Write(48000);w.Write(192000);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(frames*4);
                for(int i=0;i<frames*2;i++)w.Write((short)20000);
            }
            var bytes=wave.ToArray();var cue=SceneCuePcm.Decode(bytes,50);
            if(cue.Length!=frames*4||BitConverter.ToInt16(cue,0)!=0||BitConverter.ToInt16(cue,240*4)!=10000||BitConverter.ToInt16(cue,cue.Length-2)!=0)throw new Exception("WAV cue volume or anti-click ramp failed.");
            var mixed=new byte[3840];
            for(int i=0;i<mixed.Length;i+=2)System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(mixed.AsSpan(i,2),30000);
            int cursor=SceneCuePcm.Mix(mixed,cue,0);if(cursor!=3840||BitConverter.ToInt16(mixed,240*4)!=31130)throw new Exception("Cue clipping or cursor failed.");
            if(SceneCuePcm.Mix(mixed,cue,cursor)!=cue.Length)throw new Exception("Cue must end after its last sample.");
            bytes[24]=0;try{SceneCuePcm.Decode(bytes,100);throw new Exception("Wrong sample rate accepted.");}catch(ArgumentException){}
        }
        using(var flv=new MemoryStream())
        {
            flv.Write(NativeFlvMuxer.Header());flv.Write(NativeFlvMuxer.AvcConfig(new byte[]{0x67,0x42,0,0x1f},new byte[]{0x68,0xce}).Raw);
            flv.Write(NativeFlvMuxer.AacConfig().Raw);flv.Write(NativeFlvMuxer.AvcAccessUnit(new[]{new byte[]{0x65,1}},0).Raw);
            flv.Write(NativeFlvMuxer.AacAccessUnit(new byte[]{1,2},0).Raw);flv.Write(NativeFlvMuxer.AvcAccessUnit(new[]{new byte[]{0x41,3}},33).Raw);
            flv.Position=0;using var mkv=new MemoryStream();var written=await NativeMatroskaMuxer.WriteAsync(flv,mkv,1280,720,CancellationToken.None);
            var bytes=mkv.ToArray();if(written.Video!=2||written.Audio!=1||!bytes.AsSpan().StartsWith(new byte[]{0x1a,0x45,0xdf,0xa3})||!System.Text.Encoding.ASCII.GetString(bytes).Contains("V_MPEG4/ISO/AVC"))throw new Exception("Native MKV mux framing failed.");
        }
        var rate=new NativeRateControl(4500);
        if(!rate.Request(6000)||rate.Applied!=4500||rate.Requested!=6000||rate.Request(0))throw new Exception("Native bitrate request must be separate from confirmation.");
        rate.Confirm(6000);if(rate.Applied!=6000)throw new Exception("Native bitrate confirmation failed.");
        var cadence=new NativeAdaptiveCadence(60);
        if(cadence.Observe(true,false)!=60||cadence.Observe(true,false)!=45||cadence.Observe(true,false)!=45||cadence.Observe(true,false)!=30)throw new Exception("Adaptive cadence must use hysteresis and minimum 30 FPS.");
        if(cadence.Observe(false,true)!=30||cadence.Observe(false,true)!=30||cadence.Observe(false,true)!=45)throw new Exception("Adaptive cadence restores gradually.");
        var failure=new NativeWorkerFailure();
        var original=new IOException("first worker fault");
        if(failure.Signal.IsCompleted||failure.Worker!=0)throw new Exception("New failure latch must be empty.");
        if(!failure.TryReport(3,original)||failure.TryReport(4,new TaskCanceledException())||failure.Worker!=3)
            throw new Exception("Sibling cancellation replaced initial native failure.");
        await failure.Signal.WaitAsync(TimeSpan.FromSeconds(1));
        try{failure.ThrowIfReported();throw new Exception("Native failure was swallowed.");}
        catch(IOException ex) when(ReferenceEquals(ex,original)){}
        var raced=new NativeWorkerFailure();
        var winners=await Task.WhenAll(Enumerable.Range(1,16).Select(i=>Task.Run(()=>raced.TryReport(i,new IOException()))));
        if(winners.Count(x=>x)!=1||raced.Worker==0||!raced.Signal.IsCompleted)throw new Exception("Native failure race must have exactly one winner.");
        Console.WriteLine("Native first-failure propagation passed.");
    }
}

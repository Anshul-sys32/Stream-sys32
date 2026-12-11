using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed partial class NativeEngineModule
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr SyntheticOpen(int w,int h,int fps,int kbps,out int stage,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SyntheticFrame(IntPtr handle,[Out]byte[] bytes,int capacity,out int length,out int stage,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AacPush(IntPtr handle,[In]short[] pcm,int frames,long sampleFrame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AacPull(IntPtr handle,[Out]byte[] bytes,int capacity,out int length,out long timestamp);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AacDrain(IntPtr handle);

    // Explicit local-only, synthetic two-second recording. No screen, mic, networking or FFmpeg.
    // No external process and no raw video readback. Not an actual live capture session.
    internal string RecordSyntheticAv(string destination)
    {
        const int w=1280,h=720,fps=30,kbps=3000,frames=60,audioBlocks=94;
        var open=Export<SyntheticOpen>(MultiVendor?"ss32_encoder_synthetic_open":"ss32_nvenc_synthetic_open");
        var encode=Export<SyntheticFrame>(MultiVendor?"ss32_encoder_synthetic_frame":"ss32_nvenc_synthetic_frame");
        var closeVideo=Export<CloseCall>(MultiVendor?"ss32_encoder_synthetic_close":"ss32_nvenc_synthetic_close");
        var openAudio=Export<AudioOpen>("ss32_aac_open");
        var push=Export<AacPush>("ss32_aac_push");
        var pull=Export<AacPull>("ss32_aac_pull");
        var drain=Export<AacDrain>("ss32_aac_drain");
        var closeAudio=Export<CloseCall>("ss32_aac_close");
        IntPtr video=IntPtr.Zero,audio=IntPtr.Zero;
        string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        var timer=Stopwatch.StartNew();
        int stage=0,error=0,videoCount=0,audioCount=0;
        long totalBytes=0;
        try
        {
            video=open(w,h,fps,kbps,out stage,out error);
            if(video==IntPtr.Zero)throw new IOException("Native synthetic video initialization failed.");
            audio=openAudio();
            if(audio==IntPtr.Zero){stage=9;throw new IOException("Native AAC initialization failed.");}
            var encoded=new byte[4*1024*1024];var pcm=new short[2048];var aac=new byte[65536];
            var videoPackets=new List<FlvPacket>();var audioPackets=new List<FlvPacket>();
            byte[]? sps=null,pps=null;
            var clock=new NativeMediaClock(0,10_000_000);
            void Bound(FlvPacket packet)
            {
                totalBytes+=packet.Raw.Length;
                if(totalBytes>16*1024*1024)throw new IOException("Synthetic test media exceeded its bound.");
            }
            for(int i=0;i<frames;i++)
            {
                if(encode(video,encoded,encoded.Length,out int length,out stage,out error)!=1||length<1||length>encoded.Length)
                    throw new IOException("Native hardware encoder frame failed.");
                var units=NativeAnnexB.Parse(encoded.AsSpan(0,length));
                foreach(var nal in units)
                {
                    if((nal[0]&31)==7){if(sps!=null&&!sps.SequenceEqual(nal))throw new IOException("Unexpected SPS change.");sps=nal;}
                    if((nal[0]&31)==8){if(pps!=null&&!pps.SequenceEqual(nal))throw new IOException("Unexpected PPS change.");pps=nal;}
                }
                var packet=NativeFlvMuxer.AvcAccessUnit(units,clock.VideoMilliseconds(i*10_000_000L/fps));
                if(i==0&&(!packet.IsKeyframe||sps==null||pps==null))throw new IOException("Native video did not begin with configured IDR.");
                Bound(packet);videoPackets.Add(packet);videoCount++;
            }
            stage=10;
            long? firstAudioTimestamp=null;
            void PullAll()
            {
                for(int i=0;i<128;i++)
                {
                    int result=pull(audio,aac,aac.Length,out int length,out long timestamp);
                    if(result==0)return;
                    if(result!=1||length<1||length>aac.Length||audioCount>=128)throw new IOException("Native AAC output failed or exceeded its bound.");
                    firstAudioTimestamp??=timestamp;
                    var packet=NativeFlvMuxer.AacAccessUnit(aac.AsSpan(0,length),clock.VideoMilliseconds(timestamp-firstAudioTimestamp.Value));
                    Bound(packet);audioPackets.Add(packet);audioCount++;
                }
                throw new IOException("Native AAC output did not settle.");
            }
            for(int i=0;i<audioBlocks;i++)
            {
                // Short synthetic 440 Hz tone in the first 100 ms of each second.
                for(int j=0;j<1024;j++)
                {
                    long index=i*1024L+j;short v=index%48000<4800?(short)(2500*Math.Sin(2*Math.PI*440*index/48000)): (short)0;
                    pcm[j*2]=pcm[j*2+1]=v;
                }
                int result=push(audio,pcm,1024,i*1024L);
                if(result==0){PullAll();result=push(audio,pcm,1024,i*1024L);}
                if(result!=1)throw new IOException("Native AAC input failed.");
                PullAll();
            }
            if(drain(audio)!=1)throw new IOException("Native AAC drain failed.");
            PullAll();
            if(audioPackets.Count==0)throw new IOException("No native AAC media returned.");
            stage=11;
            // Synthetic media is bounded and already encoded; serialize into the same native
            // interleaver used for future live producers, then write a local FLV atomically.
            var interleave=new NativePacketInterleaver();
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(NativeFlvMuxer.Header());
                output.Write(NativeFlvMuxer.AvcConfig(sps!,pps!).Raw);
                output.Write(NativeFlvMuxer.AacConfig().Raw);
                foreach(var packet in videoPackets.Concat(audioPackets).OrderBy(p=>p.Timestamp).ThenByDescending(p=>p.Type))
                    foreach(var ready in interleave.Offer(packet))output.Write(ready.Raw);
                foreach(var ready in interleave.CompleteTrack(9))output.Write(ready.Raw);
                foreach(var ready in interleave.CompleteTrack(8))output.Write(ready.Raw);
                output.Flush(true);
            }
            stage=12;
            // Validate complete framing, first keyframe and media counts before exposing output.
            using(var input=File.OpenRead(temp))
            {
                var reader=FlvStream.OpenAsync(input,default).GetAwaiter().GetResult();int v=0,a=0;
                while(reader.ReadAsync(default).GetAwaiter().GetResult() is {} packet)
                {
                    if(packet.Type==9&&packet.Raw[12]==1){if(v==0&&!packet.IsKeyframe)throw new IOException("Invalid synthetic recording.");v++;}
                    if(packet.Type==8&&packet.Raw[12]==1)a++;
                }
                if(reader.VideoConfig==null||reader.AudioConfig==null||v!=videoCount||a!=audioCount)throw new IOException("Synthetic recording framing mismatch.");
            }
            File.Move(temp,destination,true);
            NativeDiagnosticLog.Write("codec.av.record",1,videoCount,audioCount,totalBytes,timer.Elapsed.TotalMilliseconds);
            return $"Native synthetic FLV saved: {videoCount} video frames, {audioCount} AAC packets. Elapsed {timer.Elapsed.TotalSeconds:F2}s. Playback validation is separate.";
        }
        catch
        {
            NativeDiagnosticLog.Write("codec.av.record",0,videoCount,audioCount,stage,error,timer.Elapsed.TotalMilliseconds);
            throw new IOException($"Native synthetic A/V diagnostic failed at stage {stage}, status {error}.");
        }
        finally
        {
            if(audio!=IntPtr.Zero)closeAudio(audio);
            if(video!=IntPtr.Zero)closeVideo(video);
            try{File.Delete(temp);}catch{}
        }
    }
}

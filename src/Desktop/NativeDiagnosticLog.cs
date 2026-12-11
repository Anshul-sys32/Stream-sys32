using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamSys32.Desktop;

/// <summary>Bounded local JSONL diagnostics. Only fixed event identifiers and numeric values
/// are persisted; never persist arbitrary status text, credentials, media, device names or paths.</summary>
internal static class NativeDiagnosticLog
{
    private static readonly object Gate=new();
    private const long MaxBytes=4*1024*1024;
    private static string Folder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","diagnostics");
    private static string Current=>Path.Combine(Folder,"native-engine.jsonl");
    private static string Previous=>Path.Combine(Folder,"native-engine.previous.jsonl");
    private static readonly string Run=Guid.NewGuid().ToString("N");
    private static bool unavailable;
    internal static bool Available{get{lock(Gate)return !unavailable;}}
    private static readonly HashSet<string> Codes=new(StringComparer.Ordinal){
        "session.begin","session.end","session.failed","video.first","video.transport","video.failure",
        "audio.active","audio.pcm.queue","audio.timing","audio.failure","capture.exit","capture.timeout","capture.disconnected",
        "privacy.stop","codec.nvenc.api","codec.nvenc.encode","codec.amf.encode","codec.aac.test","codec.failure",
        "process.sample","diagnostic.export","wasapi.enabled","codec.av.record","rtmp.connected","rtmp.failure","video.zero_copy","video.live.timing","video.live.failure","audio.live.clock",
        "native.video.window","native.video.capture.ready","native.video.encoder.ready","native.video.first",
        "native.audio.encoder.ready","native.audio.pcm.ready","native.audio.first","native.audio.failure","native.audio.discontinuity","native.audio.recovery","native.audio.mixer.stall","native.audio.contention","native.mux.recovery","native.capture.slate",
        "native.worker.failure","native.queue.failure","native.queue.sample","native.mux.failure","native.session.ready","native.session.stop",
        "native.group.capture.ready","native.group.encoder.ready","native.group.first","native.group.failure","native.group.timing","native.group.mux.failure","native.group.queue",
        "native.privacy.transition","native.bitrate.applied","native.bitrate.failure","native.bitrate.auto","native.gpu.memory","native.gpu.load","native.cadence.change","native.relay.stop","native.relay.failure","native.layer.upload","native.gif.ready","native.video.filters","native.configuration","native.source.mode","native.camera.ready","native.camera.timing","native.camera.failure","native.camera.stop","native.camera.layer","native.camera.layer.timing","native.camera.stale","native.display.change","native.scene.transition","native.custom.scene","native.scene.raster","native.scene.raster.failure","native.scene.data","native.text.layer","native.image.layer","native.scene.cue","native.preview.sample","native.preview.failure","native.record.complete","native.record.failure",
        "session.stop.reason","power.transition","power.guard","recovery.begin","recovery.end","recovery.failed","audio.recovery","relay.recovery","telemetry.grace"
    };
    private static readonly Regex Token=new("^[a-z][a-z0-9-]{0,39}$",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    internal static void Write(string code,params double[] values)
    {
        if(!Codes.Contains(code)||values.Length>12||values.Any(v=>!double.IsFinite(v)))return;
        lock(Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string line=JsonSerializer.Serialize(new{utc=DateTimeOffset.UtcNow,run=Run,@event=code,values})+"\n";
                if(File.Exists(Current)&&new FileInfo(Current).Length+Encoding.UTF8.GetByteCount(line)>MaxBytes)
                    File.Move(Current,Previous,true);
                File.AppendAllText(Current,line,Encoding.UTF8);unavailable=false;
            }
            catch{unavailable=true;}
        }
    }
    /// <summary>Like <see cref="Write"/>, plus a few fixed lowercase identifiers (stop initiator, reason, power event).
    /// Anything that is not a short fixed token is discarded, so no device name, path or message text can be persisted.</summary>
    internal static void WriteTagged(string code,string[] tags,params double[] values)
    {
        if(!Codes.Contains(code)||tags.Length>4||tags.Any(t=>!Token.IsMatch(t))||values.Length>12||values.Any(v=>!double.IsFinite(v)))return;
        lock(Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string line=JsonSerializer.Serialize(new{utc=DateTimeOffset.UtcNow,run=Run,@event=code,tags,values})+"\n";
                if(File.Exists(Current)&&new FileInfo(Current).Length+Encoding.UTF8.GetByteCount(line)>MaxBytes)
                    File.Move(Current,Previous,true);
                File.AppendAllText(Current,line,Encoding.UTF8);unavailable=false;
            }
            catch{unavailable=true;}
        }
    }
    // Match known fixed diagnostic formats only. All other input is discarded, not redacted heuristically.
    internal static void Observe(string message)
    {
        if(message=="WGC first approved frame received; capture is active.")Write("video.first");
        else if(message=="Session ended.")Write("session.end");
        else if(message.StartsWith("Session failed: ",StringComparison.Ordinal))Write("session.failed");
        else if(message.StartsWith("Selected-app capture failed (",StringComparison.Ordinal))Write("video.failure");
        else if(message.StartsWith("GPU audio stopped (",StringComparison.Ordinal)||message.StartsWith("Selected-app audio source failed (",StringComparison.Ordinal))Write("audio.failure");
        else if(message.StartsWith("Native GPU audio active:",StringComparison.Ordinal))Write("audio.active");
        else if(message=="Capture feed disconnected.")Write("capture.disconnected");
        else if(message=="Selected-app FFmpeg startup write timed out."||message=="Selected-app FFmpeg runtime write timed out.")Write("capture.timeout");
        else if(message=="Microphone state could not be confirmed; stopping capture for privacy."||message=="Microphone control failed; stopping capture for privacy.")Write("privacy.stop");
        else if(Regex.Match(message,@"^Capture process failed \(exit (-?\d+)\)\.$") is {Success:true} exit&&int.TryParse(exit.Groups[1].Value,out int ec))Write("capture.exit",ec);
        else if(Regex.Match(message,@"^Selected-app transport connected: (\d+)x(\d+) at (\d+) source FPS \(native GPU I420\)\.$") is {Success:true} transport&&int.TryParse(transport.Groups[1].Value,out int w)&&int.TryParse(transport.Groups[2].Value,out int h)&&int.TryParse(transport.Groups[3].Value,out int fps))Write("video.transport",w,h,fps);
    }
    internal static void SampleProcess(double cpuPercent,long workingSetBytes,int threads)=>Write("process.sample",cpuPercent,workingSetBytes,threads);
    internal static void Export(string destination)
    {
        lock(Gate)
        {
            if(!File.Exists(Current)&&!File.Exists(Previous))throw new IOException("No native diagnostic events have been recorded.");
            string full=Path.GetFullPath(destination);
            if(string.Equals(full,Current,StringComparison.OrdinalIgnoreCase)||string.Equals(full,Previous,StringComparison.OrdinalIgnoreCase))throw new IOException("Choose a separate export path.");
            using var output=new FileStream(full,FileMode.Create,FileAccess.Write,FileShare.None);
            foreach(var path in new[]{Previous,Current})
            {
                if(!File.Exists(path))continue;
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(input.Length>MaxBytes)throw new IOException("Diagnostic log size exceeded.");
                input.CopyTo(output);
            }
        }
    }
}

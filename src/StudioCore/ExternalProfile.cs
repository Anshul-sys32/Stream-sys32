using System.Globalization;
using System.Text.Json;

namespace StreamSys32.Studio;

public sealed record MigrationPlan(StreamingProfile Profile, string Source, IReadOnlyList<string> Notes, int SceneCount);

/// <summary>Read-only migration. Never copy credentials, source file paths, browser URLs or arbitrary settings.</summary>
public static class ExternalProfile
{
    private const int Limit = 1_048_576;
    private static readonly string[] SafeApps = ["live", "live2", "app", "rtmp", "publish"];
    private static string? SafeServer(string? raw)
    {
        if (raw is null || raw.Length>512 || !Uri.TryCreate(raw,UriKind.Absolute,out var uri) ||
            uri.Scheme is not ("rtmp" or "rtmps") || uri.HostNameType!=UriHostNameType.Dns ||
            uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0 ||
            !SafeApps.Contains(uri.AbsolutePath.Trim('/'),StringComparer.OrdinalIgnoreCase) ||
            uri.Port is not (-1 or 1935 or 443)) return null;
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }
    private static string? StringValue(JsonElement obj,string name) =>
        obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(name,out var p) && p.ValueKind==JsonValueKind.String?p.GetString():null;
    private static JsonElement Property(JsonElement obj,string name) =>
        obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(name,out var p)?p:default;
    private static int? Number(JsonElement obj,string name)
    {
        var p=Property(obj,name);
        return p.ValueKind==JsonValueKind.Number && p.TryGetInt32(out var n)?n:null;
    }
    private static int Count(JsonElement obj,string name)
    {
        var p=Property(obj,name);
        return p.ValueKind==JsonValueKind.Array?p.GetArrayLength():p.ValueKind==JsonValueKind.Object?p.EnumerateObject().Count():0;
    }
    private static JsonDocument Parse(string json)
    {
        if(string.IsNullOrWhiteSpace(json)||json.Length>Limit) throw new ArgumentException("Invalid JSON export length.");
        return JsonDocument.Parse(json,new JsonDocumentOptions {MaxDepth=32});
    }
    private static string? Encoder(string? value) => value?.ToLowerInvariant() switch {
        "x264" or "obs_x264" or "libx264" => "libx264",
        "nvenc" or "nvenc_h264" or "jim_nvenc" or "ffmpeg_nvenc" or "obs_nvenc_h264_tex" or "obs_nvenc_h264" or "h264_nvenc" => "h264_nvenc",
        "amd" or "amd_h264" or "h264_texture_amf" or "h264_amf" => "h264_amf",
        "qsv" or "qsv_h264" or "obs_qsv11" or "h264_qsv" => "h264_qsv",
        _ => null
    };
    private static StreamingProfile Build(StreamingProfile current,int? bitrate,int? fps,string? encoder,List<ProfileOutput> outputs,List<string> notes)
    {
        if(bitrate is not (>=500 and <=25000)) { bitrate=current.BitrateKbps; notes.Add("Video bitrate unavailable or unsupported; current value retained."); }
        if(!fps.HasValue||!ExperimentalCapture.ValidOutputFps(fps.Value)) { fps=current.Fps; notes.Add("Frame rate unavailable or unsupported; current value retained."); }
        if(encoder is null) { encoder=current.Encoder; notes.Add("Encoder unavailable or unsupported; current value retained."); }
        if(outputs.Count==0) notes.Add("No safely recognizable ingest endpoint; existing destination rows will be retained.");
        var profile=new StreamingProfile(1,"desktop",encoder,bitrate.Value,fps.Value,current.AudioDevice,outputs);
        _=ProfileCodec.Encode(profile);
        return profile;
    }
    public static MigrationPlan Obs(string ini,string? serviceJson,string? encoderJson,StreamingProfile current)
    {
        if(string.IsNullOrWhiteSpace(ini)||ini.Length>Limit) throw new ArgumentException("Invalid OBS profile.");
        var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string section="";
        foreach(var raw in ini.Split('\n'))
        {
            var line=raw.Trim().TrimStart('\uFEFF');
            if(line.Length==0||line.StartsWith('#')||line.StartsWith(';')) continue;
            if(line.StartsWith('[')&&line.EndsWith(']')) {section=line[1..^1];continue;}
            var equals=line.IndexOf('=');
            if(equals>0) fields[section+"/"+line[..equals].Trim()]=line[(equals+1)..].Trim();
        }
        string? Read(string key)=>fields.TryGetValue(key,out var value)?value:null;
        int? Int(string key)=>int.TryParse(Read(key),NumberStyles.None,CultureInfo.InvariantCulture,out var n)?n:null;
        if(!fields.Keys.Any(k=>k.StartsWith("Video/",StringComparison.OrdinalIgnoreCase)||
            k.StartsWith("SimpleOutput/",StringComparison.OrdinalIgnoreCase)||k.StartsWith("AdvOut/",StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Not a recognized OBS basic.ini.");
        var notes=new List<string>{"Compatible quality settings are converted to Stream-sys32 desktop capture. OBS is not required.",
            "No stream keys, OAuth tokens, devices, paths, scene content, plugins or per-track audio settings are transferred."};
        bool advanced=string.Equals(Read("Output/Mode"),"Advanced",StringComparison.OrdinalIgnoreCase);
        int? bitrate=advanced?null:Int("SimpleOutput/VBitrate");
        if(advanced&&encoderJson is not null)
        {
            using var doc=Parse(encoderJson);
            bitrate=Number(doc.RootElement,"bitrate");
        }
        int? fps=Int("Video/FPSType") switch {
            0=>Int("Video/FPSCommon"),
            1=>Int("Video/FPSInt"),
            2=>Int("Video/FPSDen")==1?Int("Video/FPSNum"):null,
            null=>Int("Video/FPSCommon"),
            _=>null
        };
        var encoder=Encoder(Read(advanced?"AdvOut/Encoder":"SimpleOutput/StreamEncoder"));
        var outputs=new List<ProfileOutput>();
        if(serviceJson is not null)
        {
            using var doc=Parse(serviceJson);
            var settings=Property(doc.RootElement,"settings");
            var server=SafeServer(StringValue(settings,"server"));
            if(server is not null) outputs.Add(new("Imported OBS output",server,false,false));
            else notes.Add("OBS server is automatic, unsupported or potentially credential-bearing; enter a clean RTMP(S) endpoint manually.");
        }
        if(Int("Video/OutputCX") is int w && Int("Video/OutputCY") is int h && outputs.Count>0)
            outputs[0]=outputs[0] with {Vertical=h>w};
        return new(Build(current,bitrate,fps,encoder,outputs,notes),"OBS profile",notes,0);
    }
    /// <summary>Conservative subset. Meld export format is not a stable published schema.</summary>
    public static MigrationPlan Meld(string json,StreamingProfile current)
    {
        using var doc=Parse(json);
        var root=doc.RootElement;
        var session=Property(root,"session");
        if(session.ValueKind!=JsonValueKind.Object) session=root;
        if(session.ValueKind!=JsonValueKind.Object || Property(session,"sources").ValueKind==JsonValueKind.Array &&
            Property(session,"scene_order").ValueKind==JsonValueKind.Array)
            throw new ArgumentException("Not a recognized Meld session.");
        int scenes=Count(session,"scenes");
        var outputsNode=Property(session,"outputs");
        if(scenes==0 && outputsNode.ValueKind!=JsonValueKind.Array && Count(session,"canvases")==0)
            throw new ArgumentException("Unsupported Meld export structure; no changes made.");
        var notes=new List<string>{"Experimental Meld JSON migration: only the explicit supported settings below are interpreted.",
            "Scenes, layers, media, transitions, effects and audio routing are not imported; native scene rendering is not implemented.",
            "Compatible settings are converted to Stream-sys32 desktop capture. Meld is not required.",
            "No stream keys, account tokens, arbitrary URLs or file paths are imported."};
        var settings=Property(session,"settings");
        var video=Property(settings,"video");
        if(video.ValueKind!=JsonValueKind.Object) video=Property(session,"video");
        var stream=Property(settings,"stream");
        if(stream.ValueKind!=JsonValueKind.Object) stream=Property(session,"stream");
        var outputs=new List<ProfileOutput>();
        int skipped=0;
        if(outputsNode.ValueKind==JsonValueKind.Array)
        {
            foreach(var output in outputsNode.EnumerateArray())
            {
                var server=SafeServer(StringValue(output,"server")??StringValue(output,"serverUrl"));
                if(server is null||outputs.Count>=16) {skipped++;continue;}
                var orientation=StringValue(output,"orientation");
                bool vertical=orientation is "portrait" or "vertical";
                outputs.Add(new($"Imported Meld output {outputs.Count+1}",server,vertical,false));
            }
        }
        if(skipped>0) notes.Add($"{skipped} output(s) skipped because endpoints or structure could not be safely mapped.");
        if(scenes>0) notes.Add($"{scenes} scene entries detected; scene entries are not imported.");
        if(outputs.Count==0 && Number(stream,"bitrateKbps")==null && Number(video,"fps")==null && Encoder(StringValue(stream,"encoder"))==null)
            throw new ArgumentException("Meld session detected, but no supported output or quality settings could be mapped. Original file unchanged.");
        return new(Build(current,Number(stream,"bitrateKbps"),Number(video,"fps"),Encoder(StringValue(stream,"encoder")),outputs,notes),"Meld session (experimental)",notes,scenes);
    }
}

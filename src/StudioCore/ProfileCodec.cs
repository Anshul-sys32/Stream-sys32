using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamSys32.Studio;

// Portable, credential-free profile. Never include tokens, key references, local executable paths or network addresses.
public sealed record ProfileOutput(string Label,string Server,bool Vertical,bool Enabled,[property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? BitrateOverride=null);
public sealed record StreamingProfile(int Version,string Capture,string Encoder,int BitrateKbps,int Fps,string AudioDevice,IReadOnlyList<ProfileOutput> Outputs);

public static class ProfileCodec
{
    private static readonly JsonSerializerOptions Options = new() {
        WriteIndented=true, MaxDepth=16, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };
    public static string Encode(StreamingProfile profile)
    {
        Validate(profile); return JsonSerializer.Serialize(profile,Options);
    }
    public static StreamingProfile Decode(string json)
    {
        if(string.IsNullOrWhiteSpace(json)||json.Length>1_048_576) throw new ArgumentException("Invalid profile length.");
        var profile=JsonSerializer.Deserialize<StreamingProfile>(json,Options)??throw new ArgumentException("Missing profile.");
        Validate(profile); return profile;
    }
    private static void Validate(StreamingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(profile.Version!=1 || profile.Capture is not ("obs" or "desktop") ||
            profile.Encoder is not ("auto" or "h264_nvenc" or "h264_amf" or "h264_qsv" or "libx264") ||
            profile.BitrateKbps is <500 or >25000 || !ExperimentalCapture.ValidOutputFps(profile.Fps) ||
            profile.AudioDevice is null || profile.AudioDevice.Length>256 || profile.Outputs is null || profile.Outputs.Count>16)
            throw new ArgumentException("Unsupported profile configuration.");
        foreach(var output in profile.Outputs)
        {
            if(output is null || string.IsNullOrWhiteSpace(output.Label)||output.Label.Length>120 ||
                output.Server is null || output.Server.Length>512 || output.BitrateOverride.HasValue&&!BitrateGroups.Valid(output.BitrateOverride.Value))
                throw new ArgumentException("Invalid output.");
            if(string.IsNullOrEmpty(output.Server)&&!output.Enabled) continue;
            if(!Uri.TryCreate(output.Server,UriKind.Absolute,out var uri)||uri.Scheme is not ("rtmp" or "rtmps")||
                uri.HostNameType!=UriHostNameType.Dns||!string.IsNullOrEmpty(uri.UserInfo)||!string.IsNullOrEmpty(uri.Query)||
                !string.IsNullOrEmpty(uri.Fragment)||string.IsNullOrWhiteSpace(uri.AbsolutePath.Trim('/')))
                throw new ArgumentException("Output server must be an ingest endpoint without credentials.");
        }
    }
}

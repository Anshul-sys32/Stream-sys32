using System.Text.Json;
using System.Text.RegularExpressions;
namespace StreamSys32.Studio;
public sealed record SceneText(string Template,int FontSize=48,string Color="#FFFFFF",bool Bold=true,string Alignment="center")
{
    public void Validate()
    {
        if(Template==null||Template.Length>512||Template.Any(c=>char.IsControl(c)&&c!='\n')||FontSize is <12 or >200||
            Color==null||!Regex.IsMatch(Color,@"\A#[0-9a-fA-F]{6}\z")||Alignment is not ("left" or "center" or "right")||
            SceneLiveValues.Keys(Template).Length>16||SceneLiveValues.Keys(Template).Any(k=>k.Length>64))throw new ArgumentException("Invalid text style or template.");
    }
}
public sealed class SceneLiveValues
{
    private static readonly Regex Token=new(@"\{\{([a-z][a-z0-9_-]*(?:\.[a-z0-9_-]+)*)\}\}",RegexOptions.CultureInvariant);
    private readonly object gate=new();
    private readonly HashSet<string> allowed;
    private Dictionary<string,string> external=new(StringComparer.Ordinal),tracker=new(StringComparer.Ordinal),manual=new(StringComparer.Ordinal);
    private long version;
    public SceneLiveValues(IEnumerable<string> keys)
    {
        allowed=keys.ToHashSet(StringComparer.Ordinal);
        if(allowed.Count>64||allowed.Any(k=>!ValidKey(k)))throw new ArgumentException("Use at most 64 valid bindings.");
    }
    internal static bool ValidKey(string key)=>key.Length is >0 and <=64&&Regex.IsMatch(key,@"\A[a-z][a-z0-9_-]*(?:\.[a-z0-9_-]+)*\z");
    private static bool ValidValue(string value)=>value.Length<=160&&!value.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format);
    public static string[] Keys(string template)=>Token.Matches(template).Cast<Match>().Select(m=>m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
    public string[] AllowedKeys=>allowed.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
    public (long Version,IReadOnlyDictionary<string,string> Values) Snapshot()
    {
        lock(gate){var values=new Dictionary<string,string>(external,StringComparer.Ordinal);foreach(var kv in tracker)values[kv.Key]=kv.Value;foreach(var kv in manual)values[kv.Key]=kv.Value;return(version,values);}
    }
    public bool SetManual(string key,string? value)
    {
        if(!allowed.Contains(key)||value!=null&&!ValidValue(value))return false;
        lock(gate){if(value==null){if(manual.Remove(key))version++;}else if(!manual.TryGetValue(key,out var old)||old!=value){manual[key]=value;version++;}return true;}
    }
    public void ApplyJson(byte[] bytes,bool valorantTracker=false)
    {
        if(bytes.Length is <2 or >16384)throw new ArgumentException("Invalid data size.");
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=3});
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Count()!=2||root.GetProperty("schema").GetInt32()!=1||root.GetProperty("values").ValueKind!=JsonValueKind.Object)throw new ArgumentException("Invalid schema.");
        var next=new Dictionary<string,string>(StringComparer.Ordinal);var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in root.GetProperty("values").EnumerateObject())
        {
            if(seen.Count>=64||!seen.Add(p.Name)||!ValidKey(p.Name)||p.Value.ValueKind!=JsonValueKind.String)throw new ArgumentException("Invalid field.");
            var v=p.Value.GetString()!;if(!ValidValue(v))throw new ArgumentException("Invalid value.");
            if(allowed.Contains(p.Name)&&(!valorantTracker||ValorantTrackerStats.Keys.Contains(p.Name,StringComparer.Ordinal)))next.Add(p.Name,v);
        }
        lock(gate){var previous=valorantTracker?tracker:external;if(previous.Count!=next.Count||next.Any(kv=>!previous.TryGetValue(kv.Key,out var old)||old!=kv.Value)){if(valorantTracker)tracker=next;else external=next;version++;}}
    }
    public static string Resolve(string template,IReadOnlyDictionary<string,string> values)
    {
        var result=Token.Replace(template,m=>values.TryGetValue(m.Groups[1].Value,out var v)?v:"—");
        return result.Length>1024?result[..1024]:result;
    }
}
public sealed record SceneImageBinding(string Key,IReadOnlyDictionary<string,string> Assets,string? Fallback=null)
{
    public void Validate()
    {
        if(Key==null||!SceneLiveValues.ValidKey(Key)||Assets==null||Assets.Count is <1 or >32||
            Assets.Any(kv=>!ValidId(kv.Key)||string.IsNullOrWhiteSpace(kv.Value)||kv.Value.Length>1024||kv.Value.Any(char.IsControl)||!System.IO.Path.IsPathFullyQualified(kv.Value))||
            Fallback!=null&&!Assets.ContainsKey(Fallback))throw new ArgumentException("Invalid image binding or asset map.");
    }
    public static bool ValidId(string id)=>id!=null&&id.Length is >0 and <=64&&Regex.IsMatch(id,@"\A[a-z0-9][a-z0-9_-]*\z");
    public string? Select(IReadOnlyDictionary<string,string> values)=>values.TryGetValue(Key,out var id)&&ValidId(id)&&Assets.ContainsKey(id)?id:Fallback;
}

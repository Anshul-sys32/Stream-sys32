using System.Net;
using System.Net.Sockets;

namespace StreamSys32.Studio;

public sealed record BrowserSceneSource(string Url,int ViewportWidth=800,int ViewportHeight=450,int RefreshFps=5)
{
    public void Validate()
    {
        if(Url==null||Url.Length>2048||Url.Any(char.IsControl)||!Uri.TryCreate(Url,UriKind.Absolute,out var uri)||!Allowed(uri,uri)||
            ViewportWidth is <64 or >1920||ViewportHeight is <64 or >1920||(long)ViewportWidth*ViewportHeight>1920L*1080||RefreshFps is <1 or >5)
            throw new ArgumentException("Use an HTTPS overlay (or explicit loopback HTTP URL), a viewport up to 1920×1080 pixels in either orientation, and 1–5 FPS.");
    }
    public static bool Allowed(Uri target,Uri source)
    {
        if(!target.IsAbsoluteUri||!string.IsNullOrEmpty(target.UserInfo)||string.IsNullOrEmpty(target.Host))return false;
        if(target.IsLoopback)return source.IsLoopback&&target.Scheme==source.Scheme&&target.Host==source.Host&&target.Port==source.Port&&target.Scheme is ("http" or "https");
        if(target.Scheme!="https")return false;
        // Do not allow literal private-network targets from web overlays. Browser sandbox and TLS remain enabled.
        if(IPAddress.TryParse(target.Host.Trim('[',']'),out var ip))
        {
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(IPAddress.IsLoopback(ip))return false;
            if(ip.AddressFamily==AddressFamily.InterNetwork)
            {
                var b=ip.GetAddressBytes();
                if(b[0] is 0 or 10 or 127 or >=224||b[0]==169&&b[1]==254||b[0]==172&&b[1] is >=16 and <=31||b[0]==192&&b[1]==168||b[0]==100&&b[1] is >=64 and <=127)return false;
            }
            else if(ip.IsIPv6LinkLocal||ip.IsIPv6SiteLocal||ip.IsIPv6Multicast||ip.Equals(IPAddress.IPv6Any)||(ip.GetAddressBytes()[0]&0xfe)==0xfc)return false;
        }
        return !target.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase)&&target.Host.Contains('.');
    }
    public static BrowserSceneSource[] Collect(IEnumerable<SceneLayout> layouts)
    {
        var sources=layouts.SelectMany(l=>l.Layers).Where(l=>l.Visible&&l.Source==LayoutSource.Browser).Select(l=>l.Browser!).Distinct().ToArray();
        foreach(var source in sources)source.Validate();
        if(sources.Length>4||sources.Sum(s=>(long)s.ViewportWidth*s.ViewportHeight)>4L*1920*1080)
            throw new ArgumentException("Use at most four distinct browser overlays per streaming session.");
        return sources;
    }
}

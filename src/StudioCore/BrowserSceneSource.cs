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
        if(!target.IsAbsoluteUri||!source.IsAbsoluteUri||!string.IsNullOrEmpty(target.UserInfo)||!string.IsNullOrEmpty(source.UserInfo)||string.IsNullOrEmpty(target.Host))return false;
        static bool Loopback(Uri u)=>u.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
        static bool Web(Uri u)
        {
            if(Loopback(u))return u.Scheme is "http" or "https";
            if(u.Scheme!="https"||u.HostNameType!=UriHostNameType.Dns)return false;
            string h=u.IdnHost;
            return h.Length<=253&&h.Contains('.')&&!h.StartsWith('.')&&!h.EndsWith('.')&&
                !new[]{".local",".localhost",".internal",".lan",".home"}.Any(s=>h.EndsWith(s,StringComparison.OrdinalIgnoreCase))&&
                h[(h.LastIndexOf('.')+1)..].Any(char.IsAsciiLetter)&&h.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '-');
        }
        return Web(target)&&Web(source)&&(!Loopback(target)||Loopback(source)&&target.Scheme==source.Scheme&&target.Host==source.Host&&target.Port==source.Port);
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

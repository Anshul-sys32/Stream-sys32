namespace StreamSys32.Studio;

// Only a user-supplied, official HTTPS overlay URL. No scraping or profile navigation.
// Tracker's overlay editor may use a dedicated subdomain; do not guess endpoint templates.
public static class TrackerOverlayUrl
{
    public static bool IsAllowed(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>2048||value.Any(char.IsControl)||!Uri.TryCreate(value,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo.Length!=0||!BrowserSceneSource.Allowed(uri,uri))return false;
        var host=uri.IdnHost;
        var parts=uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if(parts.Any(p=>Uri.UnescapeDataString(p).Equals("profile",StringComparison.OrdinalIgnoreCase)||Uri.UnescapeDataString(p).Equals("login",StringComparison.OrdinalIgnoreCase)||Uri.UnescapeDataString(p).Equals("account",StringComparison.OrdinalIgnoreCase)))return false;
        if(host.Equals("overlay.tracker.gg",StringComparison.OrdinalIgnoreCase)||host.Equals("overlays.tracker.gg",StringComparison.OrdinalIgnoreCase))return parts.Length>0;
        return (host.Equals("tracker.gg",StringComparison.OrdinalIgnoreCase)||host.Equals("www.tracker.gg",StringComparison.OrdinalIgnoreCase))&&parts.Length>=2&&(parts[0].Equals("overlay",StringComparison.OrdinalIgnoreCase)||parts[0].Equals("overlays",StringComparison.OrdinalIgnoreCase))&&!parts[1].Equals("editor",StringComparison.OrdinalIgnoreCase);
    }
}

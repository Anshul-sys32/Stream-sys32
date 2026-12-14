namespace StreamSys32.Studio;

// Windows URL-handler IDs identify a browser family, not an executable or command.
public enum BrowserFamily { Unknown, Brave, Chrome, Edge, Vivaldi, Opera, OperaGx, Firefox }
public static class BrowserCompatibility
{
    public static BrowserFamily Select(IReadOnlyList<BrowserFamily> associations,IReadOnlyCollection<BrowserFamily> installed)
    {
        foreach(var family in associations)
        {
            if(family==BrowserFamily.Firefox)return BrowserFamily.Unknown;
            if(family!=BrowserFamily.Unknown&&installed.Contains(family))return family;
        }
        // A stale registration is not evidence that an arbitrary installed browser
        // is the user's preference. Select a sole supported installation only.
        var candidates=installed.Where(f=>f!=BrowserFamily.Unknown&&f!=BrowserFamily.Firefox).Distinct().ToArray();
        return candidates.Length==1?candidates[0]:BrowserFamily.Unknown;
    }
    public static BrowserFamily Classify(string? progId)
    {
        string id=progId?.Trim().ToLowerInvariant()??"";
        if(id.StartsWith("bravehtml",StringComparison.Ordinal))return BrowserFamily.Brave;
        if(id.StartsWith("chromehtml",StringComparison.Ordinal))return BrowserFamily.Chrome;
        if(id.StartsWith("msedgehtm",StringComparison.Ordinal))return BrowserFamily.Edge;
        if(id.StartsWith("vivaldihtm",StringComparison.Ordinal))return BrowserFamily.Vivaldi;
        if(id.StartsWith("operagx",StringComparison.Ordinal))return BrowserFamily.OperaGx;
        if(id.StartsWith("operastable",StringComparison.Ordinal)||id.StartsWith("operahtml",StringComparison.Ordinal))return BrowserFamily.Opera;
        if(id.StartsWith("firefoxurl",StringComparison.Ordinal)||id.StartsWith("firefoxhtml",StringComparison.Ordinal))return BrowserFamily.Firefox;
        return BrowserFamily.Unknown;
    }
}

namespace StreamSys32.Studio;

public static class StreamShareLinks
{
    // Never derive a viewer URL from an ingest address, stream key or OAuth token.
    public static string? YouTube(string? id,string? privacy)
    {
        if(privacy is not ("public" or "unlisted")||id is null||id.Length!=11||
            id.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'&&c!='_'))return null;
        return "https://www.youtube.com/watch?v="+id;
    }

    public static string? Channel(string platform,string? loginOrSlug)
    {
        if(string.IsNullOrEmpty(loginOrSlug)||loginOrSlug.Length>100||
            loginOrSlug.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-')||
            !char.IsAsciiLetterOrDigit(loginOrSlug[0]))return null;
        if(platform=="Twitch"&&loginOrSlug.Contains('-'))return null;
        return platform switch
        {
            "Twitch"=>"https://www.twitch.tv/"+loginOrSlug,
            "Kick"=>"https://kick.com/"+loginOrSlug,
            _=>null
        };
    }
}

namespace StreamSys32.Studio;

public static class YouTubeStudioLinks
{
    // Only a YouTube video/broadcast ID is accepted as a path segment.
    public static string LiveControlRoom(string? broadcastId)
    {
        const string fallback = "https://www.youtube.com/livestreaming";
        if (broadcastId is null || broadcastId.Length != 11 ||
            broadcastId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            return fallback;
        return "https://studio.youtube.com/video/" + broadcastId + "/livestreaming";
    }
}

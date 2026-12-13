using System.Text.Json;

namespace StreamSys32.Studio;

// Declarative extension configuration; the host alone controls navigation and rendering.
public sealed record TrackerWidgetConfiguration(string PlayerSearchUrl,string EditorUrl,int ViewportWidth,int ViewportHeight,int RefreshFps)
{
    public void Validate()
    {
        // Do not turn a data-only extension into an arbitrary navigation provider.
        if(PlayerSearchUrl!="https://tracker.gg/valorant"||EditorUrl!="https://tracker.gg/overlays")
            throw new ArgumentException("Unsupported tracker provider URLs.");
        new BrowserSceneSource(EditorUrl,ViewportWidth,ViewportHeight,RefreshFps).Validate();
    }
    public static TrackerWidgetConfiguration Read(JsonElement widget)
    {
        var result=new TrackerWidgetConfiguration(
            widget.GetProperty("playerSearchUrl").GetString()!,
            widget.GetProperty("editorUrl").GetString()!,
            widget.GetProperty("viewportWidth").GetInt32(),
            widget.GetProperty("viewportHeight").GetInt32(),
            widget.GetProperty("refreshFps").GetInt32());
        result.Validate();return result;
    }
}

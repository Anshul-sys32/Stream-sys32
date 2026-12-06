namespace StreamSys32.Studio;

public enum WorkspaceLevel { QuickStream, Studio, Advanced }
public enum SourceKind { Window, Display, Camera, Image, Text, Media, Browser, Microphone, ApplicationAudio, NestedScene }
public enum PublishPath { Direct, SelectedInterface, AndroidRelay }

public sealed record Source(Guid Id, string Name, SourceKind Kind);
public sealed record Layer(Guid SourceId, double X, double Y, double Width, double Height, bool Visible = true);
public sealed record Scene(Guid Id, string Name, IReadOnlyList<Layer> Layers);
public sealed record Canvas(Guid Id, string Name, int Width, int Height, Guid SceneId);
public sealed record AudioMix(Guid Id, string Name);
public sealed record EncodeProfile(string Codec, int Width, int Height, int Fps, int VideoKbps, string AudioCodec, int AudioKbps);
public sealed record Destination(Guid Id, string Name, Guid CanvasId, Guid AudioMixId, EncodeProfile Encoding, PublishPath Path, bool Enabled = true);
public sealed record EncoderGroup(Guid CanvasId, Guid AudioMixId, EncodeProfile Encoding, IReadOnlyList<Guid> DestinationIds);
public sealed record StudioProject(IReadOnlyList<Source> Sources, IReadOnlyList<Scene> Scenes, IReadOnlyList<Canvas> Canvases, IReadOnlyList<AudioMix> AudioMixes, IReadOnlyList<Destination> Destinations);

public static class OutputPlanner
{
    // Configuration-only: no capture, encoding, socket or publisher is started here.
    // Share an encoder only when canvas, mix and complete encoding profile match.
    public static IReadOnlyList<EncoderGroup> Plan(StudioProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var sources = project.Sources.ToDictionary(s => s.Id);
        var scenes = project.Scenes.ToDictionary(s => s.Id);
        var canvases = project.Canvases.ToDictionary(c => c.Id);
        var mixes = project.AudioMixes.ToDictionary(m => m.Id);
        _ = project.Destinations.ToDictionary(d => d.Id);

        foreach (var scene in scenes.Values)
            foreach (var layer in scene.Layers)
            {
                if (!sources.ContainsKey(layer.SourceId))
                    throw new ArgumentException("Scene references a missing source.");
                if (!double.IsFinite(layer.X) || !double.IsFinite(layer.Y) ||
                    !double.IsFinite(layer.Width) || !double.IsFinite(layer.Height) ||
                    layer.Width <= 0 || layer.Height <= 0)
                    throw new ArgumentException("Invalid layer geometry.");
            }

        foreach (var canvas in canvases.Values)
            if (canvas.Width <= 0 || canvas.Height <= 0 || !scenes.ContainsKey(canvas.SceneId))
                throw new ArgumentException("Invalid canvas or missing scene.");

        var enabled = project.Destinations.Where(d => d.Enabled).ToArray();
        foreach (var destination in enabled)
        {
            var p = destination.Encoding;
            if (!canvases.ContainsKey(destination.CanvasId) || !mixes.ContainsKey(destination.AudioMixId))
                throw new ArgumentException("Destination references a missing canvas or mix.");
            if (p.Width <= 0 || p.Height <= 0 || p.Fps <= 0 || p.VideoKbps <= 0 || p.AudioKbps <= 0 ||
                string.IsNullOrWhiteSpace(p.Codec) || string.IsNullOrWhiteSpace(p.AudioCodec))
                throw new ArgumentException("Invalid encode profile.");
        }

        return enabled.GroupBy(d => (d.CanvasId, d.AudioMixId, d.Encoding))
            .Select(g => new EncoderGroup(g.Key.CanvasId, g.Key.AudioMixId, g.Key.Encoding,
                g.Select(d => d.Id).ToArray())).ToArray();
    }
}

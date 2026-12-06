using StreamSys32.Studio;

void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
var source = new Source(Guid.NewGuid(), "Game", SourceKind.Window);
var scene = new Scene(Guid.NewGuid(), "Gameplay", new[] { new Layer(source.Id, 0, 0, 1920, 1080) });
var canvas = new Canvas(Guid.NewGuid(), "Landscape", 1920, 1080, scene.Id);
var portrait = new Canvas(Guid.NewGuid(), "Portrait", 1080, 1920, scene.Id);
var mix = new AudioMix(Guid.NewGuid(), "Live");
var profile = new EncodeProfile("h264", 1920, 1080, 60, 6000, "aac", 160);
var a = new Destination(Guid.NewGuid(), "A", canvas.Id, mix.Id, profile, PublishPath.Direct);
var b = a with { Id = Guid.NewGuid(), Name = "B", Path = PublishPath.AndroidRelay };
var c = a with { Id = Guid.NewGuid(), Name = "C", CanvasId = portrait.Id, Encoding = profile with { Width = 1080, Height = 1920 } };
var disabled = a with { Id = Guid.NewGuid(), Enabled = false };
var project = new StudioProject(new[] { source }, new[] { scene }, new[] { canvas, portrait }, new[] { mix }, new[] { a,b,c,disabled });
var plan = OutputPlanner.Plan(project);
Check(plan.Count == 2, "Compatible destinations must share; distinct canvas must split.");
Check(plan.Any(g => g.DestinationIds.Count == 2 && g.DestinationIds.Contains(a.Id) && g.DestinationIds.Contains(b.Id)), "Direct and relay should share compatible encoding.");
Check(!plan.SelectMany(g => g.DestinationIds).Contains(disabled.Id), "Disabled output excluded.");
Check(OutputPlanner.Plan(project with { Destinations = new[] { a, b with { Encoding = profile with { VideoKbps = 3500 } } } }).Count == 2, "Different bitrate requires separate group.");
try
{
    OutputPlanner.Plan(project with { Sources = Array.Empty<Source>() });
    throw new Exception("Missing source should be rejected.");
}
catch (ArgumentException) { }
Console.WriteLine("Studio model smoke tests passed.");

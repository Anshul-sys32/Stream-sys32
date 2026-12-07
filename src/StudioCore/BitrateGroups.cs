namespace StreamSys32.Studio;

// Identical orientation and bitrate share an encoded feed, regardless of provider.
public readonly record struct BitrateFeed(bool Vertical,int Kbps);
public static class BitrateGroups
{
    public const int MaxFeeds=4;
    public static bool Valid(int kbps)=>kbps is >=500 and <=25000;
    public static int? ParseOverride(string text)
    {
        if(string.IsNullOrWhiteSpace(text))return null;
        if(!int.TryParse(text,out int kbps)||!Valid(kbps))
            throw new ArgumentException("Destination bitrate must be blank (default) or 500–25000 kbps.");
        return kbps;
    }
    public static BitrateFeed[] Plan(IEnumerable<BitrateFeed> destinations,int? recordingKbps=null)
    {
        var inputs=destinations.ToArray();
        if(inputs.Length>16||inputs.Any(x=>!Valid(x.Kbps))||recordingKbps.HasValue&&!Valid(recordingKbps.Value))
            throw new ArgumentException("Invalid destination bitrate or count.");
        var result=inputs.Concat(recordingKbps.HasValue?new[]{new BitrateFeed(false,recordingKbps.Value)}:Array.Empty<BitrateFeed>())
            .Distinct().OrderBy(x=>x.Vertical).ThenByDescending(x=>x.Kbps).ToArray();
        if(result.Length>MaxFeeds)throw new ArgumentException("At most four distinct orientation/bitrate encoder groups are supported. Match some destination rates or disable outputs.");
        return result;
    }
    // Composition is shared per orientation, with one output label per encoder group.
    public static string SplitComposed(IReadOnlyList<BitrateFeed> groups)
    {
        var orientations=groups.Select(x=>x.Vertical).Distinct().ToArray();
        return string.Join(";",orientations.Select((vertical,i)=>{
            var indices=Enumerable.Range(0,groups.Count).Where(j=>groups[j].Vertical==vertical).ToArray();
            return $"[out{i}]"+(indices.Length==1?"null":"split="+indices.Length)+string.Concat(indices.Select(j=>$"[enc{j}]"));
        }));
    }
}

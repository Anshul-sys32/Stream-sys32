namespace StreamSys32.Studio;

public static class ExperimentalCapture
{
    public static int AppSourceFps(int outputFps,int limit)
    {
        if(limit is not (15 or 20 or 30)||outputFps is not (30 or 60))throw new ArgumentException("Invalid capture FPS.");
        return Math.Min(outputFps,limit);
    }

    // Resize and convert once per orientation, then split for distinct rate groups.
    // Hardware frames remain hardware frames. No changes to scene or audio graph.
    public static string SharedVideoGraph(IReadOnlyList<BitrateFeed> groups,VideoPipeline pipeline,int height,string encoder)
    {
        if(groups.Count is <1 or >BitrateGroups.MaxFeeds)throw new ArgumentException("Invalid encoder groups.");
        var orientations=groups.Select(g=>g.Vertical).Distinct().ToArray();
        if(pipeline!=VideoPipeline.Compatible&&orientations.Any(v=>v))throw new ArgumentException("Hardware/RGB path currently supports horizontal output only.");
        var chains=new List<string>();
        if(orientations.Length>1)chains.Add("[0:v]split="+orientations.Length+string.Concat(Enumerable.Range(0,orientations.Length).Select(i=>$"[src{i}]")));
        for(int i=0;i<orientations.Length;i++)
        {
            var size=GpuVideoPipeline.Size(orientations[i],height);
            var filter=GpuVideoPipeline.Filter(pipeline,size.W,size.H,encoder);
            if(string.IsNullOrEmpty(filter))filter="null";
            var matching=Enumerable.Range(0,groups.Count).Where(j=>groups[j].Vertical==orientations[i]).ToArray();
            chains.Add((orientations.Length==1?"[0:v]":$"[src{i}]")+filter+(matching.Length>1?",split="+matching.Length:"")+string.Concat(matching.Select(j=>$"[enc{j}]")));
        }
        return string.Join(";",chains);
    }
    public static double? CpuPercent(double cpuMilliseconds,double elapsedMilliseconds,int logicalProcessors)
        =>elapsedMilliseconds<=0||cpuMilliseconds<0||logicalProcessors<=0?null:Math.Clamp(cpuMilliseconds/elapsedMilliseconds/logicalProcessors*100,0,100);
}

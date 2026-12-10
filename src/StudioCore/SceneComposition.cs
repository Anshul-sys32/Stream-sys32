using System.Globalization;

namespace StreamSys32.Studio;

public sealed record LayoutFeed(SceneLayout Layout,IReadOnlyDictionary<int,int> MediaInputs);

/// <summary>Only validated numeric transforms and generated labels reach FFmpeg filter syntax.</summary>
public static class SceneComposition
{
    public static string Build(IReadOnlyList<LayoutFeed> feeds,int cameraInput=-1,int breakInput=-1,int controlPort=0,bool defaultFit=false,int endingInput=-1,bool breakEnabled=false,bool cameraEnabled=false,bool endingEnabled=false,int outputHeight=1080)
    {
        if(feeds.Count is <1 or >2||feeds.Select(f=>f.Layout.Vertical).Distinct().Count()!=feeds.Count||controlPort is <0 or >65535)
            throw new ArgumentException("Invalid composition feeds.");
        var graph=new List<string>();
        var cameraLabels=new List<string>();var screenLabels=new List<string>();var breakLabels=new List<string>();var endingLabels=new List<string>();
        for(int i=0;i<feeds.Count;i++)
        {
            var f=feeds[i];f.Layout.Validate();screenLabels.Add($"d{i}");
            if(cameraInput>=0)
            {
                cameraLabels.Add($"cfull{i}");
                if(f.Layout.Layers.Any(x=>x.Source==LayoutSource.Camera&&x.Visible))cameraLabels.Add($"cpip{i}");
            }
            if(breakInput>=0)breakLabels.Add($"b{i}");
            if(endingInput>=0)endingLabels.Add($"e{i}");
        }
        void Source(int index,string filters,List<string> labels)
        {
            if(labels.Count==0)return;
            graph.Add($"[{index}:v]{filters.TrimEnd(',')}"+(labels.Count==1?$"[{labels[0]}]":$",split={labels.Count}"+string.Concat(labels.Select(l=>$"[{l}]"))));
        }
        string control=controlPort>0?$"zmq=bind_address='tcp\\://127.0.0.1\\:{controlPort}',":"";
        Source(0,control+"setpts=PTS-STARTPTS,",screenLabels);
        Source(cameraInput,"setpts=PTS-STARTPTS,",cameraLabels);
        Source(breakInput,"setpts=PTS-STARTPTS,",breakLabels);
        Source(endingInput,"setpts=PTS-STARTPTS,",endingLabels);
        string FullFit(int w,int h)=>$"scale={w}:{h}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p";
        string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
        for(int i=0;i<feeds.Count;i++)
        {
            var f=feeds[i];var scene=f.Layout;var (w,h)=GpuVideoPipeline.Size(scene.Vertical,outputHeight);
            string current=$"base{i}";
            bool showScreen=!defaultFit&&scene.Layers.Any(l=>l.Source==LayoutSource.Screen&&l.Visible);
            if(defaultFit)graph.Add($"[d{i}]"+FullFit(w,h)+$"[{current}]");
            else
            {
                if(showScreen)graph.Add($"[d{i}]split=2[clock{i}][screen{i}]");
                graph.Add($"[{(showScreen?$"clock{i}":$"d{i}")}]"+LayoutFilters.Background(w,h)+$"[{current}]");
            }
            for(int j=0;j<scene.Layers.Count;j++)
            {
                var layer=scene.Layers[j];
                if(outputHeight==720)
                {
                    // Preserve editor coordinates proportionally, aligning to
                    // even pixels so chroma-subsampled overlays fit the canvas.
                    int x=(layer.X*2/3)&~1,y=(layer.Y*2/3)&~1;
                    int right=((layer.X+layer.Width)*2/3)&~1,bottom=((layer.Y+layer.Height)*2/3)&~1;
                    layer=layer with {X=x,Y=y,Width=right-x,Height=bottom-y};
                }
                if(!layer.Visible)continue;
                if(layer.Source is LayoutSource.Text or LayoutSource.DynamicImage or LayoutSource.Browser)throw new ArgumentException("Bound layers must be staged as static images for FFmpeg.");
                string source;
                if(layer.Source==LayoutSource.Screen){if(defaultFit)continue;source=$"screen{i}";}
                else if(layer.Source==LayoutSource.Camera)
                {
                    if(cameraInput<0)continue;
                    source=$"cpip{i}";
                }
                else
                {
                    if(!f.MediaInputs.TryGetValue(j,out int input)||input<2)throw new ArgumentException("Missing media source.");
                    source=$"media{i}_{j}";
                    graph.Add($"[{input}:v]setpts=PTS-STARTPTS[{source}]");
                }
                string transformed=$"layer{i}_{j}",output=$"stack{i}_{j}";
                graph.Add($"[{source}]"+LayoutFilters.Transform(layer,true)+$"[{transformed}]");
                graph.Add($"[{current}][{transformed}]overlay=x={N(layer.X)}:y={N(layer.Y)}:eof_action=repeat:repeatlast=1:shortest=0[{output}]");
                current=output;
            }
            // Existing full-camera and break controls remain above all editable layers.
            if(cameraInput>=0)
            {
                graph.Add($"[cfull{i}]"+FullFit(w,h)+$"[cam{i}]");
                graph.Add($"[{current}][cam{i}]overlay@camera{i}=enable={(cameraEnabled?1:0)}:repeatlast=1:eof_action=repeat[full{i}]");
                current=$"full{i}";
            }
            if(breakInput>=0)
            {
                graph.Add($"[b{i}]"+FullFit(w,h)+$"[slide{i}]");
                graph.Add($"[{current}][slide{i}]overlay@break{i}=enable={(breakEnabled?1:0)}:repeatlast=1:eof_action=repeat[brk{i}]");
                current=$"brk{i}";
            }
            if(endingInput>=0)
            {
                graph.Add($"[e{i}]"+FullFit(w,h)+$"[endSlide{i}]");
                graph.Add($"[{current}][endSlide{i}]overlay@ending{i}=enable={(endingEnabled?1:0)}:repeatlast=1:eof_action=repeat[end{i}]");
                current=$"end{i}";
            }
            graph.Add($"[{current}]format=yuv420p,setsar=1[out{i}]");
        }
        return string.Join(";",graph);
    }
}

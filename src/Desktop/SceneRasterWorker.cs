using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;
namespace StreamSys32.Desktop;
internal sealed class SceneRasterWorker : IDisposable
{
    internal sealed record Frame(byte[] Pixels,int Width,int Height,long Revision);
    private readonly CaptureConfig config;
    private readonly bool vertical;
    private readonly int group;
    private readonly CancellationTokenSource stop=new();
    private readonly TaskCompletionSource<bool> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread thread;
    private readonly Frame?[] text=new Frame?[10],custom=new Frame?[4];
    private int requested=-1;
    private long revision;
    private Exception? failure;
    internal SceneRasterWorker(CaptureConfig config,bool vertical,int group,CancellationToken token)
    {
        this.config=config;this.vertical=vertical;this.group=group;
        thread=new Thread(Run){IsBackground=true,Name="SYS32 scene raster"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        try{ready.Task.WaitAsync(TimeSpan.FromSeconds(20),token).GetAwaiter().GetResult();}catch{Dispose();throw;}
    }
    internal Frame? Text(int slot)=>Volatile.Read(ref text[slot]);
    internal Frame? Custom(int index)=>Volatile.Read(ref custom[index]);
    internal void Select(int index)=>Volatile.Write(ref requested,index);
    internal void Check(){if(Volatile.Read(ref failure) is {} e)throw new IOException("Scene raster worker failed.",e);}
    private Frame Make(BitmapSource bitmap){var p=SceneTextRaster.Pixels(bitmap);return new(p.Pixels,p.Width,p.Height,++revision);}
    private sealed class Media : IDisposable
    {
        internal readonly LayoutLayer Layer;
        private readonly BitmapSource? image;
        private readonly Dictionary<string,BitmapSource> bound=new(StringComparer.Ordinal);
        private BitmapSource? blank;
        private readonly BrowserSceneFrames? browsers;
        private long browserSeen=-1;
        internal bool BrowserChanged=>Layer.Browser is {} source&&(browsers?.Read(source)?.Revision??0)!=browserSeen;
        private readonly NativeSceneMedia.Animation? animation;
        private int prior=-1;
        private BitmapSource? gif,textBitmap;
        private string? textValue;
        internal Media(LayoutLayer layer,BrowserSceneFrames? browsers)
        {
            Layer=layer;this.browsers=browsers;
            if(layer.Source==LayoutSource.Browser)blank=BoundImageMedia.Blank();
            if(layer.ImageBinding is {} binding){blank=BoundImageMedia.Blank();foreach(var kv in binding.Assets)bound.Add(kv.Key,BoundImageMedia.Load(kv.Value));}
            if(layer.Source==LayoutSource.Gif)animation=NativeSceneMedia.DecodeGif(layer.Path!);
            if(layer.Source==LayoutSource.Image)
            {
                using var file=new FileStream(layer.Path!,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(file.Length is <8 or >20_000_000)throw new IOException("Invalid scene image.");
                var decoder=BitmapDecoder.Create(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                if(decoder is not (PngBitmapDecoder or JpegBitmapDecoder)||decoder.Frames.Count!=1)throw new IOException("Invalid scene image.");
                var frame=decoder.Frames[0];if(frame.PixelWidth is <2 or >4096||frame.PixelHeight is <2 or >4096)throw new IOException("Invalid scene dimensions.");
                var bmp=new FormatConvertedBitmap(frame,PixelFormats.Pbgra32,null,0);bmp.Freeze();image=bmp;
            }
        }
        internal long Bytes=>Layer.Browser is {} source?(long)source.ViewportWidth*source.ViewportHeight*4:bound.Count>0?bound.Values.Sum(b=>(long)b.PixelWidth*b.PixelHeight*4)+4096:animation!=null?(long)animation.Width*animation.Height*4*animation.Count:image!=null?(long)image.PixelWidth*image.PixelHeight*4:(long)Layer.Width*Layer.Height*4;
        internal BitmapSource Get(long ms,IReadOnlyDictionary<string,string> values)
        {
            if(Layer.Browser is {} source){var frame=browsers?.Read(source);browserSeen=frame?.Revision??0;return frame?.Bitmap??blank!;}
            if(Layer.ImageBinding is {} binding){var id=binding.Select(values);return id==null?blank!:bound[id];}
            if(Layer.Source==LayoutSource.Text){string resolved=SceneLiveValues.Resolve(Layer.Text!.Template,values);if(textBitmap==null||textValue!=resolved){textBitmap=SceneTextRaster.Bitmap(Layer,values);textValue=resolved;}return textBitmap;}
            if(animation==null)return image!;
            int n=animation.FrameAt(ms);if(prior!=n||gif==null){gif=BitmapSource.Create(animation.Width,animation.Height,96,96,PixelFormats.Pbgra32,null,animation.Pixels(n),animation.Width*4);gif.Freeze();prior=n;}
            return gif;
        }
        internal bool Animated=>animation!=null;
        public void Dispose()=>animation?.Dispose();
    }
    private void Run()
    {
        var all=new List<Media>();
        try
        {
            var layouts=config.CustomScenes??Array.Empty<PreparedCustomScene>();
            var lists=new List<Media[]>();long bytes=0;
            foreach(var entry in layouts)
            {
                var items=new List<Media>();
                foreach(var layer in entry.Layouts.For(vertical).Layers.Where(l=>l.Visible))
                {
                    stop.Token.ThrowIfCancellationRequested();
                    var media=new Media(layer,config.BrowserFrames);all.Add(media);items.Add(media);bytes+=media.Bytes;
                    if(bytes>128L*1024*1024)throw new IOException("Custom scene decoded asset budget exceeded (128 MiB per encoder group).");
                }
                lists.Add(items.ToArray());
            }
            var normal=config.Layouts?.For(vertical);var live=config.LiveValues;
            var empty=new Dictionary<string,string>();
            (long Version,IReadOnlyDictionary<string,string> Values) Snapshot()=>live?.Snapshot()??(0L,empty);
            var (w,h)=GpuVideoPipeline.Size(vertical,config.OutputHeight);
            double scale=w/(double)(vertical?1080:1920);
            Frame Render(int index,long ms,IReadOnlyDictionary<string,string> values)
            {
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,w,h));
                    foreach(var media in lists[index])CustomSceneLibrary.DrawLayer(dc,media.Layer,media.Get(ms,values),scale);
                }
                var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);return Make(bitmap);
            }
            var priorText=new string?[10];
            var normalImages=new Dictionary<int,Media>();var normalBrowsers=new Dictionary<int,Media>();
            if(normal!=null)for(int i=0;i<normal.Layers.Count;i++)if(normal.Layers[i] is {Visible:true} layer&&layer.Source is (LayoutSource.DynamicImage or LayoutSource.Browser))
            {
                var media=new Media(layer,config.BrowserFrames);all.Add(media);bytes+=media.Bytes;
                if(bytes>128L*1024*1024)throw new IOException("Scene decoded asset budget exceeded (128 MiB per encoder group).");
                if(layer.Source==LayoutSource.Browser)normalBrowsers.Add(i,media);else normalImages.Add(i,media);
            }
            void UpdateText(IReadOnlyDictionary<string,string> values)
            {
                if(normal==null)return;
                foreach(var kv in normalImages)
                {
                    string selected=kv.Value.Layer.ImageBinding!.Select(values)??"";
                    if(priorText[kv.Key]==selected)continue;
                    Volatile.Write(ref text[kv.Key],Make(kv.Value.Get(0,values)));priorText[kv.Key]=selected;
                }
                for(int i=0;i<normal.Layers.Count;i++)if(normal.Layers[i] is {Visible:true,Source:LayoutSource.Text} l)
                {
                    string resolved=SceneLiveValues.Resolve(l.Text!.Template,values);
                    if(priorText[i]==resolved)continue;
                    Volatile.Write(ref text[i],Make(SceneTextRaster.Bitmap(l,values)));priorText[i]=resolved;
                }
            }
            void UpdateBrowser(IReadOnlyDictionary<string,string> values)
            {
                foreach(var kv in normalBrowsers)if(kv.Value.BrowserChanged)Volatile.Write(ref text[kv.Key],Make(kv.Value.Get(0,values)));
            }
            var initial=Snapshot();UpdateText(initial.Values);UpdateBrowser(initial.Values);
            for(int i=0;i<lists.Count;i++){stop.Token.ThrowIfCancellationRequested();Volatile.Write(ref custom[i],Render(i,0,initial.Values));}
            ready.TrySetResult(true);
            long lastVersion=initial.Version,sceneVersion=-1,started=Stopwatch.GetTimestamp();
            int last=-2;
            while(!stop.IsCancellationRequested)
            {
                var snap=Snapshot();
                if(snap.Version!=lastVersion){UpdateText(snap.Values);lastVersion=snap.Version;}
                UpdateBrowser(snap.Values);
                int selected=Volatile.Read(ref requested);
                if(selected>=0&&selected<lists.Count&&(selected!=last||sceneVersion!=snap.Version||lists[selected].Any(m=>m.Animated||m.BrowserChanged)))
                {
                    long begin=Stopwatch.GetTimestamp();
                    Volatile.Write(ref custom[selected],Render(selected,(long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,snap.Values));
                    if(selected!=last||sceneVersion!=snap.Version)NativeDiagnosticLog.Write("native.scene.raster",group,selected,Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                    sceneVersion=snap.Version;
                }
                last=selected;stop.Token.WaitHandle.WaitOne(200);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){ready.TrySetCanceled();}
        catch(Exception e){Volatile.Write(ref failure,e);ready.TrySetException(e);NativeDiagnosticLog.Write("native.scene.raster.failure",group,e.HResult);}
        finally{foreach(var media in all)media.Dispose();}
    }
    public void Dispose(){stop.Cancel();if(thread.Join(3000))stop.Dispose();}
}
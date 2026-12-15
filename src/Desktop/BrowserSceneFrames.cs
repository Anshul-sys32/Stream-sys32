using System.Windows.Media.Imaging;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

// CEF is the only renderer. All encoder groups consume the same immutable frame.
internal sealed class BrowserSceneFrames : IAsyncDisposable
{
    internal sealed record Frame(BitmapSource Bitmap,long Revision);
    private sealed class Slot { internal Frame? Latest; }
    private readonly Dictionary<BrowserSceneSource,Slot> slots;
    private readonly CancellationTokenSource stop=new();
    private readonly Task task;
    private long revision;
    private int reloadVersion;
    internal int SourceCount=>slots.Count;
    internal int ReadyCount=>slots.Values.Count(s=>Volatile.Read(ref s.Latest)!=null);
    internal void RequestReload()=>Interlocked.Increment(ref reloadVersion);
    private readonly Action<string> status;
    private readonly string browserMode;
    internal BrowserSceneFrames(BrowserSceneSource[] sources,Action<string> status,string browserMode="Compatibility")
    {
        this.status=status;this.browserMode=CefBrowserRuntime.NormalizeMode(browserMode);
        slots=sources.Distinct().ToDictionary(s=>s,_=>new Slot());
        task=Task.Run(()=>Task.WhenAll(slots.Select(kv=>RunCefAsync(kv.Key,kv.Value))));
    }
    internal Frame? Read(BrowserSceneSource source)=>slots.TryGetValue(source,out var slot)?Volatile.Read(ref slot.Latest):null;
    private async Task RunCefAsync(BrowserSceneSource source,Slot slot)
    {
        while(!stop.IsCancellationRequested)
        {
            int reload=Volatile.Read(ref reloadVersion);
            await CefBrowserRuntime.Capture(source,browserMode,bitmap=>Volatile.Write(ref slot.Latest,bitmap==null?null:new Frame(bitmap,Interlocked.Increment(ref revision))),status,()=>reload!=Volatile.Read(ref reloadVersion),stop.Token);
            try{while(!stop.IsCancellationRequested&&reload==Volatile.Read(ref reloadVersion))await Task.Delay(500,stop.Token);}
            catch(OperationCanceledException){break;}
        }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try{await task.WaitAsync(TimeSpan.FromSeconds(20));stop.Dispose();}catch{}
    }
}

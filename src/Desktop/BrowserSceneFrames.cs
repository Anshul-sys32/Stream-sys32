using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Playwright;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

// One isolated headless browser per streaming session. Each distinct source has its
// own ephemeral context, and all encoder groups consume the same immutable frame.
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
    internal BrowserSceneFrames(BrowserSceneSource[] sources,Action<string> status)
    {
        this.status=status;
        slots=sources.ToDictionary(s=>s,_=>new Slot());
        task=Task.Run(RunAsync);
    }
    internal Frame? Read(BrowserSceneSource source)=>slots.TryGetValue(source,out var slot)?Volatile.Read(ref slot.Latest):null;
    private async Task RunAsync()
    {
        try
        {
            using var playwright=await Playwright.CreateAsync();
            if(stop.IsCancellationRequested)return;
            await using var browser=await playwright.Chromium.LaunchAsync(new()
            {
                Channel="msedge",Headless=true,ChromiumSandbox=true,Timeout=15000,
                Args=new[]{"--mute-audio","--disable-background-networking"}
            });
            await Task.WhenAll(slots.Select(kv=>CaptureAsync(browser,kv.Key,kv.Value)));
        }
        catch
        {
            if(!stop.IsCancellationRequested)status("Browser sources unavailable. Install/update Microsoft Edge and check the browser overlay settings. Streaming continues without them.");
        }
        finally{foreach(var slot in slots.Values)Volatile.Write(ref slot.Latest,null);}
    }
    private async Task CaptureAsync(IBrowser browser,BrowserSceneSource source,Slot slot)
    {
        var origin=new Uri(source.Url);
        bool? healthy=null;
        while(!stop.IsCancellationRequested&&browser.IsConnected)
        {
            int currentReload=Volatile.Read(ref reloadVersion);
            IBrowserContext? context=null;
            try
            {
                context=await browser.NewContextAsync(new()
                {
                    ViewportSize=new(){Width=source.ViewportWidth,Height=source.ViewportHeight},
                    DeviceScaleFactor=1,AcceptDownloads=false,IgnoreHTTPSErrors=false,
                    ServiceWorkers=ServiceWorkerPolicy.Block
                });
                context.SetDefaultTimeout(5000);
                await context.RouteAsync("**/*",async route=>
                {
                    if(Uri.TryCreate(route.Request.Url,UriKind.Absolute,out var uri)&&BrowserSceneSource.Allowed(uri,origin))
                        await route.ContinueAsync();
                    else await route.AbortAsync();
                });
                var page=await context.NewPageAsync();
                page.Popup+=(_,popup)=>{_ = popup.CloseAsync();};
                var response=await page.GotoAsync(source.Url,new(){WaitUntil=WaitUntilState.DOMContentLoaded,Timeout=10000});
                if(response==null||!response.Ok)throw new IOException("Browser navigation failed.");
                byte[]? previous=null;
                while(!stop.IsCancellationRequested&&!page.IsClosed&&browser.IsConnected&&currentReload==Volatile.Read(ref reloadVersion))
                {
                    if(!Uri.TryCreate(page.Url,UriKind.Absolute,out var current)||!BrowserSceneSource.Allowed(current,origin))
                        throw new IOException("Browser navigation rejected.");
                    var bytes=await page.ScreenshotAsync(new(){Type=ScreenshotType.Png,OmitBackground=true,FullPage=false,Timeout=5000});
                    if(bytes.Length>16*1024*1024)throw new IOException("Browser frame exceeds budget.");
                    if(previous==null||!bytes.AsSpan().SequenceEqual(previous))
                    {
                        using var input=new MemoryStream(bytes,false);
                        var decoder=new PngBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                        var raw=decoder.Frames[0];
                        if(raw.PixelWidth!=source.ViewportWidth||raw.PixelHeight!=source.ViewportHeight)throw new IOException("Browser viewport changed.");
                        var bitmap=new FormatConvertedBitmap(raw,PixelFormats.Pbgra32,null,0);bitmap.Freeze();
                        Volatile.Write(ref slot.Latest,new Frame(bitmap,Interlocked.Increment(ref revision)));
                        previous=bytes;
                    }
                    if(healthy!=true){status("Browser overlay ready.");healthy=true;}
                    await Task.Delay(1000/source.RefreshFps,stop.Token);
                }
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){}
            catch
            {
                if(!stop.IsCancellationRequested&&healthy!=false){status("A browser overlay is unavailable; its layer is transparent. Retrying automatically.");healthy=false;}
            }
            finally
            {
                Volatile.Write(ref slot.Latest,null);
                if(context!=null)try{await context.CloseAsync();}catch{}
            }
            if(currentReload!=Volatile.Read(ref reloadVersion))continue;
            try{await Task.Delay(5000,stop.Token);}catch(OperationCanceledException){break;}
        }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try{await task.WaitAsync(TimeSpan.FromSeconds(20));stop.Dispose();}catch{}
    }
}

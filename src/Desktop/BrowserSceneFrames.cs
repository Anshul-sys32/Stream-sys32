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
    private readonly string browserMode;
    internal BrowserSceneFrames(BrowserSceneSource[] sources,Action<string> status,string browserMode="Automatic")
    {
        this.status=status;this.browserMode=browserMode;
        slots=sources.ToDictionary(s=>s,_=>new Slot());
        task=Task.Run(RunAllAsync);
    }
    internal Frame? Read(BrowserSceneSource source)=>slots.TryGetValue(source,out var slot)?Volatile.Read(ref slot.Latest):null;
    // Share production launch settings with the installed-package smoke test.
    private static BrowserTypeLaunchOptions LaunchOptions(string? executable=null)=>new()
    {
        ExecutablePath=executable,Headless=true,ChromiumSandbox=true,Timeout=15000,
        // Prefer stderr; packaging also owns Chromium\u0027s known fallback debug.log.
        Args=new[]{"--mute-audio","--disable-background-networking","--enable-logging=stderr"}
    };
    internal static void VerifyDriverFiles(string root)
    {
        foreach(string relative in new[]{"Microsoft.Playwright.dll",".playwright/node/win32_x64/node.exe",".playwright/package/cli.js"})
            if(!File.Exists(Path.Combine(root,relative)))throw new IOException("Browser runtime component missing: "+relative);
    }
    private static void ConfigureBundledBrowser()
    {
        string root=Path.Combine(AppContext.BaseDirectory,"browser-runtime");
        if(!Directory.Exists(root)||!Directory.EnumerateDirectories(root,"chromium_headless_shell-*").Any())
            throw new IOException("Bundled Chromium runtime not found. Repair the application installation.");
        // Set before starting the Playwright driver. Only this application and its child processes are affected.
        Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH",root,EnvironmentVariableTarget.Process);
    }
    internal static async Task VerifyInstalledBrowserAsync()
    {
        VerifyDriverFiles(AppContext.BaseDirectory);
        ConfigureBundledBrowser();
        using var playwright=await Playwright.CreateAsync();
        await using var browser=await playwright.Chromium.LaunchAsync(LaunchOptions());
        await using var context=await browser.NewContextAsync(new(){ViewportSize=new(){Width=320,Height=180},AcceptDownloads=false,ServiceWorkers=ServiceWorkerPolicy.Block});
        var page=await context.NewPageAsync();
        await page.SetContentAsync("<html><body><div style='color:red'>SYS32 browser runtime test</div></body></html>",new(){Timeout=5000});
        var png=await page.ScreenshotAsync(new(){Type=ScreenshotType.Png,Timeout=5000});
        if(png.Length<8||!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
            throw new IOException("Browser screenshot failed.");
    }
    private static string FailureReason(Exception ex)
    {
        // Never log exception text, URLs, arguments, profile paths or overlay credentials.
        string message=ex.Message;
        if(message.Contains("Executable doesn't exist",StringComparison.OrdinalIgnoreCase)||message.Contains("not found",StringComparison.OrdinalIgnoreCase))return "required executable not found";
        if(message.Contains("access is denied",StringComparison.OrdinalIgnoreCase)||message.Contains("permission denied",StringComparison.OrdinalIgnoreCase))return "access denied";
        if(message.Contains("sandbox",StringComparison.OrdinalIgnoreCase))return "sandbox or browser policy error";
        if(message.Contains("timeout",StringComparison.OrdinalIgnoreCase)||ex is TimeoutException)return "operation timed out";
        if(message.Contains("closed",StringComparison.OrdinalIgnoreCase))return "browser or driver closed";
        return ex.GetType().Name+" (HRESULT 0x"+ex.HResult.ToString("X8")+")";
    }
    private async Task RunAllAsync()
    {
        var cef=slots.Where(kv=>CefBrowserRuntime.Select(kv.Key,browserMode)).ToArray();
        var legacy=slots.Where(kv=>!CefBrowserRuntime.Select(kv.Key,browserMode)).ToArray();
        var tasks=cef.Select(kv=>RunCefAsync(kv.Key,kv.Value)).ToList();
        if(legacy.Length>0)tasks.Add(RunAsync(legacy));
        await Task.WhenAll(tasks);
    }
    private async Task RunCefAsync(BrowserSceneSource source,Slot slot)
    {
        while(!stop.IsCancellationRequested)
        {
            int reload=Volatile.Read(ref reloadVersion);
            await CefBrowserRuntime.Capture(source,bitmap=>Volatile.Write(ref slot.Latest,bitmap==null?null:new Frame(bitmap,Interlocked.Increment(ref revision))),status,()=>reload!=Volatile.Read(ref reloadVersion),stop.Token);
            try{while(!stop.IsCancellationRequested&&reload==Volatile.Read(ref reloadVersion))await Task.Delay(500,stop.Token);}
            catch(OperationCanceledException){break;}
        }
    }
    private async Task RunAsync(KeyValuePair<BrowserSceneSource,Slot>[] legacy)
    {
        while(!stop.IsCancellationRequested)
        {
            string stage="runtime files";
            try
            {
                VerifyDriverFiles(AppContext.BaseDirectory);
                stage="bundled Chromium files";
                ConfigureBundledBrowser();
                stage="Playwright driver";
                using var playwright=await Playwright.CreateAsync();
                if(stop.IsCancellationRequested)return;
                var selected=DefaultBrowserCompatibility.Detect(browserMode=="CEF (Tracker.gg)"?"Automatic":browserMode);
                stage="browser compatibility launch";
                IBrowser? installed=null;
                if(selected.Executable!=null)
                {
                    status("Browser compatibility: "+selected.Family+" selected ("+selected.Reason+").");
                    try{installed=await playwright.Chromium.LaunchAsync(LaunchOptions(selected.Executable));}
                    catch(Exception ex)
                    {
                        if(stop.IsCancellationRequested)return;
                        status("Browser compatibility: "+selected.Family+" launch failed ("+FailureReason(ex)+"); using bundled Chromium.");
                    }
                }
                else status("Browser compatibility: "+selected.Reason+"; using bundled Chromium.");
                if(installed==null)stage="bundled Chromium launch";
                await using var browser=installed??await playwright.Chromium.LaunchAsync(LaunchOptions());
                status(installed==null?"Browser runtime ready: bundled Chromium headless shell.":"Browser runtime ready: "+selected.Family+" compatibility mode (isolated headless session).");
                stage="overlay capture";
                await Task.WhenAll(legacy.Select(kv=>CaptureAsync(browser,kv.Key,kv.Value)));
                if(!stop.IsCancellationRequested)status("Browser renderer disconnected; retrying.");
            }
            catch(Exception ex)
            {
                if(!stop.IsCancellationRequested)status("Browser sources unavailable at "+stage+": "+FailureReason(ex)+". Retrying; streaming continues without them.");
            }
            finally{foreach(var entry in legacy)Volatile.Write(ref entry.Value.Latest,null);}
            try{await Task.Delay(5000,stop.Token);}catch(OperationCanceledException){break;}
        }
    }
    private async Task CaptureAsync(IBrowser browser,BrowserSceneSource source,Slot slot)
    {
        var origin=new Uri(source.Url);
        bool? healthy=null;
        while(!stop.IsCancellationRequested&&browser.IsConnected)
        {
            int currentReload=Volatile.Read(ref reloadVersion);
            IBrowserContext? context=null;
            string stage="context";
            bool accessDenied=false;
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
                stage="navigation";
                var response=await page.GotoAsync(source.Url,new(){WaitUntil=WaitUntilState.DOMContentLoaded,Timeout=10000});
                if(response==null||!response.Ok)
                {
                    accessDenied=response?.Status is 401 or 403 or 429;
                    stage=response==null?"navigation (no HTTP response)":"navigation (HTTP "+response.Status+")";
                    throw new IOException("Browser navigation failed.");
                }
                stage="screenshot";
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
            catch(Exception ex)
            {
                if(!stop.IsCancellationRequested&&(healthy!=false||accessDenied))
                {
                    status("Browser overlay unavailable at "+stage+": "+FailureReason(ex)+(accessDenied?". Provider denied or limited access; layer transparent. Check provider access in your browser and reload explicitly.":". Layer transparent; retrying."));
                    healthy=false;
                }
            }
            finally
            {
                Volatile.Write(ref slot.Latest,null);
                if(context!=null)try{await context.CloseAsync();}catch{}
            }
            if(currentReload!=Volatile.Read(ref reloadVersion))continue;
            // Do not switch browsers or repeatedly request a provider that explicitly denied access.
            if(accessDenied)
            {
                try{while(!stop.IsCancellationRequested&&browser.IsConnected&&currentReload==Volatile.Read(ref reloadVersion))await Task.Delay(500,stop.Token);}
                catch(OperationCanceledException){break;}
                continue;
            }
            try{await Task.Delay(5000,stop.Token);}catch(OperationCanceledException){break;}
        }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try{await task.WaitAsync(TimeSpan.FromSeconds(20));stop.Dispose();}catch{}
    }
}

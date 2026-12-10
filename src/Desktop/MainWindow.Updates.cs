using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private sealed record AvailableUpdate(string Version,long Size);
    private static readonly HttpClient WindowsUpdateClient=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
    private const string ReleaseBase="https://github.com/Anshul-sys32/Stream-sys32/releases/download/";
    private static bool UpdateHost(Uri uri)=>uri.Scheme==Uri.UriSchemeHttps&&uri.IsDefaultPort&&string.IsNullOrEmpty(uri.UserInfo)&&
        uri.Host is ("github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com");
    private static async Task<HttpResponseMessage> UpdateGet(string address,CancellationToken cancel)
    {
        var uri=new Uri(address);
        for(int i=0;i<6;i++)
        {
            if(!UpdateHost(uri))throw new IOException("Unexpected update download host.");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("Stream-sys32/"+WindowsUpdater.CurrentVersion);
            var response=await WindowsUpdateClient.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var location=response.Headers.Location;response.Dispose();
                if(location==null)throw new IOException("Missing update redirect.");
                uri=location.IsAbsoluteUri?location:new Uri(uri,location);continue;
            }
            return response;
        }
        throw new IOException("Too many update redirects.");
    }
    private static async Task<string> ReadUpdateText(HttpResponseMessage response,int maximum,CancellationToken cancel)
    {
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>maximum)throw new IOException("Update metadata exceeds size limit.");
        using var input=await response.Content.ReadAsStreamAsync(cancel);using var output=new MemoryStream();
        byte[] buffer=new byte[8192];int read;
        while((read=await input.ReadAsync(buffer.AsMemory(),cancel))!=0)
        {
            if(output.Length+read>maximum)throw new IOException("Update metadata exceeds size limit.");
            output.Write(buffer,0,read);
        }
        return System.Text.Encoding.UTF8.GetString(output.ToArray());
    }
    private static async Task<AvailableUpdate?> FindUpdate(CancellationToken cancel)
    {
        using var response=await UpdateGet("https://api.github.com/repos/Anshul-sys32/Stream-sys32/releases/latest",cancel);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        var json=await ReadUpdateText(response,1024*1024,cancel);
        var version=ReleaseVersion.ParseLatest(json,WindowsUpdatePackage.ArchiveName);
        if(version<=Version.Parse(WindowsUpdater.CurrentVersion))return null;
        using var document=JsonDocument.Parse(json);
        var assets=document.RootElement.GetProperty("assets").EnumerateArray().ToArray();
        var zip=assets.Single(a=>a.GetProperty("name").GetString()==WindowsUpdatePackage.ArchiveName);
        _=assets.Single(a=>a.GetProperty("name").GetString()=="SHA256SUMS.txt");
        long size=zip.GetProperty("size").GetInt64();
        if(size<=0||size>WindowsUpdatePackage.MaxArchiveBytes)throw new IOException("Unexpected release size.");
        return new(version.ToString(3),size);
    }
    private static async Task<string> DownloadUpdate(AvailableUpdate release,string work,IProgress<long> progress,CancellationToken cancel)
    {
        Directory.CreateDirectory(work);
        string prefix=ReleaseBase+"v"+release.Version+"/";
        using var sums=await UpdateGet(prefix+"SHA256SUMS.txt",cancel);
        string hash=WindowsUpdatePackage.ParseChecksum(await ReadUpdateText(sums,65536,cancel));
        using var response=await UpdateGet(prefix+WindowsUpdatePackage.ArchiveName,cancel);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is long length&&length!=release.Size)throw new IOException("Update size mismatch.");
        string archive=Path.Combine(work,WindowsUpdatePackage.ArchiveName);
        using(var input=await response.Content.ReadAsStreamAsync(cancel))
        using(var output=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
        {
            long count=0;byte[] buffer=new byte[65536];int read;
            long lastReport=0;
            while((read=await input.ReadAsync(buffer.AsMemory(),cancel))!=0)
            {
                count+=read;
                if(count>release.Size)throw new IOException("Update download exceeded expected size.");
                await output.WriteAsync(buffer.AsMemory(0,read),cancel);
                if(count-lastReport>=256*1024||count==release.Size){lastReport=count;progress.Report(count);}
            }
            if(count!=release.Size)throw new IOException("Incomplete update download.");
        }
        return hash;
    }
    private bool updateBusy;
    private bool CanUpdate=>session==null&&!captureProbeBusy&&!pairingBusy&&youtubeOperation==null&&Config.IsEnabled;
    private void OpenAboutSettings(object sender,RoutedEventArgs e)
    {
        if(!Config.IsEnabled||session!=null)return;
        NavigateCard(Config.Items.IndexOf(AboutSettingsPage));
        RefreshAboutUpdateAvailability();
    }
    private void OpenReleaseNotes(object sender,RoutedEventArgs e)
        =>OpenFixedUrl("https://github.com/Anshul-sys32/Stream-sys32/releases");
    private void RefreshAboutUpdateAvailability()
    {
        if(AboutCheckUpdates==null||AboutUpdateRestriction==null||Config==null)return;
        bool allowed=CanUpdate&&!updateBusy;
        AboutCheckUpdates.IsEnabled=allowed;
        AboutUpdateRestriction.Visibility=allowed?Visibility.Collapsed:Visibility.Visible;
        AboutUpdateRestriction.Text=session!=null?"Stop the stream before checking for or installing updates.":"Finish the current operation before updating.";
    }
    private void CheckForUpdates(object sender,RoutedEventArgs e)
    {
        if(sender is not Button button||updateBusy||!CanUpdate)return;
        updateBusy=true;button.IsEnabled=false;
        var token=Guid.NewGuid().ToString("N");
        string work=WindowsUpdater.Work(token);
        AvailableUpdate? release=null;string? hash=null;bool installing=false;
        CancellationTokenSource? operation=null;
        var dialog=new Window{Owner=this,Title="Stream-sys32 · Updates",Width=490,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        ApplySecondaryTheme(dialog,this);
        var panel=new StackPanel{Margin=new Thickness(20)};
        panel.Children.Add(new TextBlock{Text="Software update",FontSize=23,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text="Installed: v"+WindowsUpdater.CurrentVersion,Margin=new Thickness(0,8,0,0)});
        var status=new TextBlock{Text="Checking for updates…",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
        panel.Children.Add(status);
        var bar=new ProgressBar{Minimum=0,Maximum=100,Height=8,IsIndeterminate=true,Margin=new Thickness(0,0,0,12)};
        panel.Children.Add(bar);
        var controls=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var download=new Button{Content="Download update",IsEnabled=false,Margin=new Thickness(0,0,6,0)};
        var restart=new Button{Content="Update & restart",IsEnabled=false,Margin=new Thickness(0,0,6,0)};
        var close=new Button{Content="Cancel"};
        controls.Children.Add(download);controls.Children.Add(restart);controls.Children.Add(close);panel.Children.Add(controls);
        dialog.Content=panel;
        void StopOperation()
        {
            operation?.Dispose();operation=null;
            close.Content="Close";bar.IsIndeterminate=false;
        }
        void Clean()
        {
            try{if(Directory.Exists(work))Directory.Delete(work,true);}catch{}
        }
        dialog.Closing+=(_,args)=>
        {
            if(operation!=null){args.Cancel=true;operation.Cancel();status.Text="Cancelling…";}
        };
        close.Click+=(_,_)=>{if(operation!=null){operation.Cancel();status.Text="Cancelling…";}else dialog.Close();};
        dialog.Loaded+=async (_,_)=>
        {
            operation=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try
            {
                release=await FindUpdate(operation.Token);
                if(release==null){status.Text="No newer stable Windows update is available.";bar.Value=0;}
                else{status.Text=$"Update available: v{release.Version} · {release.Size/(1024d*1024):0.0} MB.\nYour settings and scenes will stay in AppData.";download.IsEnabled=true;}
            }
            catch(OperationCanceledException){status.Text="Update check cancelled or timed out.";}
            catch{status.Text="Could not check the official release. Check the connection and try again.";}
            finally{StopOperation();}
        };
        download.Click+=async (_,_) =>
        {
            if(release==null||operation!=null)return;
            download.IsEnabled=false;restart.IsEnabled=false;close.Content="Cancel";
            operation=new CancellationTokenSource(TimeSpan.FromMinutes(15));var ct=operation.Token;
            bar.Value=0;bar.IsIndeterminate=false;status.Text="Downloading update…";
            try
            {
                Clean();
                var selected=release;
                var progress=new Progress<long>(bytes=>
                {
                    if(operation==null||ct.IsCancellationRequested)return;
                    bar.Value=100d*bytes/selected.Size;
                    status.Text=$"Downloading… {bar.Value:0}% · {bytes/(1024d*1024):0.0} / {selected.Size/(1024d*1024):0.0} MB";
                });
                hash=await DownloadUpdate(selected,work,progress,ct);
                status.Text="Download complete. Verifying checksum and package…";bar.IsIndeterminate=true;
                await Task.Run(()=>
                {
                    string archive=Path.Combine(work,WindowsUpdatePackage.ArchiveName);
                    WindowsUpdatePackage.VerifyHash(archive,hash);
                    string stage=Path.Combine(work,"stage");
                    WindowsUpdatePackage.Extract(archive,stage,ct);
                    WindowsUpdater.ValidateStage(stage,selected.Version);
                },ct);
                ct.ThrowIfCancellationRequested();
                bar.Value=100;status.Text="Download complete. Update verified and ready to install.";restart.IsEnabled=true;
            }
            catch(OperationCanceledException){Clean();hash=null;status.Text="Download cancelled or timed out. You can retry.";download.IsEnabled=true;bar.Value=0;}
            catch{Clean();hash=null;status.Text="Download or verification failed. No changes were made. Retry the update.";download.IsEnabled=true;bar.Value=0;}
            finally{StopOperation();}
        };
        restart.Click+=(_,_) =>
        {
            if(release==null||hash==null||operation!=null||!CanUpdate)return;
            try
            {
                WindowsUpdater.Launch(token,release.Version,hash);
                installing=true;dialog.DialogResult=true;
            }
            catch{status.Text="Could not start the installer. Use a writable extracted Windows release and try again.";}
        };
        try{dialog.ShowDialog();}
        finally
        {
            updateBusy=false;button.IsEnabled=CanUpdate;
            if(!installing)Clean();
        }
        if(installing)Close(); // Normal close path saves preferences and releases resources.
    }
}

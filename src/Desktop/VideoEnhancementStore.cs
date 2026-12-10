using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

internal sealed record VideoEnhancement(int Scale,float Sharpen,float Brightness,float Contrast,float Saturation)
{
    internal static VideoEnhancement Defaults=>new(1,.25f,0,1,1);
}
internal static class VideoEnhancementStore
{
    internal const string Url="https://raw.githubusercontent.com/Anshul-sys32/SYS32-Extensions/main/packages/video-enhancement-1.0.0.json";
    private const string Hash="96b7c807c7af44ee4352e671d4eb7a57342125a548ac9821693608458d5dc754";
    private static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","video-enhancement");
    private static string Package=>Path.Combine(Root,"package.json");
    private static string Preferences=>Path.Combine(Root,"settings.json");
    private static byte[] Read(string path){using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);if(s.Length is <2 or >8192)throw new InvalidDataException("Invalid package size.");var b=new byte[(int)s.Length];s.ReadExactly(b);return b;}
    private static VideoEnhancement Parse(byte[] bytes)
    {
        if(bytes.Length is <2 or >8192)throw new InvalidDataException("Invalid package size.");
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=3});var p=doc.RootElement;
        if(p.ValueKind!=JsonValueKind.Object||p.EnumerateObject().Count()!=8||p.GetProperty("id").GetString()!="sys32.video-enhancement"||p.GetProperty("version").GetString()!="1.0.0"||p.GetProperty("schema").GetInt32()!=1)throw new InvalidDataException("Unsupported extension schema or version.");
        var result=new VideoEnhancement(p.GetProperty("scale").GetInt32(),p.GetProperty("sharpen").GetSingle(),p.GetProperty("brightness").GetSingle(),p.GetProperty("contrast").GetSingle(),p.GetProperty("saturation").GetSingle());
        Validate(result);return result;
    }
    private static void Validate(VideoEnhancement p)
    {
        if(p.Scale is <0 or >1||!float.IsFinite(p.Sharpen+p.Brightness+p.Contrast+p.Saturation)||p.Sharpen is <0 or >1||p.Brightness is < -.5f or > .5f||p.Contrast is < .5f or >1.5f||p.Saturation is < .5f or >1.5f)throw new InvalidDataException("Filter values out of range.");
    }
    private static void WriteAtomic(string path,byte[] data)
    {
        Directory.CreateDirectory(Root);var tmp=Path.Combine(Root,Guid.NewGuid().ToString("N")+".tmp");
        try{File.WriteAllBytes(tmp,data);File.Move(tmp,path,true);}finally{try{File.Delete(tmp);}catch{}}
    }
    internal static VideoEnhancement Install(byte[] bytes,bool official)
    {
        if(official&&!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Store checksum mismatch.");
        var p=Parse(bytes);bool show=false;try{show=Installed()?.ShowInLiveControls??false;}catch{}WriteAtomic(Package,bytes);Save(p,false,show);return p;
    }
    internal static VideoEnhancement Import(string path)=>Install(Read(path),false);
    internal static async Task<byte[]> Download(CancellationToken ct)
    {
        using var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false};
        using var client=new HttpClient(handler);using var response=await client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!response.IsSuccessStatusCode)throw new IOException("Store package unavailable. Private repository testing requires manual integration.");
        if(response.Content.Headers.ContentLength is >8192)throw new InvalidDataException("Package too large.");
        await using var input=await response.Content.ReadAsStreamAsync(ct);using var output=new MemoryStream();var buffer=new byte[1024];
        int n;while((n=await input.ReadAsync(buffer,ct))>0){if(output.Length+n>8192)throw new InvalidDataException("Package too large.");output.Write(buffer,0,n);}
        return output.ToArray();
    }
    private sealed record PreferencesFile(VideoEnhancement Filter,bool Enabled,bool ShowInLiveControls=false);
    internal static bool HasPackage=>File.Exists(Package);
    internal static (VideoEnhancement Filter,bool Enabled,bool ShowInLiveControls)? Installed()
    {
        if(!File.Exists(Package))return null;var initial=Parse(Read(Package));
        if(!File.Exists(Preferences))return(initial,false,false);
        var p=JsonSerializer.Deserialize<PreferencesFile>(Read(Preferences))??throw new InvalidDataException("Invalid extension preferences.");Validate(p.Filter);return(p.Filter,p.Enabled,p.ShowInLiveControls);
    }
    internal static VideoEnhancement? Active(){var p=Installed();return p.HasValue&&p.Value.Enabled?p.Value.Filter:null;}
    internal static void Save(VideoEnhancement p,bool enabled,bool? showInLiveControls=null)
    {
        Validate(p);
        bool show=showInLiveControls??Installed()?.ShowInLiveControls??false;
        WriteAtomic(Preferences,JsonSerializer.SerializeToUtf8Bytes(new PreferencesFile(p,enabled,show)));
    }
    internal static void SetShowInLiveControls(bool show)
    {
        var p=Installed()??throw new InvalidDataException("Install Video Enhancement first.");
        Save(p.Filter,p.Enabled,show);
    }
    internal static void Remove(){File.Delete(Package);File.Delete(Preferences);}
}

public partial class MainWindow
{
    private bool enhancementStoreBusy,enhancementApplying,refreshingEnhancement;
    private bool enhancementInstalled,enhancementValid,enhancementShowLive;
    private bool EnhancementLiveEditor=>monitoring&&ReferenceEquals(liveSettingsSource,InstalledEnhancementPage);
    private bool CanEditEnhancement=>ExtensionIdle||EnhancementLiveEditor&&session?.CanChangeEnhancement==true&&!bitrateRestarting;
    private bool ExtensionIdle=>session==null&&Config.IsEnabled&&!captureProbeBusy&&!pairingBusy&&!enhancementStoreBusy&&!enhancementApplying;
    private void NavigateExtensionPage(System.Windows.Controls.TabItem page)
    {
        if(monitoring)NavigateLiveDetail(page);
        else{NavigateCard(Config.Items.IndexOf(page));RefreshEnhancement();}
    }
    private void OpenExtensionStore(object sender,RoutedEventArgs e){if(ExtensionIdle||monitoring)NavigateExtensionPage(ExtensionStorePage);}
    private void OpenStoreCatalog(object sender,RoutedEventArgs e){if(ExtensionIdle)NavigateExtensionPage(ExtensionCatalogPage);}
    private void OpenInstalledEnhancement(object sender,RoutedEventArgs e){if(ExtensionIdle||monitoring)NavigateExtensionPage(InstalledExtensionsPage);}
    private void OpenVideoEnhancement(object sender,RoutedEventArgs e)
    {
        if((ExtensionIdle||monitoring)&&enhancementInstalled)NavigateExtensionPage(InstalledEnhancementPage);
    }
    private void OpenLiveEnhancementShortcut(object sender,RoutedEventArgs e)
    {
        if(monitoring&&ReferenceEquals(WorkflowMonitor.SelectedItem,MoreControlsPage)&&enhancementValid&&enhancementShowLive)
            NavigateExtensionPage(InstalledEnhancementPage);
    }
    private void OpenExtensionRepository(object sender,RoutedEventArgs e)=>OpenFixedUrl("https://github.com/Anshul-sys32/SYS32-Extensions");
    private void RefreshExtensionAvailability()
    {
        if(EnhancementControls==null||EnhancementShowLive==null||InstalledVideoEnhancementCard==null||LiveVideoEnhancementCard==null||Config==null)return;
        ExtensionStoreCatalogCard.IsEnabled=ExtensionIdle;
        ExtensionManualImportCard.IsEnabled=ExtensionIdle;
        InstalledVideoEnhancementCard.Visibility=enhancementInstalled?Visibility.Visible:Visibility.Collapsed;
        InstalledExtensionsEmpty.Visibility=enhancementInstalled||mixerState.Installed||trackerState.Installed||BrowserSourceInstalled?Visibility.Collapsed:Visibility.Visible;
        EnhancementControls.IsEnabled=enhancementValid&&CanEditEnhancement&&!enhancementApplying;
        EnhancementShowLive.IsEnabled=enhancementValid&&!enhancementApplying&&(ExtensionIdle||EnhancementLiveEditor);
        RemoveEnhancementButton.IsEnabled=enhancementInstalled&&ExtensionIdle;
        ApplyEnhancementButton.IsEnabled=!enhancementApplying;
        LiveVideoEnhancementCard.Visibility=enhancementValid&&enhancementShowLive?Visibility.Visible:Visibility.Collapsed;
        RefreshAudioMixerExtension();
        RefreshTrackerAvailability();
        RefreshBrowserAvailability();
    }
    private void RefreshEnhancement()
    {
        refreshingEnhancement=true;
        try
        {
            enhancementInstalled=VideoEnhancementStore.HasPackage;
            var p=VideoEnhancementStore.Installed();
            enhancementValid=p.HasValue;enhancementShowLive=p?.ShowInLiveControls??false;
            EnhancementStatus.Text=p.HasValue?"Installed · Video Enhancement 1.0.0":"Video Enhancement is not installed.";
            ExtensionHomeStatus.Text=$"{(enhancementInstalled?1:0)+(mixerState.Installed?1:0)+(trackerState.Installed?1:0)+(BrowserSourceInstalled?1:0)} optional extension(s) installed.";
            if(p.HasValue&&!enhancementApplying){LoadEnhancement(p.Value.Filter);EnhancementEnabled.IsChecked=p.Value.Enabled;}
            if(!enhancementApplying)EnhancementShowLive.IsChecked=enhancementShowLive;
            if(EnhancementLiveEditor&&session!=null&&!CanEditEnhancement)EnhancementStatus.Text="Live adjustment needs an active end-to-end native v0.2.2 session. Stop to change filter settings.";
        }
        catch
        {
            enhancementValid=false;enhancementShowLive=false;EnhancementShowLive.IsChecked=false;EnhancementEnabled.IsChecked=false;
            EnhancementStatus.Text=ExtensionHomeStatus.Text="Invalid package or settings. Reimport or uninstall.";
        }
        finally{refreshingEnhancement=false;RefreshExtensionAvailability();}
    }
    private void EnhancementShowLiveChanged(object sender,RoutedEventArgs e)
    {
        if(refreshingEnhancement||!enhancementValid||enhancementApplying||!(ExtensionIdle||EnhancementLiveEditor))return;
        bool show=EnhancementShowLive.IsChecked==true;
        try{VideoEnhancementStore.SetShowInLiveControls(show);enhancementShowLive=show;RefreshExtensionAvailability();}
        catch
        {
            refreshingEnhancement=true;
            try{EnhancementShowLive.IsChecked=enhancementShowLive;}finally{refreshingEnhancement=false;}
            EnhancementStatus.Text="Could not save the live-control preference.";
        }
    }
    private void LoadEnhancement(VideoEnhancement p){EnhancementScaling.SelectedIndex=p.Scale;EnhancementSharp.Value=p.Sharpen*100;EnhancementBrightness.Value=p.Brightness*100;EnhancementContrast.Value=p.Contrast*100;EnhancementSaturation.Value=p.Saturation*100;}
    private void ResetEnhancement(object sender,RoutedEventArgs e){if(CanEditEnhancement&&!enhancementApplying)LoadEnhancement(VideoEnhancement.Defaults);}
    private async void SaveEnhancement(object sender,RoutedEventArgs e)
    {
        if(!CanEditEnhancement||enhancementApplying)return;
        var active=session;
        var filter=new VideoEnhancement(EnhancementScaling.SelectedIndex,(float)EnhancementSharp.Value/100,(float)EnhancementBrightness.Value/100,(float)EnhancementContrast.Value/100,(float)EnhancementSaturation.Value/100);
        bool enabled=EnhancementEnabled.IsChecked==true;
        enhancementApplying=true;RefreshExtensionAvailability();
        try
        {
            if(VideoEnhancementStore.Installed()==null)throw new InvalidDataException("Install a package first.");
            if(active!=null)
            {
                var applied=active.ApplyEnhancement(enabled?filter:null);
                if(applied==null){EnhancementStatus.Text="Previous filter change still pending or session ending. Try again.";return;}
                EnhancementStatus.Text="Applying to all active encoder groups…";
                if(!await applied.WaitAsync(TimeSpan.FromSeconds(8))||session!=active)
                {EnhancementStatus.Text="Filter change was rejected or session ended. Saved settings unchanged.";return;}
            }
            VideoEnhancementStore.Save(filter,enabled);
            EnhancementStatus.Text=active!=null?"Applied to active encoder groups and saved.":"Saved for next native session.";
        }
        catch(TimeoutException){EnhancementStatus.Text="Live filter acknowledgement timed out. Check native diagnostics before retrying.";}
        catch{EnhancementStatus.Text="Could not apply or save extension settings.";}
        finally{enhancementApplying=false;RefreshExtensionAvailability();}
    }
    private void RemoveEnhancement(object sender,RoutedEventArgs e){if(!ExtensionIdle)return;if(MessageBox.Show(this,"Remove Video Enhancement and its saved filter settings?","Uninstall extension",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;try{VideoEnhancementStore.Remove();RefreshEnhancement();if(monitoring)BackLiveDetail();else WorkflowBackClick(sender,e);}catch{EnhancementStatus.Text="Could not remove extension.";}}
    private void ImportVideoEnhancement(object sender,RoutedEventArgs e)
    {
        if(!ExtensionIdle)return;
        var picker=new OpenFileDialog{Title="Import SYS32 extension package",Filter="SYS32 extension JSON (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true)return;
        try{InstallRepositoryPackage(RepositoryExtensionPackages.Read(picker.FileName));NavigateExtensionPage(InstalledExtensionsPage);}
        catch{ExtensionHomeStatus.Text="Import rejected: invalid or unsupported extension package.";}
    }
    private async void DownloadVideoEnhancement(object sender,RoutedEventArgs e)
    {
        if(!ExtensionIdle)return;
        enhancementStoreBusy=true;DownloadEnhancementButton.IsEnabled=false;Config.IsEnabled=false;StartButton.IsEnabled=false;
        try{using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(20));var bytes=await VideoEnhancementStore.Download(ct.Token);
            VideoEnhancementStore.Install(bytes,true);ExtensionCatalogStatus.Text="Installed. Open Installed extensions → Video Enhancement to configure it.";RefreshEnhancement();}
        catch{ExtensionCatalogStatus.Text="Store download unavailable or verification failed. For private testing, download the official JSON in your browser and use Manual integration.";}
        finally{enhancementStoreBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy&&youtubeOperation==null;DownloadEnhancementButton.IsEnabled=true;RefreshWorkflow();}
    }
}

internal sealed partial class NativeEngineModule
{
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate int VideoFilterCall(IntPtr capture,int scale,float sharpen,float brightness,float contrast,float saturation);
}

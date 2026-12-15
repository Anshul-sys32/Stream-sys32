using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace StreamSys32.Desktop;

internal sealed record BrowserSourcePreferences(bool Installed=false,bool ShowInLiveControls=true,string BrowserMode="Compatibility");
public partial class MainWindow
{
    private BrowserSourcePreferences browserExtension=new();
    internal bool BrowserSourceInstalled=>browserExtension.Installed;
    internal string BrowserRendererMode=>CefBrowserRuntime.NormalizeMode(browserExtension.BrowserMode);
    private static string BrowserSettings=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","browser-source","settings.json");
    private bool browserExtensionReady,browserExtensionLoading;
    private bool BrowserExtensionIdle=>ExtensionIdle&&!gainBusy;
    private bool BrowserLiveEditor=>monitoring&&ReferenceEquals(liveSettingsSource,BrowserSourcePage);
    private void SaveBrowserExtension(BrowserSourcePreferences next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BrowserSettings)!);
        string temp=BrowserSettings+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(next));File.Move(temp,BrowserSettings,true);browserExtension=next;}
        finally{try{File.Delete(temp);}catch{}}
    }
    private void InitBrowserExtension()
    {
        try{if(File.Exists(BrowserSettings)){using var file=File.OpenRead(BrowserSettings);if(file.Length is <2 or >8192)throw new IOException();browserExtension=JsonSerializer.Deserialize<BrowserSourcePreferences>(file)??new();}}
        catch{browserExtension=new();BrowserExtensionStatus.Text="Invalid extension state. Reinstall the verified package.";}
        browserExtensionReady=true;RefreshBrowserAvailability();
    }
    private void RefreshBrowserAvailability()
    {
        if(!browserExtensionReady||InstalledBrowserCard==null)return;
        bool installed=browserExtension.Installed;
        InstalledBrowserCard.Visibility=installed?Visibility.Visible:Visibility.Collapsed;
        LiveBrowserCard.Visibility=installed&&browserExtension.ShowInLiveControls?Visibility.Visible:Visibility.Collapsed;
        InstallBrowserButton.IsEnabled=!installed&&BrowserExtensionIdle;
        InstallBrowserButton.Content=installed?"Installed":"Install from store";
        UninstallBrowserButton.IsEnabled=installed&&BrowserExtensionIdle;
        BrowserShowLive.IsEnabled=installed&&(BrowserExtensionIdle||BrowserLiveEditor);
        browserExtensionLoading=true;try{BrowserShowLive.IsChecked=browserExtension.ShowInLiveControls;BrowserModeChoice.ItemsSource=CefBrowserRuntime.Modes;BrowserModeChoice.SelectedItem=BrowserRendererMode;BrowserModeChoice.IsEnabled=installed&&BrowserExtensionIdle&&!monitoring;}finally{browserExtensionLoading=false;}
        InstallCefButton.IsEnabled=installed&&BrowserExtensionIdle&&!monitoring&&!CefBrowserRuntime.Installed;
        InstallCefButton.Content=CefBrowserRuntime.Installed?"CEF runtime installed":CefBrowserRuntime.HasSavedRuntime?"Reuse / update saved CEF":"Install optional CEF runtime";
        RemoveCefButton.IsEnabled=installed&&BrowserExtensionIdle&&!monitoring&&CefBrowserRuntime.HasSavedRuntime;
        ClearCefCacheButton.IsEnabled=installed&&BrowserExtensionIdle&&!monitoring;
        var frames=session?.BrowserFrames;
        BrowserReloadButton.IsEnabled=installed&&frames!=null&&BrowserLiveEditor;
        BrowserLiveStatus.Text=frames==null?"No active browser overlays.":$"{frames.ReadyCount} / {frames.SourceCount} browser overlays ready.";
        InstalledExtensionsEmpty.Visibility=enhancementInstalled||mixerState.Installed||trackerState.Installed||installed?Visibility.Collapsed:Visibility.Visible;
    }
    private async void InstallBrowserSource(object sender,RoutedEventArgs e)
    {
        if(BrowserExtensionIdle&&!BrowserSourceInstalled)await InstallFromRepository(RepositoryExtensionPackages.BrowserId);
    }
    private void OpenBrowserExtension(object sender,RoutedEventArgs e)
    {
        if(BrowserSourceInstalled&&(BrowserExtensionIdle||monitoring))NavigateExtensionPage(BrowserSourcePage);
    }
    private void OpenLiveBrowserExtension(object sender,RoutedEventArgs e)
    {
        if(BrowserSourceInstalled&&browserExtension.ShowInLiveControls&&monitoring&&ReferenceEquals(WorkflowMonitor.SelectedItem,MoreControlsPage))NavigateExtensionPage(BrowserSourcePage);
    }
    private void BrowserShowLiveChanged(object sender,RoutedEventArgs e)
    {
        if(!browserExtensionReady||browserExtensionLoading||!BrowserSourceInstalled||!(BrowserExtensionIdle||BrowserLiveEditor))return;
        try{SaveBrowserExtension(browserExtension with {ShowInLiveControls=BrowserShowLive.IsChecked==true});}
        catch{BrowserExtensionStatus.Text="Could not save shortcut preference.";}
        RefreshBrowserAvailability();
    }
    private void BrowserModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!browserExtensionReady||browserExtensionLoading||!BrowserSourceInstalled||!BrowserExtensionIdle||monitoring||BrowserModeChoice.SelectedItem is not string mode||!CefBrowserRuntime.Modes.Contains(mode))return;
        try{SaveBrowserExtension(browserExtension with {BrowserMode=mode});BrowserExtensionStatus.Text="CEF resource policy saved. Applies to the next preview or stream.";}
        catch{BrowserExtensionStatus.Text="Could not save browser renderer preference.";}
        RefreshBrowserAvailability();
    }
    private void ReloadBrowserSources(object sender,RoutedEventArgs e)
    {
        if(!BrowserSourceInstalled||!BrowserLiveEditor||session?.BrowserFrames is not {} frames)return;
        frames.RequestReload();BrowserExtensionStatus.Text="Reload requested for active browser overlays.";
    }
    private async void ClearCefCache(object sender,RoutedEventArgs e)
    {
        if(!BrowserExtensionIdle||monitoring)return;
        if(MessageBox.Show(this,"Clear all SYS32 overlay browser storage, including cookies, website data and cache? Saved scenes and the CEF SDK are not removed.","Clear browser storage",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        enhancementStoreBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        try{await Task.Run(CefBrowserRuntime.ClearProfiles);BrowserExtensionStatus.Text="Overlay browser storage cleared. SDK preserved.";}
        catch{BrowserExtensionStatus.Text="Browser storage is busy or could not be cleared. Close all overlay previews and retry.";}
        finally{enhancementStoreBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy&&youtubeOperation==null;RefreshBrowserAvailability();RefreshWorkflow();}
    }
    private void UninstallBrowserSource(object sender,RoutedEventArgs e)
    {
        if(!BrowserExtensionIdle||!BrowserSourceInstalled)return;
        if(MessageBox.Show(this,"Uninstall Browser Source? Saved scene layers are retained. Hide those layers or reinstall before streaming.","Uninstall extension",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{SaveBrowserExtension(new());RefreshEnhancement();if(monitoring)BackLiveDetail();else WorkflowBackClick(sender,e);}
        catch{BrowserExtensionStatus.Text="Could not uninstall Browser Source.";}
    }
}

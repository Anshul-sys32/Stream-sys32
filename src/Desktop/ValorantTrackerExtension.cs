using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed record ValorantTrackerSettings(int Version=1,bool Installed=false,bool ShowInLiveControls=true,ValorantTrackerStats? Stats=null,string? ProviderPath=null,TrackerWidgetConfiguration? Widget=null)
{
    internal ValorantTrackerStats Current=>Stats??new();
}
internal static class ValorantTrackerStore
{
    private static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","valorant-tracker");
    private static string Settings=>Path.Combine(Root,"settings.json");
    private static void Validate(ValorantTrackerSettings s)
    {
        if(s.Version!=1)throw new InvalidDataException("Unsupported tracker version.");
        s.Current.Validate();s.Widget?.Validate();
        if(s.ProviderPath!=null&&(!Path.IsPathFullyQualified(s.ProviderPath)||s.ProviderPath.StartsWith(@"\\",StringComparison.Ordinal)||Path.GetPathRoot(s.ProviderPath) is not {Length:3}||!string.Equals(Path.GetExtension(s.ProviderPath),".json",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Select a local JSON file.");
    }
    internal static ValorantTrackerSettings Load()
    {
        if(!File.Exists(Settings))return new();
        using var f=new FileStream(Settings,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(f.Length is <2 or >8192)throw new InvalidDataException("Invalid tracker preferences.");
        var state=JsonSerializer.Deserialize<ValorantTrackerSettings>(f)??throw new InvalidDataException("Invalid tracker preferences.");
        Validate(state);return state;
    }
    internal static void Save(ValorantTrackerSettings s)
    {
        Validate(s);Directory.CreateDirectory(Root);
        var temp=Path.Combine(Root,Guid.NewGuid().ToString("N")+".tmp");
        try{File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(s));File.Move(temp,Settings,true);}
        finally{try{File.Delete(temp);}catch{}}
    }
}

public partial class MainWindow
{
    private ValorantTrackerSettings trackerState=new();
    private bool trackerReady,trackerLoading;
    private bool TrackerIdle=>ExtensionIdle&&!gainBusy;
    private bool TrackerLiveEditor=>monitoring&&ReferenceEquals(liveSettingsSource,ValorantTrackerPage);
    private void InitValorantTracker()
    {
        try{trackerState=ValorantTrackerStore.Load();}
        catch{trackerState=new();TrackerStatus.Text="Invalid tracker settings. Reinstall to reset.";}
        TrackerRank.ItemsSource=ValorantTrackerStats.Ranks;
        trackerReady=true;LoadTrackerControls();RefreshTrackerAvailability();
    }
    private void LoadTrackerControls()
    {
        trackerLoading=true;
        try{
            var stats=trackerState.Current;
            TrackerRank.SelectedItem=stats.Rank;
            TrackerRr.Text=stats.Rr?.ToString(CultureInfo.InvariantCulture)??"";
            TrackerWins.Text=stats.Wins.ToString(CultureInfo.InvariantCulture);TrackerLosses.Text=stats.Losses.ToString(CultureInfo.InvariantCulture);
            TrackerKills.Text=stats.Kills.ToString(CultureInfo.InvariantCulture);TrackerDeaths.Text=stats.Deaths.ToString(CultureInfo.InvariantCulture);TrackerAssists.Text=stats.Assists.ToString(CultureInfo.InvariantCulture);
            TrackerShowLive.IsChecked=trackerState.ShowInLiveControls;
            TrackerProviderStatus.Text=trackerState.ProviderPath==null?"Manual match statistics":"Approved provider JSON: "+Path.GetFileName(trackerState.ProviderPath);
        }finally{trackerLoading=false;}
    }
    private void RefreshTrackerAvailability()
    {
        if(!trackerReady||InstalledTrackerCard==null)return;
        bool installed=trackerState.Installed,idle=TrackerIdle;
        InstalledTrackerCard.Visibility=installed?Visibility.Visible:Visibility.Collapsed;
        LiveTrackerCard.Visibility=installed&&trackerState.ShowInLiveControls?Visibility.Visible:Visibility.Collapsed;
        bool upgrade=installed&&trackerState.Widget==null;
        InstallTrackerButton.IsEnabled=(!installed||upgrade)&&idle;
        InstallTrackerButton.Content=upgrade?"Upgrade to 1.1.0":installed?"Installed":"Install extension";
        TrackerUpgradeWidget.IsEnabled=upgrade&&idle;
        TrackerUpgradeWidget.Visibility=upgrade?Visibility.Visible:Visibility.Collapsed;
        TrackerPackageStatus.Text=trackerState.Widget!=null?"Package 1.1.0 · official widget configuration installed":"Package 1.0.0 · upgrade using the official 1.1.0 package (manual integration supported).";
        UninstallTrackerButton.IsEnabled=installed&&idle;
        TrackerShowLive.IsEnabled=installed&&(idle||TrackerLiveEditor);
        TrackerChooseProvider.IsEnabled=TrackerManualMode.IsEnabled=installed&&idle;
        TrackerBrowseProfile.IsEnabled=TrackerCreateWidget.IsEnabled=installed&&trackerState.Widget!=null;
        TrackerManualControls.IsEnabled=installed&&trackerState.ProviderPath==null&&(idle||TrackerLiveEditor&&session?.LiveValues!=null);
        InstalledExtensionsEmpty.Visibility=enhancementInstalled||mixerState.Installed||installed||BrowserSourceInstalled?Visibility.Collapsed:Visibility.Visible;
    }
    internal TrackerWidgetConfiguration? ValorantWidget=>trackerState.Installed?trackerState.Widget:null;
    private void OpenTrackerProfileSearch(object sender,RoutedEventArgs e)=>OpenTrackerWebsite(ValorantWidget?.PlayerSearchUrl);
    private void OpenTrackerOverlayEditor(object sender,RoutedEventArgs e)=>OpenTrackerWebsite(ValorantWidget?.EditorUrl);
    private void OpenTrackerWebsite(string? url)
    {
        if(!trackerState.Installed||url==null)return;
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
        catch{TrackerStatus.Text="Could not open Tracker.gg in your browser.";}
    }
    private void OpenValorantTracker(object sender,RoutedEventArgs e)
    {
        if(trackerState.Installed&&(TrackerIdle||monitoring))NavigateExtensionPage(ValorantTrackerPage);
    }
    private void OpenLiveTracker(object sender,RoutedEventArgs e)
    {
        if(trackerState.Installed&&trackerState.ShowInLiveControls&&monitoring&&ReferenceEquals(WorkflowMonitor.SelectedItem,MoreControlsPage))NavigateExtensionPage(ValorantTrackerPage);
    }
    private async void InstallValorantTracker(object sender,RoutedEventArgs e)
    {
        if(!TrackerIdle||(trackerState.Installed&&trackerState.Widget!=null))return;
        await InstallFromRepository(RepositoryExtensionPackages.TrackerId);
    }
    private void UninstallValorantTracker(object sender,RoutedEventArgs e)
    {
        if(!TrackerIdle||!trackerState.Installed)return;
        if(MessageBox.Show(this,"Remove the tracker and its saved stats? Your custom scenes remain intact.","Uninstall extension",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{var next=new ValorantTrackerSettings();ValorantTrackerStore.Save(next);trackerState=next;LoadTrackerControls();RefreshEnhancement();if(monitoring)BackLiveDetail();else WorkflowBackClick(sender,e);}
        catch{TrackerStatus.Text="Could not uninstall tracker.";}
    }
    private void TrackerShowLiveChanged(object sender,RoutedEventArgs e)
    {
        if(!trackerReady||trackerLoading||!trackerState.Installed||!(TrackerIdle||TrackerLiveEditor))return;
        try{var next=trackerState with {ShowInLiveControls=TrackerShowLive.IsChecked==true};ValorantTrackerStore.Save(next);trackerState=next;RefreshTrackerAvailability();}
        catch{LoadTrackerControls();TrackerStatus.Text="Could not save shortcut preference.";}
    }
    private void ChooseTrackerProvider(object sender,RoutedEventArgs e)
    {
        if(!TrackerIdle||!trackerState.Installed)return;
        var picker=new OpenFileDialog{Title="Select approved provider JSON snapshot",Filter="JSON (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true)return;
        try{
            var next=trackerState with {ProviderPath=picker.FileName};
            using(var f=new FileStream(picker.FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(f.Length is <2 or >16384)throw new InvalidDataException();
                var bytes=new byte[(int)f.Length];f.ReadExactly(bytes);
                var validate=new SceneLiveValues(ValorantTrackerStats.Keys);validate.ApplyJson(bytes,true);
                if(validate.Snapshot().Values.Count==0)throw new InvalidDataException();
            }
            ValorantTrackerStore.Save(next);trackerState=next;LoadTrackerControls();RefreshTrackerAvailability();TrackerStatus.Text="Provider selected. Updates will be read during the next compatible native stream.";
        }catch{TrackerStatus.Text="Invalid local provider snapshot. Use schema 1 with supported Valorant keys.";}
    }
    private void UseManualTracker(object sender,RoutedEventArgs e)
    {
        if(!TrackerIdle||!trackerState.Installed)return;
        try{var next=trackerState with {ProviderPath=null};ValorantTrackerStore.Save(next);trackerState=next;LoadTrackerControls();RefreshTrackerAvailability();TrackerStatus.Text="Manual mode selected.";}
        catch{TrackerStatus.Text="Could not save provider preference.";}
    }
    private void SaveTrackerStats(object sender,RoutedEventArgs e)=>ApplyTrackerStats(0,0);
    private void TrackerWin(object sender,RoutedEventArgs e)=>ApplyTrackerStats(1,0);
    private void TrackerLoss(object sender,RoutedEventArgs e)=>ApplyTrackerStats(0,1);
    private void ApplyTrackerStats(int wins,int losses)
    {
        if(!trackerState.Installed||trackerState.ProviderPath!=null||!(TrackerIdle||TrackerLiveEditor&&session?.LiveValues!=null))return;
        try{
            int N(string s)=>int.Parse(s,NumberStyles.None,CultureInfo.InvariantCulture);
            int? rr=string.IsNullOrWhiteSpace(TrackerRr.Text)?null:N(TrackerRr.Text);
            var stats=new ValorantTrackerStats(TrackerRank.SelectedItem as string??"Unranked",rr,checked(N(TrackerWins.Text)+wins),checked(N(TrackerLosses.Text)+losses),N(TrackerKills.Text),N(TrackerDeaths.Text),N(TrackerAssists.Text));
            var snapshot=stats.Snapshot();var next=trackerState with {Stats=stats};
            ValorantTrackerStore.Save(next);trackerState=next;
            session?.LiveValues?.ApplyJson(snapshot,true);
            LoadTrackerControls();TrackerStatus.Text=session==null?"Saved for next stream.":"Saved and sent to active scene bindings.";
        }catch{TrackerStatus.Text="Could not save. Use valid nonnegative whole numbers and a rank.";}
    }
}

using System.IO;
using System.Text.Json;
using StreamSys32.Studio;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

public partial class MainWindow : Window
{
    private sealed class DestinationRow
    {
        public required StackPanel Panel { get; init; }
        public required TextBox Label { get; init; }
        public required TextBox Server { get; init; }
        public required PasswordBox Key { get; init; }
        public required ComboBox Format { get; init; }
        public required TextBox Rate { get; init; }
        public required TextBox RemoteIp { get; init; }
        public required FrameworkElement RemoteIpPanel { get; init; }
        public required CheckBox Enabled { get; init; }
        public required TabItem DetailPage { get; init; }
        public required TabItem KeyPage { get; init; }
        public required Button Manage {get;init;}
        public required Button Remove {get;init;}
    }
    private readonly List<DestinationRow> rows = new();
    private StreamingSession? session;
    private bool closingAfterStop;
    private readonly DispatcherTimer telemetry = new() { Interval=TimeSpan.FromSeconds(1) };
    private AdapterChoice? monitoredGame, monitoredStream;
    private long lastGameTx, lastGameRx, lastStreamTx, lastStreamRx;
    private DateTime lastMeasurement;
    public MainWindow()
    {
        InitializeComponent();
        AboutVersion.Text="Installed version · v"+WindowsUpdater.CurrentVersion;
        RefreshNativeExtension();
        WireNumericPresets(Fps,FpsValue,new[]{"15","24","25","30","45","50","60"});
        WireNumericPresets(ExperimentalCaptureLimit,AppFpsValue,new[]{"15","20","24","25","30","45","50","60"},matchOutput:true);
        WireNumericPresets(BitratePreset,Bitrate,RatePresets);
        WireNumericPresets(LiveRatePreset,LiveRateInput,RatePresets);
        Ffmpeg.TextChanged+=(_,_)=>ResetEngineSelection();Encoder.SelectionChanged+=(_,_)=>ResetEngineSelection();
        LoadTheme();
        LoadShortcutSettings();
        StopHotkeyEnabled.Checked+=EmergencyShortcutChanged;
        StopHotkeyEnabled.Unchecked+=EmergencyShortcutChanged;
        LoadOfficialPlatformOAuth();
        InitLiveControls();
        PreviewKeyDown+=StudioShellKeyDown;
        SizeChanged+=(_,_)=>FitStudioDocks();
        LoadCaptureDisplays();
        LoadLayoutSettings();layoutReady=true;RefreshLayoutStatus();LoadCustomScenes();
        foreach(var id in sceneShortcuts.Keys.Where(id=>FindCustom(id)==null).ToArray())sceneShortcuts.Remove(id);
        RefreshSceneShortcutRows();
        CameraOptionsChanged(this,new RoutedEventArgs());
        AudioChoices.ItemsSource = new[] {"No audio (silence)"};
        AudioChoices.SelectedIndex=0;
        MicrophoneChoices.ItemsSource=new[]{"No microphone"};MicrophoneChoices.SelectedIndex=0;
        LoadAdapters();
        RefreshDestinationEmpty();
        NetworkChanged(this, null);
        Config.SelectionChanged += (_,e) => { if (ReferenceEquals(e.OriginalSource,Config)) RefreshWorkflow(); };
        Config.IsEnabledChanged += (_,_) => RefreshWorkflow();
        WorkflowMonitor.SelectionChanged += (_,e) => {if(ReferenceEquals(e.OriginalSource,WorkflowMonitor)){if(!ReferenceEquals(WorkflowMonitor.SelectedItem,LiveSettingsDetailPage))RestoreLiveSettingsDetail();RefreshWorkflow();}};
        StopButton.IsEnabledChanged += (_,_) => RefreshWorkflow();
        InitPreferences();
        InitAudioMixerExtension();
        InitValorantTracker();
        InitBrowserExtension();
        RefreshEnhancement();
        Config.SelectedItem=StudioHomePage;
        RefreshWorkflow();
        telemetry.Tick += (_,_) => UpdateTelemetry();
        if (Application.Current is { } app) app.SessionEnding += (_, _) => RequestCaptureStop(StopInitiator.WindowClose,StopReason.WindowsSessionEnding);
        Closing += async (_, e) => {
            previewCue?.Dispose();previewCue=null;
            youtubeOperation?.Cancel();
            StopIngestHealth(); StopPhoneControls(); CloseAllChatRooms(); liveTimer.Stop();
            if(session==null) { youtube?.Dispose(); }
            if (session is null || closingAfterStop) return;
            e.Cancel = true;
            RequestCaptureStop(StopInitiator.WindowClose,StopReason.WindowClosing);
            await session.Completion;
            closingAfterStop = true; Close();
        };
    }
    private readonly Stack<int> workflowParents = new();
    private bool monitoring;
    private int routeBack = 0;
    private void NavigateCard(int page)
    {
        workflowParents.Push(Config.SelectedIndex);
        Config.SelectedIndex=page;
    }
    private void OpenAccountsFromSetup(object sender,RoutedEventArgs e)
    {
        if(!Config.IsEnabled||session!=null)return;
        NavigateCard(5);
        NavigateCard(6);
    }
    private void RefreshDestinationEmpty()
    {
        if(DestinationEmpty!=null)DestinationEmpty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
    }
    private TabItem? liveSettingsSource;
    private TabItem? liveDetailRoot;
    private readonly Stack<TabItem> liveDetailParents=new();
    private bool IsLiveShortcutEditor=>monitoring&&ReferenceEquals(WorkflowMonitor?.SelectedItem,LiveSettingsDetailPage)&&ReferenceEquals(liveSettingsSource,ShortcutSettingsPage);
    private bool CanEditSceneShortcuts=>session is {} active?IsLiveShortcutEditor&&!active.IsStopping&&!active.Completion.IsCompleted&&!bitrateRestarting:Config.IsEnabled||IsLiveShortcutEditor;
    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        if(monitoring){WorkflowMonitor.SelectedItem=LiveSettingsPage;RefreshWorkflow();return;}
        if (!Config.IsEnabled || session != null) return;
        NavigateCard(5);
    }
    private void OpenLiveSettingsDetail(object sender,RoutedEventArgs e)
    {
        if(!monitoring||sender is not Button b)return;
        var source=b.Tag?.ToString() switch{"22"=>ShortcutSettingsPage,"40"=>AppearanceSettingsPage,"extensions"=>ExtensionStorePage,"about"=>AboutSettingsPage,_=>null};
        if(source!=null)NavigateLiveDetail(source);
    }
    private void NavigateLiveDetail(TabItem source)
    {
        if(!monitoring||ReferenceEquals(source,liveSettingsSource))return;
        if(ReferenceEquals(WorkflowMonitor.SelectedItem,LiveSettingsDetailPage)&&liveSettingsSource!=null)
            liveDetailParents.Push(liveSettingsSource);
        else
        {
            liveDetailParents.Clear();
            liveDetailRoot=WorkflowMonitor.SelectedItem as TabItem??LiveSettingsPage;
        }
        DisplayLiveDetail(source);
    }
    private void DisplayLiveDetail(TabItem source)
    {
        RestoreLiveSettingsDetail(clearNavigation:false);
        var content=source.Content;
        source.Content=null;
        liveSettingsSource=source;
        LiveSettingsDetailHost.Content=content;
        LiveSettingsDetailPage.Header=source.Header;
        WorkflowMonitor.SelectedItem=LiveSettingsDetailPage;
        if(ReferenceEquals(source,ExtensionStorePage)||ReferenceEquals(source,InstalledExtensionsPage)||ReferenceEquals(source,InstalledEnhancementPage))RefreshEnhancement();
        RefreshWorkflow();
    }
    private void RestoreLiveSettingsDetail(bool clearNavigation=true)
    {
        if(liveSettingsSource!=null)
        {
            var source=liveSettingsSource;
            liveSettingsSource=null;
            var content=LiveSettingsDetailHost.Content;
            LiveSettingsDetailHost.Content=null;
            source.Content=content;
        }
        if(clearNavigation){liveDetailParents.Clear();liveDetailRoot=null;}
        RefreshLiveShortcutRestrictions();
    }
    private void BackLiveDetail()
    {
        if(liveDetailParents.Count>0){DisplayLiveDetail(liveDetailParents.Pop());return;}
        var root=liveDetailRoot??LiveSettingsPage;
        RestoreLiveSettingsDetail();
        WorkflowMonitor.SelectedItem=root;
        RefreshWorkflow();
    }
    private void RefreshLiveShortcutRestrictions()
    {
        if(ChangePttBinding==null||ResetShortcutBindings==null||LiveShortcutRestriction==null||Config==null)return;
        bool locked=session!=null||!Config.IsEnabled;
        ChangePttBinding.IsEnabled=!locked;
        ResetShortcutBindings.IsEnabled=!locked;
        LiveShortcutRestriction.Visibility=IsLiveShortcutEditor&&locked?Visibility.Visible:Visibility.Collapsed;
    }
    private void OpenWorkflowPage(object sender, RoutedEventArgs e)
    {
        if (!Config.IsEnabled || sender is not Button b || !int.TryParse(b.Tag?.ToString(),out int index)) return;
        NavigateCard(index);
    }
    private void FocusLivePreview(object sender,RoutedEventArgs e)
    {
        if(!monitoring)return;
        LivePreviewCard.BringIntoView();LivePreviewCard.Focus();
    }
    private void SidebarNavigate(object sender,RoutedEventArgs e)
    {
        if(sender is not Button b||b.Tag is not string key)return;
        if(key=="help"){ShowFirstStreamGuide(sender,e);return;}
        if(key=="settings"&&monitoring){OpenSettings(sender,e);return;}
        if(key is "monitor" or "logs")
        {
            if(!monitoring)
            {
                if(!Config.IsEnabled||session!=null)return;
                monitoring=true;workflowParents.Clear();
                Config.Visibility=Visibility.Collapsed;WorkflowMonitor.Visibility=Visibility.Visible;
            }
            WorkflowMonitor.SelectedIndex=key=="logs"?3:0;RefreshWorkflow();return;
        }
        if(!Config.IsEnabled||session!=null||monitoring&&StopButton.IsEnabled)return;
        if(monitoring){RestoreLiveSettingsDetail();monitoring=false;WorkflowMonitor.Visibility=Visibility.Collapsed;Config.Visibility=Visibility.Visible;Config.SelectedIndex=4;}
        workflowParents.Clear();
        routeBack=NetworkMode.SelectedIndex==2?0:13;
        switch(key)
        {
            case "home":Config.SelectedItem=StudioHomePage;break;
            case "setup":Config.SelectedIndex=0;break;
            case "destinations":Config.SelectedIndex=2;break;
            case "scenes":Config.SelectedIndex=3;RefreshThumbnailTargets();break;
            case "settings":NavigateCard(5);break;
            case "profiles":NavigateCard(5);NavigateCard(10);break;
        }
        RefreshWorkflow();
    }
    private void RefreshSidebar(int page,bool busy)
    {
        if(NavHome==null||NavHelp==null)return;
        bool locked=busy||session!=null||monitoring&&StopButton.IsEnabled;
        var navs=new[]{NavHome,NavSetup,NavDestinations,NavScenes,NavMonitor,NavSettings,NavProfiles,NavLogs};
        Button? selected=monitoring?(ReferenceEquals(WorkflowMonitor.SelectedItem,LiveSettingsPage)||ReferenceEquals(WorkflowMonitor.SelectedItem,LiveSettingsDetailPage)&&!ReferenceEquals(liveDetailRoot,MoreControlsPage)?NavSettings:WorkflowMonitor.SelectedIndex==3?NavLogs:NavMonitor):
            ReferenceEquals(Config.SelectedItem,StudioHomePage)?NavHome:
            page is 0 or 1 or 13 or 33?NavSetup:page is 2 or 17 or 41 or 42?NavDestinations:page is 3 or 34 or 35 or 36?NavScenes:
            page==4?NavSetup:page==10||workflowParents.Contains(10)?NavProfiles:NavSettings;
        foreach(var nav in navs)
        {
            bool liveNav=nav==NavMonitor||nav==NavLogs;
            nav.IsEnabled=liveNav||nav==NavSettings?(monitoring||!locked):!locked;
            bool current=nav==selected;
            // The selected page gets the aurora gradient; every other item falls back to the style's transparent look.
            if(current){nav.SetResourceReference(Control.BackgroundProperty,"AuroraBrush");nav.SetResourceReference(Control.BorderBrushProperty,"AccentBrush");}
            else{nav.ClearValue(Control.BackgroundProperty);nav.ClearValue(Control.BorderBrushProperty);}
            nav.SetResourceReference(Control.ForegroundProperty,current?"OnPrimaryBrush":"InkBrush");
        }
    }
    private void FocusLiveDestinations(object sender,RoutedEventArgs e)
    {
        if(!monitoring)return;
        LiveDestinationCard.BringIntoView();
        LiveDestinationCard.Focus();
    }
    private void OpenMonitorPage(object sender,RoutedEventArgs e)
    {
        if(monitoring && sender is Button b && int.TryParse(b.Tag?.ToString(),out int index)&&index>=0&&index<WorkflowMonitor.Items.Count)
        {
            WorkflowMonitor.SelectedIndex=index;
            RefreshWorkflow();
        }
    }
    private void WorkflowBackClick(object sender, RoutedEventArgs e)
    {
        if (monitoring)
        {
            if(ReferenceEquals(WorkflowMonitor.SelectedItem,LiveSettingsDetailPage)){BackLiveDetail();return;}
            if(WorkflowMonitor.SelectedIndex!=0) { WorkflowMonitor.SelectedIndex=0; RefreshWorkflow(); return; }
            if(session!=null || !Config.IsEnabled) return;
            monitoring=false; WorkflowMonitor.Visibility=Visibility.Collapsed; Config.Visibility=Visibility.Visible; Config.SelectedIndex=4; RefreshWorkflow(); return;
        }
        if (!Config.IsEnabled) return;
        int page=Config.SelectedIndex;
        if(workflowParents.Count>0) { Config.SelectedIndex=workflowParents.Pop(); RefreshWorkflow(); return; }
        Config.SelectedIndex=page switch { 13=>0, 1=>routeBack, 33=>1, 2=>33, >2 and <5=>page-1, _=>0 };
    }
    private void WorkflowNextClick(object sender, RoutedEventArgs e)
    {
        if (!Config.IsEnabled || workflowParents.Count>0) return;
        int page=Config.SelectedIndex;
        if(page==13) Config.SelectedIndex=1;
        else if(page==1&&(!appCaptureSelected||SelectedAppWindows().Count>0)) {Config.SelectedIndex=33;LoadPlaybackOutputs();}
        else if(page==33) Config.SelectedIndex=2;
        else if(page is >=2 and <4) {Config.SelectedIndex++;if(page==2)RefreshThumbnailTargets();}
    }
    private void ShowWorkflowMonitor()
    {
        monitoring=true;
        monitorStarted=Environment.TickCount64;monitorEnded=0;
        workflowParents.Clear();
        Config.Visibility=Visibility.Collapsed;
        WorkflowMonitor.SelectedIndex=0;
        WorkflowMonitor.Visibility=Visibility.Visible;
        RefreshWorkflow();
    }
    private void RelayStressChanged(object sender,RoutedEventArgs e)=>RefreshWorkflow();
    private void RefreshWorkflow()
    {
        if (WorkflowStage==null || WorkflowBack==null || WorkflowNext==null || WorkflowSummary==null || StopButton==null || StartButton==null || Config==null || WorkflowMonitor==null) return;
        int page=Config.SelectedIndex;
        RefreshLiveShortcutRestrictions();
        RefreshAboutUpdateAvailability();
        RefreshExtensionAvailability();
        RefreshSidebar(page,!Config.IsEnabled);
        RefreshStudioWorkspace();
        string[] stages={"Setup","Display & apps","Destinations","Scenes","Go live"};
        bool busy=!Config.IsEnabled;
        bool root=workflowParents.Count==0;
        bool youtubeDestinationPage=page is 17 or 41;
        int step=monitoring?7:page==13?1:page==33?3:youtubeDestinationPage?4:page is 0 or 1?page+1:page is >=2 and <5?page+2:0;
        string stage=monitoring?(WorkflowMonitor.SelectedIndex==0?"LIVE STUDIO":((WorkflowMonitor.SelectedItem as TabItem)?.Header?.ToString()??"Live studio").ToUpperInvariant()):page==13?"CONNECTION SETUP":page==33?"AUDIO & CAMERA":youtubeDestinationPage?"DESTINATIONS":page is >=0 and <5?stages[page].ToUpperInvariant():((Config.SelectedItem as TabItem)?.Header?.ToString()??"Settings").ToUpperInvariant();
        WorkflowStage.Text=monitoring?stage:step>0?$"{step} / 7 · {stage}":stage;
        if(WorkflowProgress!=null){WorkflowProgress.Value=step;WorkflowProgress.Visibility=!monitoring&&step>0?Visibility.Visible:Visibility.Collapsed;}
        WorkflowSettings.Visibility=!monitoring&&root&&(page is >=0 and <5 or 13 or 33)?Visibility.Visible:Visibility.Collapsed;
        WorkflowSettings.IsEnabled=!busy;
        SelectedRouteSummary.Visibility=!monitoring&&page==0?Visibility.Collapsed:Visibility.Visible;
        WorkflowBack.Visibility=monitoring?(WorkflowMonitor.SelectedIndex!=0||session==null?Visibility.Visible:Visibility.Collapsed):(page>0&&!ReferenceEquals(Config.SelectedItem,StudioHomePage)?Visibility.Visible:Visibility.Collapsed);
        WorkflowBack.IsEnabled=monitoring&&WorkflowMonitor.SelectedIndex!=0 || !busy && session==null;
        WorkflowBack.Content=monitoring?(ReferenceEquals(WorkflowMonitor.SelectedItem,LiveSettingsDetailPage)?(liveDetailParents.Count>0?"Back to "+liveDetailParents.Peek().Header:ReferenceEquals(liveDetailRoot,MoreControlsPage)?"Back to more controls":"Back to settings"):WorkflowMonitor.SelectedIndex!=0?"Back to live studio":"Back to review"):"Back";
        WorkflowNext.Visibility=!monitoring&&root&&(page is >=1 and <4 or 13 or 33)?Visibility.Visible:Visibility.Collapsed;
        WorkflowNext.IsEnabled=!busy&&(page!=1||!appCaptureSelected||SelectedAppWindows().Count>0);
        WorkflowNext.Content=page switch {13=>"Choose display & apps  ›",1=>"Configure audio & camera  ›",33=>"Choose destinations  ›",2=>"Set up scenes  ›",3=>"Review stream  ›",_=>"Continue  ›"};
        StartButton.Visibility=!monitoring&&root&&page==4?Visibility.Visible:Visibility.Collapsed;
        if(StressFeedOptions!=null)StressFeedOptions.Visibility=RelayStressTest?.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        StartButton.Content=RelayStressTest?.IsChecked==true?"Start stress test":"Start streaming";
        StopButton.Content=(session?.IsRelayTest==true||RelayStressTest?.IsChecked==true)?"Stop stress test":"Stop stream";
        StopButton.Visibility=monitoring&&StopButton.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        if(page==4)
            WorkflowSummary.Text=(RelayStressTest?.IsChecked==true?"LOCAL STRESS TEST — no publishing; optional local recording\n":"")+$"Route: {SelectedRouteSummary.Text}\nVideo: {CaptureSourceSummary()} · {SelectedOutputHeight}p · {FpsValue.Text} fps\nGame / system audio: {(appCaptureSelected?(UseSelectedAppAudio?"Selected app audio (automatic)":"None"):AudioDevice.Text.Trim().Length==0?"None":AudioDevice.Text.Trim())}\nMicrophone: {(MicrophoneDevice.Text.Trim().Length==0?"None":MicrophoneDevice.Text.Trim()+(PushToTalkEnabled.IsChecked==true?" (push to talk · "+PushToTalkKeyText()+")":StartMicMuted.IsChecked==true?" (starts muted)":" (starts live)"))}\nCamera: {(EnableCamera.IsChecked==true?"Enabled":"Off")}\nEnabled feeds: {(RelayStressTest?.IsChecked==true?(StressFeedMode?.SelectedIndex switch {1=>"Horizontal",2=>"Vertical",3=>"Horizontal + vertical",_=>"Match enabled destinations (horizontal if none)"}):rows.Count(r=>r.Enabled.IsChecked==true).ToString())}\nCustom layout: {(UseCustomLayout.IsChecked==true?"Enabled":"Default")}\nRecording: {(Record.IsChecked==true?"Enabled":"Off")}";
    }
    private void StressFeedChanged(object sender,SelectionChangedEventArgs e){if(IsLoaded)RefreshWorkflow();}
    private void NetworkChanged(object sender, SelectionChangedEventArgs? e)
    {
        if (AdapterPanel == null || PhonePanel == null || RouteHelp == null || GamePanel == null || PhoneModeCard == null || DedicatedModeCard == null || DirectModeCard == null || CompatibilityMode == null) return;
        CompatibilityMode.IsChecked = NetworkMode.SelectedIndex == 3;
        if (SelectedRouteSummary != null) SelectedRouteSummary.Text = NetworkMode.SelectedIndex switch { 0=>"Phone relay · protected route", 1=>"Dedicated network · protected route", 3=>"Phone relay · compatibility tunnel", _=>"Direct stream · shared system route" };
        GamePanel.Visibility = NetworkMode.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
        AdapterPanel.Visibility = NetworkMode.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
        PhonePanel.Visibility = NetworkMode.SelectedIndex is 0 or 3 ? Visibility.Visible : Visibility.Collapsed;
        RouteHelp.Text = NetworkMode.SelectedIndex switch {
            0 => "The phone receives compatible encoder feeds and publishes using its selected Cellular or Wi-Fi uplink.",
            3 => "Compatibility mode: PC publishes; phone forwards each connection through its selected uplink.",
            1 => "Choose a separate network for streaming. Ingest hostnames are resolved through that adapter only; no fallback to the gaming route.",
            _ => "Unprotected: streaming may use your gaming network. Use only if this is intentional."
        };
        foreach (var row in rows) row.RemoteIpPanel.Visibility = NetworkMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void SelectRouteCard(object sender, RoutedEventArgs e)
    {
        if (session is not null || sender is not Button button || !int.TryParse(button.Tag?.ToString(),out int mode)) return;
        if(!Config.IsEnabled) return;
        if (mode!=0 || NetworkMode.SelectedIndex!=3) NetworkMode.SelectedIndex=mode;
        NetworkChanged(this,null);
        workflowParents.Clear();
        routeBack=mode==2?0:13;
        Config.SelectedIndex=mode==2?1:13;
    }
    private void CompatibilityChanged(object sender, RoutedEventArgs e)
    {
        if (session is not null || NetworkMode.SelectedIndex is not (0 or 3)) return;
        NetworkMode.SelectedIndex=CompatibilityMode.IsChecked==true?3:0;
    }
    private void PairingFieldsChanged(object sender, RoutedEventArgs e)
    {
        if (PairingSummary==null || PhoneAddress==null || Fingerprint==null || Token==null) return;
        bool valid=PhonePairing.TryParse(PhoneAddress.Text+"\n"+Fingerprint.Text+"\n"+Token.Password,out _,out _,out _);
        PairingSummary.Text=valid?"Pairing details ready · "+PhoneAddress.Text.Trim()+"\nClick Pair / verify phone to authenticate the connection.":"Start the relay on Android and scan your PC's QR.";
    }
    private void EstimateBandwidth(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Bitrate.Text, out int bitrate))
        {
            MessageBox.Show(this, "Enter a valid planned video bitrate in Capture.", "Bandwidth estimate");
            return;
        }
        try
        {
            var enabled = rows.Where(r => r.Enabled.IsChecked == true).ToArray();
            if(!BitrateGroups.Valid(bitrate))throw new ArgumentException("Invalid default bitrate.");
            var plan=BandwidthPlan.Estimate(enabled.Select(r=>new BitrateFeed(r.Format.SelectedIndex==1,BitrateGroups.ParseOverride(r.Rate.Text)??bitrate)),160,NetworkMode.SelectedIndex==0,NetworkMode.SelectedIndex==3);
            BandwidthSummary.Text = $"PC streaming path: {plan.PcUplinkMbps:F2} Mbps payload / {plan.SuggestedPcMbps:F2} Mbps with headroom.\n" +
                (plan.CellularUplinkMbps > 0 ? $"Phone uplink: {plan.CellularUplinkMbps:F2} Mbps payload / {plan.SuggestedCellularMbps:F2} Mbps with headroom.\n" : "") +
                $"{plan.EncodedFeeds} network encoder group(s). Payload estimate only.";
        }
        catch (ArgumentException ex) { BandwidthSummary.Text = ex.Message; }
    }
    private void PastePairing(object sender, RoutedEventArgs e)
    {
        // Clipboard access is explicit; never log or persist pairing material.
        try
        {
            if (!PhonePairing.TryParse(Clipboard.GetText(), out var address, out var fingerprint, out var token))
            {
                MessageBox.Show(this, "Copy pairing details in Stream-sys32 on your phone, then paste the complete three-line payload.", "Pair phone", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            PhoneAddress.Text = address;
            Fingerprint.Text = fingerprint;
            Token.Password = token;
            Log("Phone pairing fields populated. Verify the phone identity before streaming.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(this, "Clipboard is temporarily unavailable. Try again or enter pairing details manually.", "Pair phone");
        }
    }
    private void RefreshAdapters(object sender, RoutedEventArgs e) => LoadAdapters();
    private void LoadAdapters()
    {
        var current = Adapter.SelectedItem as AdapterChoice;
        var game = GameAdapter.SelectedItem as AdapterChoice;
        try
        {
            var choices = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback).SelectMany(n => {
                    var p = n.GetIPProperties();
                    int? index = p.GetIPv4Properties()?.Index;
                    return p.UnicastAddresses.Where(a => index.HasValue && a.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(a.Address)).Select(a => new AdapterChoice(index!.Value,a.Address,$"{n.Name} — {a.Address} (#{index})"));
                }).ToArray();
            Adapter.ItemsSource = choices;
            Adapter.SelectedItem = choices.FirstOrDefault(c => c == current);
            GameAdapter.ItemsSource = choices;
            GameAdapter.SelectedItem = choices.FirstOrDefault(c => c == game);
            // Require explicit selection, never auto-select Ethernet or Wi-Fi.
        } catch { Adapter.ItemsSource = null; GameAdapter.ItemsSource = null; }
    }
    private void AddDestination(object sender, RoutedEventArgs e)
    {
        AddRow("Account " + (rows.Count+1), "");
        NavigateCard(Config.Items.IndexOf(rows[^1].DetailPage));
    }
    private void AddRow(string name, string server)
    {
        var panel = new StackPanel();
        var card = new Border { Child = panel, CornerRadius = new CornerRadius(12), Padding = new Thickness(14), Margin = new Thickness(0,12,0,4),
            BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty,"SurfaceBrush");card.SetResourceReference(Border.BorderBrushProperty,"BorderBrush");
        var header = new DockPanel();
        var remove = new Button { Content="Remove", HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(8,0,0,0) };
        StudioIcon.SetData(remove,System.Windows.Media.Geometry.Parse("M5,5 L19,19 M19,5 L5,19"));
        DockPanel.SetDock(remove,Dock.Right); header.Children.Add(remove);
        var enabled = new CheckBox { Content="Include in stream", IsChecked=false };
        header.Children.Add(enabled); panel.Children.Add(header);
        TextBox Field(string caption, string value) {
            panel.Children.Add(new TextBlock { Text=caption });
            var box = new TextBox { Text=value };
            panel.Children.Add(box); return box;
        }
        var label = Field("Account name", name);
        var url = Field("Ingest server", server);
        panel.Children.Add(new TextBlock { Text="Stream key" });
        var key = new PasswordBox(); panel.Children.Add(key);
        var vaultActions = new WrapPanel();
        void VaultButton(string title, Action action)
        {
            var button = new Button { Content=title };
            StudioIcon.Apply(button,title=="Save key"?StudioIcon.Save:title=="Load key"?StudioIcon.Download:StudioIcon.Trash);
            button.Click += (_,_) =>
            {
                try { action(); }
                catch (ArgumentException ex) { MessageBox.Show(this,ex.Message,"Stream key vault"); }
                catch { MessageBox.Show(this,"Windows Credential Manager operation failed. No key was logged.","Stream key vault"); }
            };
            vaultActions.Children.Add(button);
        }
        string VaultTarget() => StreamKeyVault.Target(label.Text,url.Text);
        VaultButton("Save key", () =>
        {
            var target=VaultTarget();
            if (MessageBox.Show(this,"Save or replace this account's stream key in Windows Credential Manager for your Windows user? Keep the same account label and server to load it later. Portable profiles never include saved keys.","Save stream key",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
            StreamKeyVault.Save(target,key.Password);
            Log("Stream key saved in Windows Credential Manager.");
        });
        VaultButton("Load key", () =>
        {
            var saved=StreamKeyVault.Load(VaultTarget());
            if (saved is null) { MessageBox.Show(this,"No saved key for this account label and ingest server.","Stream key vault"); return; }
            key.Password=saved;
            Log("Saved stream key loaded.");
        });
        VaultButton("Forget key", () =>
        {
            if (MessageBox.Show(this,"Remove the saved key for this account label and ingest server from Windows Credential Manager?","Forget stream key",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
            var removed=StreamKeyVault.Delete(VaultTarget());
            key.Clear();
            Log(removed ? "Saved stream key removed." : "No saved stream key found.");
        });
        var vaultPanel=new StackPanel(); vaultPanel.Children.Add(vaultActions);
        var vaultHint=new TextBlock { Text="Windows-only · same account name and server required · never exported." };vaultHint.SetResourceReference(TextBlock.ForegroundProperty,"MutedBrush");vaultPanel.Children.Add(vaultHint);
        var vaultButton=new Button { Content="Saved stream key", Style=(Style)FindResource("NavigationCard") };
        StudioIcon.SetData(vaultButton,System.Windows.Media.Geometry.Parse("M7,3 A5,5 0 1 0 7,13 A5,5 0 1 0 7,3 M11,12 L21,22 M16,17 L19,14 M19,20 L22,17"));
        panel.Children.Add(vaultButton);

        var format = new ComboBox { ItemsSource=new[] {"Horizontal · 16:9","Vertical · 9:16"}, SelectedIndex=0 };
        panel.Children.Add(format);
        var ipPanel = new StackPanel();
        ipPanel.Children.Add(new TextBlock { Text="Optional ingest IPv4 override (advanced)" });
        var ip = new TextBox();
        ipPanel.Children.Add(ip);
        panel.Children.Add(ipPanel);
        var details=new StackPanel();
        while(panel.Children.Count>1)
        {
            var child=panel.Children[1];
            panel.Children.RemoveAt(1);
            details.Children.Add(child);
        }
        var summary=new Button { Content="Manage", HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0) };
        StudioIcon.SetData(summary,System.Windows.Media.Geometry.Parse("M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 M12,2 L14,5 17,5 20,8 19,11 22,12 19,14 20,17 17,20 14,19 12,22 10,19 7,20 4,17 5,14 2,12 5,10 4,7 7,4 10,5 Z"));
        var title=new TextBlock {FontSize=17,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
        title.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=label});
        var titleRow=new DockPanel();DockPanel.SetDock(summary,Dock.Right);titleRow.Children.Add(summary);
        var markHost=new ContentControl{Content=StudioIcon.PlatformMark(StudioIcon.PlatformFromServer(url.Text))};DockPanel.SetDock(markHost,Dock.Left);titleRow.Children.Add(markHost);titleRow.Children.Add(title);
        url.TextChanged+=(_,_)=>markHost.Content=StudioIcon.PlatformMark(StudioIcon.PlatformFromServer(url.Text));
        panel.Children.Insert(0,titleRow);
        details.Children.Remove(format);
        panel.Children.Add(new TextBlock{Text="Video format",Margin=new Thickness(0,8,0,0)});
        panel.Children.Add(format);
        panel.Children.Add(new TextBlock{Text="Video bitrate (kbps) · blank uses default",Margin=new Thickness(0,8,0,0)});
        var rate=new TextBox{MaxLength=5,ToolTip="500–25000 kbps. Example: YouTube 17000, Twitch 6000, Kick 8000. Check channel limits."};
        System.Windows.Automation.AutomationProperties.SetName(rate,"Destination video bitrate");
        var ratePreset=new ComboBox();
        System.Windows.Automation.AutomationProperties.SetName(ratePreset,"Destination bitrate preset");
        panel.Children.Add(ratePreset);
        panel.Children.Add(rate);
        WireNumericPresets(ratePreset,rate,RatePresets,allowDefault:true);
        var readiness=new TextBlock();readiness.SetResourceReference(TextBlock.ForegroundProperty,"MutedBrush");
        void UpdateReadiness(){readiness.Text=key.Password.Length==0?"Not connected · manage this destination":"Ready to select · stream credentials available";}
        key.PasswordChanged+=(_,_)=>UpdateReadiness();UpdateReadiness();panel.Children.Add(readiness);
        // Dynamic destination pages are kept alive to preserve edit state and secrets.
        var detailPage=new TabItem { Header="Destination details" };
        var detailScroll=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Content=details };
        detailPage.Content=detailScroll;
        var keyPage=new TabItem { Header="Saved stream key", Content=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Content=vaultPanel } };
        Config.Items.Add(detailPage); Config.Items.Add(keyPage);
        summary.Click += (_,_) => NavigateCard(Config.Items.IndexOf(detailPage));
        vaultButton.Click += (_,_) => NavigateCard(Config.Items.IndexOf(keyPage));
        var row = new DestinationRow { Panel=panel, Label=label, Server=url, Key=key, Format=format, Rate=rate, RemoteIp=ip, RemoteIpPanel=ipPanel, Enabled=enabled, DetailPage=detailPage, KeyPage=keyPage, Manage=summary, Remove=remove };
        remove.Click += (_, _) => { rows.Remove(row); Destinations.Children.Remove(card); key.Clear(); detailPage.Content=null; keyPage.Content=null; Config.Items.Remove(detailPage); Config.Items.Remove(keyPage); RefreshPlatformAccounts(); RefreshDestinationEmpty(); QueuePreferenceSave(); };
        rows.Add(row); WireDestinationPreferences(row); RefreshDestinationEmpty();
        Destinations.Children.Add(card);
        ipPanel.Visibility = NetworkMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void MarkAccountDestination(DestinationRow row)
    {
        // Browser-authorized feeds are selected in setup, not edited as raw credentials.
        row.Manage.Visibility=Visibility.Collapsed;
    }
    private void ExportProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            if(!int.TryParse(Bitrate.Text,out var bitrate)) throw new ArgumentException("Invalid bitrate.");
            var profile = new StreamingProfile(1,"desktop",
                ComboText(Encoder),bitrate,ReadOutputFps(),AudioDevice.Text.Trim(),
                rows.Select(r=>new ProfileOutput(r.Label.Text.Trim(),r.Server.Text.Trim(),r.Format.SelectedIndex==1,r.Enabled.IsChecked==true,BitrateGroups.ParseOverride(r.Rate.Text))).ToArray());
            var content=ProfileCodec.Encode(profile);
            var picker=new SaveFileDialog { Filter="Stream-sys32 profile (*.json)|*.json", DefaultExt=".json", AddExtension=true };
            if(picker.ShowDialog(this)==true) { File.WriteAllText(picker.FileName,content); Log("Profile exported without credentials."); }
        }
        catch { MessageBox.Show(this,"Profile contains incomplete or invalid settings. Disable or remove empty rows before exporting.","Profile",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }
    private void ImportProfile(object sender, RoutedEventArgs e)
    {
        var picker=new OpenFileDialog { Filter="Stream-sys32 profile (*.json)|*.json" };
        if(picker.ShowDialog(this)!=true) return;
        try
        {
            if(new FileInfo(picker.FileName).Length>1_048_576) throw new ArgumentException();
            var profile=ProfileCodec.Decode(File.ReadAllText(picker.FileName));
            if(MessageBox.Show(this,"Replace current capture settings and destination rows? Existing session keys will be cleared. Network and FFmpeg paths are not imported.","Import profile",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
            for(int i=0;i<Encoder.Items.Count;i++) if((Encoder.Items[i] as ComboBoxItem)?.Content?.ToString()==profile.Encoder) Encoder.SelectedIndex=i;
            Bitrate.Text=profile.BitrateKbps.ToString(); FpsValue.Text=profile.Fps.ToString(); AudioDevice.Text=profile.AudioDevice;
            foreach(var r in rows) r.Key.Clear();
            foreach(var old in rows) { old.Key.Clear(); old.DetailPage.Content=null; old.KeyPage.Content=null; Config.Items.Remove(old.DetailPage); Config.Items.Remove(old.KeyPage); }
            rows.Clear(); Destinations.Children.Clear(); RefreshDestinationEmpty(); RefreshPlatformAccounts();
            foreach(var output in profile.Outputs)
            {
                AddRow(output.Label,output.Server); var row=rows[^1]; row.Format.SelectedIndex=output.Vertical?1:0; row.Rate.Text=output.BitrateOverride?.ToString()??""; row.Enabled.IsChecked=output.Enabled;
            }
            QueuePreferenceSave();
            Log("Profile imported. Enter stream keys before starting.");
        }
        catch { MessageBox.Show(this,"Invalid, oversized or unsupported profile.","Import profile",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }
    private void BrowseRecording(object sender, RoutedEventArgs e)
    {
        var native=EnableNativeFull.IsChecked==true;
        var picker = new SaveFileDialog { Filter=native?"Native Matroska recording (*.mkv)|*.mkv|Native FLV recording (*.flv)|*.flv":"Matroska recording (*.mkv)|*.mkv", DefaultExt=".mkv", AddExtension=true };
        if (picker.ShowDialog(this) == true) RecordPath.Text = picker.FileName;
    }
    private static readonly string[] RatePresets={"1500","2500","3500","4500","6000","8000","10000","12000","17000","20000","25000"};
    private static void WireNumericPresets(ComboBox selector,TextBox value,IEnumerable<string> presets,bool allowDefault=false,bool matchOutput=false)
    {
        var choices=presets.ToList();
        if(allowDefault)choices.Insert(0,"Use default");
        if(matchOutput)choices.Insert(0,"Match output FPS");
        choices.Add("Custom");
        selector.ItemsSource=choices;
        bool syncing=false;
        void Sync()
        {
            if(syncing)return;
            syncing=true;
            try
            {
                string choice=allowDefault&&string.IsNullOrWhiteSpace(value.Text)?"Use default":
                    matchOutput&&value.Text=="0"?"Match output FPS":
                    choices.Contains(value.Text)&&value.Text!="Custom"?value.Text:"Custom";
                selector.SelectedItem=choice;
                value.Visibility=choice=="Custom"?Visibility.Visible:Visibility.Collapsed;
            }
            finally{syncing=false;}
        }
        selector.SelectionChanged+=(_,_)=>{
            if(syncing||selector.SelectedItem is not string choice)return;
            syncing=true;
            try
            {
                value.Visibility=choice=="Custom"?Visibility.Visible:Visibility.Collapsed;
                if(choice=="Custom")
                {
                    if(string.IsNullOrWhiteSpace(value.Text)||value.Text=="0")value.Text=matchOutput?"30":"";
                    value.Focus();value.SelectAll();
                }
                else value.Text=choice=="Use default"?"":choice=="Match output FPS"?"0":choice;
            }
            finally{syncing=false;}
        };
        value.TextChanged+=(_,_)=>{if(!value.IsKeyboardFocusWithin)Sync();};
        Sync();
    }
    private int ReadOutputFps()
    {
        if(!int.TryParse(FpsValue.Text,out int fps)||!ExperimentalCapture.ValidOutputFps(fps))
            throw new ArgumentException("Choose an output FPS from 15 to 60.");
        return fps;
    }
    private int ReadAppFpsLimit()
    {
        if(!int.TryParse(AppFpsValue.Text,out int limit)||!ExperimentalCapture.ValidSourceLimit(limit)||
            limit==0&&!Equals(ExperimentalCaptureLimit.SelectedItem,"Match output FPS"))
            throw new ArgumentException("Choose a selected-app FPS from 15 to 60, or Match output FPS.");
        return limit;
    }
    private static string ComboText(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
    private static bool IsPrivateV4(IPAddress address) {
        var b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
    }
    private static bool IsPublicV4(IPAddress address) {
        var b = address.GetAddressBytes();
        return b.Length == 4 && b[0] is >= 1 and <= 223 && b[0] != 127 && !IsPrivateV4(address) &&
            !(b[0] == 169 && b[1] == 254) && !(b[0] == 100 && b[1] is >= 64 and <= 127) &&
            !(b[0] == 198 && b[1] is 18 or 19);
    }
    private void Log(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => Log(text))); return; }
        LatestActivity.Text=text;
        Events.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
        if (Events.Text.Length > 18000) Events.Text = Events.Text[^12000..];
        Events.ScrollToEnd();
    }
    private void StartTelemetry(AdapterChoice? game, AdapterChoice? stream)
    {
        monitoredGame=game; monitoredStream=stream;
        lastMeasurement=DateTime.MinValue;
        telemetry.Start();
        UpdateTelemetry();
    }
    private void UpdateTelemetry()
    {
        if (monitoredGame is null || monitoredStream is null) return;
        try
        {
            var game = GameProtection.Read(monitoredGame);
            var stream = GameProtection.Read(monitoredStream);
            bool gameUp = game.Up;
            if (!gameUp || !GameProtection.IsSampleDefaultRoute(monitoredGame))
            {
                // A power-managed adapter can briefly report down when AC is removed. Only an adapter that is down
                // (never a changed default route) gets a short, bounded re-check, and only right after a power or
                // network transition. Otherwise the original immediate fail-closed stop is unchanged.
                long faultNow = Environment.TickCount64;
                if (!gameUp && GameFaultGrace(faultNow, 1)) return;
                Log("Gaming default route changed or disconnected; stopping session. No fallback.");
                RequestCaptureStop(StopInitiator.GameProtection, StopReason.GameRouteLost, gameFaultSince == 0 ? 0 : (int)Math.Min(int.MaxValue, faultNow - gameFaultSince)); telemetry.Stop(); return;
            }
            gameFaultSince = 0;
            if(!stream.Up)
            {
                NetworkHealth.Text="Streaming adapter unavailable · waiting for the original adapter; no fallback.";
                lastMeasurement=DateTime.MinValue;
                return;
            }
            var now = DateTime.UtcNow;
            if (lastMeasurement != DateTime.MinValue)
            {
                var elapsed = Math.Max(0.1,(now-lastMeasurement).TotalSeconds);
                double Mbps(long nowBytes,long before)=>Math.Max(0,nowBytes-before)*8/1_000_000.0/elapsed;
                NetworkHealth.Text=$"Gaming adapter ↓{Mbps(game.Rx,lastGameRx):F2} ↑{Mbps(game.Tx,lastGameTx):F2} Mbps   |   Streaming adapter ↓{Mbps(stream.Rx,lastStreamRx):F2} ↑{Mbps(stream.Tx,lastStreamTx):F2} Mbps";
            }
            lastMeasurement=now; lastGameTx=game.Tx; lastGameRx=game.Rx; lastStreamTx=stream.Tx; lastStreamRx=stream.Rx;
        }
        catch
        {
            long now = Environment.TickCount64;
            if (GameFaultGrace(now, 2)) return;
            Log("Unable to verify protected adapter; stopping session.");
            session?.Stop(StopInitiator.GameProtection, StopReason.AdapterUnverifiable, gameFaultSince == 0 ? 0 : (int)Math.Min(int.MaxValue, now - gameFaultSince)); telemetry.Stop();
        }
    }
    private long gameFaultSince;
    private const int PowerTransitionWindowMs = 30000, GameFaultGraceMs = 10000;
    // True while a protected-adapter check may be retried: a power or network transition happened in the last 30 s and the
    // fault is under 10 s old. Never extends beyond that, so an unsafe route still stops the session.
    private bool GameFaultGrace(long now, int kind)
    {
        if (session?.RecentPowerTransition(PowerTransitionWindowMs) != true) return false;
        if (gameFaultSince == 0)
        {
            gameFaultSince = now;
            Log("Gaming adapter status was unavailable during a power or network transition; re-checking for up to 10 seconds before stopping. No fallback.");
            NativeDiagnosticLog.Write("telemetry.grace", kind, 0);
        }
        return now - gameFaultSince < GameFaultGraceMs;
    }
    private PowerMonitor? powerMonitor;
    private void StartPowerMonitor()
    {
        StopPowerMonitor();
        // Handlers run off the UI thread; NotifyPower is thread-safe and only records the transition.
        powerMonitor = new PowerMonitor(kind => session?.NotifyPower(kind));
        if (!powerMonitor.Available) Log("Power transition monitor unavailable; streaming and recovery are unaffected.");
    }
    private void StopPowerMonitor() { powerMonitor?.Dispose(); powerMonitor = null; }
    private bool captureStopRequested;
    private void RequestCaptureStop(StopInitiator initiator = StopInitiator.Unknown, StopReason reason = StopReason.Unspecified, int detail = 0){captureStopRequested=true;pendingBitrate=null;session?.Stop(initiator,reason,detail);}
    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (session != null || pairingBusy || captureProbeBusy || youtubeOperation!=null) return;
        SavePreferences();
        captureStopRequested=false;
        RemoteCameraEffects? pendingPhoneEffects=null;
        PreparedLayouts? preparedLayouts=null;
        string? pendingBreakImage=null,pendingEndingImage=null;
        PreparedCustomScenes? preparedCustom=null;SceneTransitionCue? transitionCue=null;SceneDataFile? liveDataFile=null,trackerDataFile=null;BrowserSceneFrames? browserFrames=null;
        bitrateRestarting=false;pendingBitrate=null;
        try
        {
            var mode = NetworkMode.SelectedIndex switch { 0=>RouteMode.AndroidFanout, 1=>RouteMode.Interface, 3=>RouteMode.Android, _=>RouteMode.Default };
            bool relayTest=RelayStressTest.IsChecked==true;
            if(relayTest&&mode!=RouteMode.AndroidFanout)throw new ArgumentException("Stress test requires standard Phone relay mode, not Direct, Dedicated or compatibility tunnel.");
            var adapter = Adapter.SelectedItem as AdapterChoice;
            var phone = (IPEndPoint?)null;
            string fingerprint = Fingerprint.Text.Trim().Replace(":", "");
            string token = Token.Password.Trim();
            if (mode != RouteMode.Default && adapter is null) throw new ArgumentException("Select your streaming adapter explicitly.");
            if (mode is RouteMode.Android or RouteMode.AndroidFanout)
            {
                if (!IPEndPoint.TryParse(PhoneAddress.Text.Trim(),out phone) || !IsPrivateV4(phone.Address) || phone.Port != 9443)
                    throw new ArgumentException("Enter the phone's private IPv4 address and port 9443.");
                if (fingerprint.Length != 64 || fingerprint.Any(c => !Uri.IsHexDigit(c)) ||
                    token.Length < 40 || token.Length > 64 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c!='-' && c!='_' && c!='='))
                    throw new ArgumentException("Enter the pairing fingerprint and token displayed by the phone.");
            }
            bool nativeFull=EnableNativeFull.IsChecked==true;
            var nativeVersion=nativeFull?NativeEngineExtension.Installed()?.Version:null;
            bool nativeV3=nativeVersion is "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8",nativeV4=nativeVersion is "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8",nativeV2=nativeVersion is ("0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8");
            bool nativeAsync=nativeV2&&EnableNativeAsync.IsChecked==true;
            bool phoneCamera=EnableCamera.IsChecked==true&&CameraDevice.Text.Trim()==PhoneCameraClient.DeviceName;
            if(phoneCamera&&(mode!=RouteMode.AndroidFanout||nativeVersion is not ("0.2.6" or "0.2.7" or "0.2.8")))throw new ArgumentException("Paired phone camera requires standard Phone relay and native end-to-end engine v0.2.6 or v0.2.7.");
            if(!nativeV4&&((UseCustomLayout.IsChecked==true&&new[]{layouts.Horizontal,layouts.Vertical}.Any(l=>l.Layers.Any(x=>x.Visible&&x.Source==LayoutSource.Browser)))||(CustomScenesEnabled.IsChecked==true&&customScenes.Any(s=>new[]{s.Layouts.Horizontal,s.Layouts.Vertical}.Any(l=>l.Layers.Any(x=>x.Visible&&x.Source==LayoutSource.Browser))))))throw new ArgumentException("Visible browser overlays require a compatible native engine v0.1.4+. Hide them or disable the relevant scene layouts for FFmpeg.");
            if(EnableLiveData.IsChecked==true&&!nativeV4)throw new ArgumentException("External live data requires native engine v0.1.4 or newer compatible version.");
            var enhancement=nativeFull?VideoEnhancementStore.Active():null;
            if(enhancement!=null&&nativeVersion is not ("0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))throw new ArgumentException("Video Enhancement requires native engine v0.2.1, v0.2.2, v0.2.4 or v0.2.5. Import it or disable the extension in Settings.");
            if (!int.TryParse(Bitrate.Text, out int bitrate) || bitrate is < 500 or > 25000)
                throw new ArgumentException("Choose a bitrate from 500 to 25000 kbps.");
            int fps=ReadOutputFps();
            int outputHeight=SelectedOutputHeight;
            var targets = new List<Target>();
            var keys = new HashSet<(string,string)>();
            if(relayTest)
            {
                var rates=LocalStressFeeds.Select(StressFeedMode.SelectedIndex,bitrate,()=>rows.Where(r=>r.Enabled.IsChecked==true).Select(r=>new BitrateFeed(r.Format.SelectedIndex==1,BitrateGroups.ParseOverride(r.Rate.Text)??bitrate)).ToArray());
                foreach(var feed in BitrateGroups.Plan(rates))targets.Add(Target.LocalTest(feed,bitrate));
            }
            else foreach (var row in rows.Where(r => r.Enabled.IsChecked == true))
            {
                var label = row.Label.Text.Trim();
                if (label.Length == 0 || label.Length > 120) throw new ArgumentException("Every output needs a valid label.");
                if (!Uri.TryCreate(row.Server.Text.Trim(),UriKind.Absolute,out var uri) ||
                    uri.Scheme is not ("rtmp" or "rtmps") || !string.IsNullOrEmpty(uri.UserInfo) ||
                    !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
                    uri.HostNameType != UriHostNameType.Dns || uri.AbsolutePath.Trim('/').Length == 0 ||
                    NetworkTunnel.RemotePort(uri) is not (1935 or 443))
                    throw new ArgumentException("Use a valid RTMP(S) ingest hostname and application path (port 1935 or 443).");
                if (uri.Scheme=="rtmp" && AllowPlain.IsChecked != true) throw new ArgumentException("Plain RTMP requires explicit consent.");
                var key = row.Key.Password.Trim();
                if (key.Length==0 || key.Length>512 || key.Any(c => c < 32 || c > 126)) throw new ArgumentException("Each output requires a stream key.");
                if (!keys.Add((uri.IdnHost.ToLowerInvariant(),key))) throw new ArgumentException("Duplicate stream key for the same host.");
                IPAddress? remote = null;
                if (mode == RouteMode.Interface && !string.IsNullOrWhiteSpace(row.RemoteIp.Text) && (!IPAddress.TryParse(row.RemoteIp.Text.Trim(), out remote) || !IsPublicV4(remote)))
                    throw new ArgumentException("The optional ingest address must be a public IPv4 address. Leave it blank for automatic resolution.");
                targets.Add(new Target(label,uri,key,row.Format.SelectedIndex==1,remote,BitrateGroups.ParseOverride(row.Rate.Text)));
            }
            if (targets.Count > 16) throw new ArgumentException("Experimental build supports at most 16 outputs per session.");
            string? record = null;
            if (Record.IsChecked == true)
            {
                if (!Path.IsPathFullyQualified(RecordPath.Text) || !(RecordPath.Text.EndsWith(".mkv",StringComparison.OrdinalIgnoreCase)||nativeFull&&RecordPath.Text.EndsWith(".flv",StringComparison.OrdinalIgnoreCase)) ||
                    File.Exists(RecordPath.Text)) throw new ArgumentException(nativeFull?"Choose a new absolute .mkv or .flv recording file.":"Choose a new absolute .mkv recording file.");
                record = RecordPath.Text;
            }
            if (targets.Count==0 && record==null) throw new ArgumentException("Select a destination or recording.");
            var rateGroups=BitrateGroups.Plan(targets.Select(t=>new BitrateFeed(t.Vertical,t.EffectiveKbps(bitrate))),record!=null?bitrate:null);
            var game = GameAdapter.SelectedItem as AdapterChoice;
            if (mode != RouteMode.Default && targets.Count>0)
            {
                if (game is null || adapter is null || game.Index==adapter.Index)
                    throw new ArgumentException("Select distinct gaming and streaming adapters.");
                if(!GameProtection.Read(adapter).Up)throw new ArgumentException("The selected streaming adapter is disconnected. Reconnect it or refresh the network list.");
                if (!GameProtection.IsSampleDefaultRoute(game))
                    throw new ArgumentException("The OS default route does not point to the selected gaming adapter for all available IP families. Correct Windows network metrics/routing before streaming.");
            }
            if (targets.Count>0 && (mode is RouteMode.Android or RouteMode.AndroidFanout))
            {
                if (!await VerifyPhonePairingAsync(requireUplink:!relayTest))
                {
                    MessageBox.Show(this,PairingSummary.Text,"Phone relay preflight",MessageBoxButton.OK,MessageBoxImage.Warning);
                    workflowParents.Clear();
                    routeBack=13;
                    Config.SelectedIndex=13;
                    return;
                }
            }
            var approvedApps=appCaptureSelected?SelectedAppWindows():null;
            if(approvedApps!=null&&approvedApps.Count==0)throw new ArgumentException("Select at least one application in Display & apps.");
            bool appAudio=approvedApps!=null&&UseSelectedAppAudio;
            if(appAudio&&!SelectedAppAudio.Supported)throw new ArgumentException("Selected-app audio requires Windows build 20348 or newer. Disable app audio in Audio & camera to stream silently.");
            if(approvedApps==null&&CaptureDisplay.SelectedItem==null)throw new ArgumentException("Select a display explicitly; the saved display may be unavailable.");
            var display=approvedApps==null?CaptureDisplay.SelectedItem as DisplayCapture:null;
            if(display!=null&&!DisplayCapture.Enumerate().Contains(display))throw new ArgumentException("The display layout changed. Refresh capture displays and choose a monitor again.");
            var consent=approvedApps!=null?$"Only the {approvedApps.Count} approved sources will be captured in the foreground. Executable approvals include new windows from that exact executable during this session. Other windows are replaced by a privacy screen. Audio and optional camera remain as configured. Some games may not support this capture mode.":display==null?"Your entire desktop, including all displays and visible private windows, will be captured.":"Your selected display ("+display+") will be captured. Close sensitive windows before streaming.";
            if(approvedApps!=null)consent+="\n\nApp audio: "+(appAudio?"Only the approved foreground process and its children; other apps are silent.":"Disabled; no system audio will be captured.")+" Microphone remains independent.";
            if(targets.Count>0)
            {
                if(relayTest)consent+="\n\nLOCAL STRESS TEST ONLY: media will be discarded by the paired phone. No platform publishing, stream keys or provider control. "+(record==null?"Local recording is off.":"The explicitly selected local recording will be saved on this PC.")+"";
                else {
                consent+="\n\n"+(mode==RouteMode.Default?"Direct streaming may share your gaming network.":mode==RouteMode.AndroidFanout?"Stream keys are sent over the pinned encrypted connection to your paired phone. Verify the selected phone uplink. Wi-Fi may share the gaming internet connection.":"Streaming will use the selected protected adapter. Verify network isolation.");
                if(mode!=RouteMode.AndroidFanout&&!nativeFull&&EnableNativeRtmp.IsChecked!=true)consent+=" FFmpeg receives stream keys in local process arguments.";
                consent+=" Verify the selected channels and their streaming eligibility."; }

                consent+="\n\nEncoder groups: "+rateGroups.Length+".\n"+string.Join("\n",targets.Select(t=>$"{t.Label}: {t.EffectiveKbps(bitrate):N0} kbps"));
                if(rateGroups.Length>1)consent+="\nMultiple encoders increase GPU/CPU load.";
            }
            bool usePtt=PushToTalkEnabled.IsChecked==true&&MicrophoneDevice.Text.Trim().Length>0;
            if(usePtt&&PushToTalkKeyConflict(pushToTalkKey))throw new ArgumentException("Choose a non-conflicting push-to-talk key in Settings → Shortcuts.");
            if(usePtt)consent+="\n\nMicrophone: push to talk. Hold "+PushToTalkKeyText()+" to speak. Starts silent. The microphone mute shortcut disables or arms push to talk; system audio is unaffected.";
            var managedSelected=relayTest?Array.Empty<ManagedYouTube>():SelectedManagedYouTube();
            if(managedSelected.Length>0&&youtube?.IsConnected!=true)throw new ArgumentException("Reconnect YouTube before starting prepared broadcasts.");
            consent+=ManagedYouTubeConsent(managedSelected);
            if(!nativeFull&&EnableNativeExtension.IsChecked==true)
                consent+="\n\nUse the locally installed SYS32 Native Engine extension for approved-window GPU I420 capture. FFmpeg remains downstream; no automatic fallback to the built-in capture module.";
            bool experimental=!nativeFull&&ExperimentalGpuEngine.IsChecked==true;
            int sourceLimit=approvedApps==null?30:ReadAppFpsLimit();
            bool gamePriority=(experimental||nativeV3)&&ExperimentalGamePriority.IsChecked==true;
            if(EnableNativeRtmp.IsChecked==true&&mode!=RouteMode.AndroidFanout)consent+="\n\nExperimental native RTMP publisher: sends encoded media over the existing selected route, with no FFmpeg publisher fallback. Capture and encoding may still use FFmpeg.";
            if(EnableNativeWasapi.IsChecked==true)consent+="\n\nExperimental WASAPI: resolve selected capture devices by exact unique name or endpoint ID; no default device or fallback. Native v0.1.3 end-to-end supports experimental push to talk; other paths do not.";
            if(EnableNativeGpuAudio.IsChecked==true)consent+="\n\nNative audio experiment: CPU PCM capture; selected backend performs resampling, mixing and limiting. Device normalization and AAC encoding remain unchanged. No automatic backend fallback.";
            if(approvedApps!=null)consent+=$"\n\nSelected-app source target: {ExperimentalCapture.AppSourceFps(fps,sourceLimit,UseGpuAppCapture.IsChecked==true)} FPS; output: {fps} FPS.";
            if(experimental)consent+="\n\nExperimental GPU-first: NVENC P2, shared resize. "+(gamePriority?"Capture process below normal priority. ":"")+"Scenes still use compatible composition; lower quality or stream FPS is possible.";
            if(nativeFull)
            {
                // Report each unmet prerequisite separately; do not change the native capture safety policy.
                var nativeIssues=new List<string>();
                if(approvedApps==null)
                {
                    if(!nativeV2||display==null)nativeIssues.Add("Display & apps: select an explicit monitor (Native Engine v0.2.0+), or one approved application.");
                }
                else
                {
                    if(approvedApps.Count!=1)nativeIssues.Add("Display & apps: select exactly one approved application for native streaming.");
                    if(UseGpuAppCapture.IsChecked!=true)nativeIssues.Add("Display & apps: enable GPU window capture.");
                }
                if(EnableNativeExtension.IsChecked!=true)nativeIssues.Add("Settings: enable the installed SYS32 Native Engine extension.");
                if(EnableNativeGpuAudio.IsChecked!=true)nativeIssues.Add("Settings: enable native audio processing.");
                if(nativeV3)
                {
                    if(rateGroups.Length is <1 or >2)nativeIssues.Add("Outputs: native streaming supports one or two encoder groups.");
                }
                else if(rateGroups.Length!=1||rateGroups[0].Vertical||usePtt||UseCustomLayout.IsChecked==true)
                    nativeIssues.Add("Native Engine v0.1.2 supports only one horizontal feed without custom layouts or push-to-talk. Upgrade the engine.");
                if(fps is not (30 or 60))nativeIssues.Add($"Video: output FPS is {fps}; native streaming currently requires 30 or 60 FPS.");
                if(EnableCamera.IsChecked==true&&!nativeV2)nativeIssues.Add("Camera: native capture requires a compatible Native Engine v0.2.0 or newer. Installed: "+(nativeVersion??"none")+".");
                if(!nativeV4&&(EnableBreak.IsChecked==true||EnableEnding.IsChecked==true))nativeIssues.Add("Scenes: break/ending scenes require Native Engine v0.1.4 or newer.");
                if(MicrophoneDevice.Text.Trim().Length>0&&EnableNativeWasapi.IsChecked!=true)nativeIssues.Add("Audio: a microphone is selected; enable native WASAPI acquisition in Settings.");
                if(nativeIssues.Count>0)
                    throw new ArgumentException("Native streaming configuration:\n\n"+string.Join("\n",nativeIssues.Select(issue=>"• "+issue)));
                if(nativeV3&&UseCustomLayout.IsChecked==true)foreach(var group in rateGroups){var scene=layouts.For(group.Vertical);scene.Validate();if(scene.Layers.Any(l=>l.Visible&&l.Source!=LayoutSource.Screen&&(!nativeV4||l.Source is not (LayoutSource.Image or LayoutSource.Gif or LayoutSource.Text or LayoutSource.DynamicImage or LayoutSource.Browser)&&!(nativeV2&&l.Source==LayoutSource.Camera)))||!scene.Layers.Any(l=>l.Visible&&l.Source==LayoutSource.Screen)||scene.Layers.Count(l=>l.Visible&&l.Source==LayoutSource.Gif)>1)throw new ArgumentException("Native GPU layout requires a visible screen layer. Native layout supports static images and one small opaque full-frame GIF per group; camera requires v0.2.0.");}
                if(nativeV2&&EnableCamera.IsChecked==true&&(!UseCustomLayout.IsChecked.GetValueOrDefault()||rateGroups.Any(g=>layouts.For(g.Vertical).Layers.Count(l=>l.Visible&&l.Source==LayoutSource.Camera)!=1)))throw new ArgumentException("Camera: enable Use custom stream layouts in Scenes and ensure exactly one visible camera layer in every active orientation (horizontal/vertical). The camera device is not opened until these checks pass.");
                if(nativeV2&&approvedApps==null&&AudioDevice.Text.Trim().Length>0&&EnableNativeWasapi.IsChecked!=true)throw new ArgumentException("Native monitor audio requires the explicit WASAPI input option.");
                if(enhancement!=null)consent+="\n\nVideo Enhancement enabled (GPU scaling and post-processing).";
                if(EnableLiveData.IsChecked==true)consent+="\n\nThe selected local JSON data file may update only declared text or image bindings during this session. Verify the source; values may be visible to viewers.";
                if(nativeV4&&CustomScenesEnabled.IsChecked==true&&customScenes.Count>0)consent+="\n\nCustom scenes with images, text and bounded GIF playback available in the live monitor; no additional capture sources.";
                if(nativeAsync)consent+="\n\nExperimental NVIDIA completion-event mode (AMD uses polling): one frame in flight, no automatic fallback. "+(relayTest?"Local relay test; no internet publishing.":"Live publishing/recording is enabled for this selected route. Hardware stability and platform interoperability are not yet established; monitor output and stop if errors occur.");
                if(phoneCamera)consent+="\n\nThe paired phone camera is controlled explicitly on Android. The PC receives only fresh images over pinned TLS; microphone remains on the PC. Camera is omitted on privacy slate or if stale. Camera/voice alignment needs device testing.";
                else if(nativeV2&&EnableCamera.IsChecked==true)consent+="\n\nNative camera remains enabled until the session stops. AI segmentation is CPU inference with GPU blur/removal composition. Camera is omitted on the privacy slate or if frames are stale.";
                if(NativeLivePipeline.Busy)throw new ArgumentException("A previous native GPU worker is still releasing resources.");
                consent+=nativeV3?"\n\nNative v0.1.3+: switch to the approved app within 15 seconds. Black GPU privacy slate on lost focus/stale capture; resume only the same approved window identity. Already-approved encoded packets may drain. Up to two independent GPU capture/encode groups share AAC. Native FLV/MKV recording and live bitrate control. v0.1.4 additionally enables static scenes, a bounded opaque full-frame GIF overlay and optional low-resolution preview.":"\n\nNative v0.1.2: switch to the approved app within 15 seconds; lost focus or stale capture stops the session. Native FLV/MKV recording; no desktop preview or live bitrate changes.";
            }
            if(EnableCamera.IsChecked==true&&UseCustomLayout.IsChecked==true&&rateGroups.Any(g=>layouts.For(g.Vertical).Layers.Any(l=>l.Visible&&l.Source==LayoutSource.Camera&&l.CameraRoundness>0)))
            {
                if(!nativeFull||!nativeV2)throw new ArgumentException("Rounded camera layers require the native camera-compatible engine.");
                if(SelectedCameraEffect()==CameraEffect.Blur)throw new ArgumentException("Rounded camera layers support no background effect or background removal; set rounding to 0 for blur with this engine.");
            }
            bool nativeAutoAdapt=nativeV3&&AdaptiveRestartEnabled.IsChecked==true&&mode==RouteMode.AndroidFanout&&targets.Count>0&&record==null&&rateGroups.Length==1&&!targets.Any(t=>t.BitrateOverride.HasValue);
            if(nativeAutoAdapt)consent+="\n\nExperimental native adaptive bitrate: "+(relayTest?"local PC-to-phone queue and receipt metrics only (not WAN or platform capacity).":"fresh shared phone publisher congestion reports.")+" Can lower and gradually restore the bitrate without restarting. Manual changes disable automatic control.";
            if(MessageBox.Show(this,consent+"\n\nStart the session?","Start stream",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            Config.IsEnabled=false; StartButton.IsEnabled=false; captureProbeBusy=true;
            SessionStatus.Text="Testing capture engine…";
            if (!nativeFull&&!await CheckEncoderAsync(record!=null||targets.Any(t=>!t.Vertical),targets.Any(t=>t.Vertical),fps,bitrate,EnableBreak.IsChecked==true||EnableEnding.IsChecked==true||EnableCamera.IsChecked==true,MicrophoneDevice.Text.Trim().Length>0||appAudio||(approvedApps==null&&AudioDevice.Text.Trim().Length>0),outputHeight,rateGroups)) { MessageBox.Show(this,EngineStatus.Text,"Capture engine",MessageBoxButton.OK,MessageBoxImage.Warning); return; }
            if(!nativeFull&&ComboText(Encoder)=="auto"&&ActualEncoder()=="libx264"&&MessageBox.Show(this,"No compatible hardware encoder was found. CPU encoding may affect gameplay performance. Continue with x264?","CPU encoding",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            if(nativeFull)EngineStatus.Text="Native end-to-end experimental path; FFmpeg preflight bypassed.";
            Log(EngineStatus.Text);
            var audio=approvedApps!=null?"":AudioDevice.Text.Trim();var mic=MicrophoneDevice.Text.Trim();
            if(audio.Length>256||audio.Any(char.IsControl)||mic.Length>256||mic.Any(char.IsControl))throw new ArgumentException("Invalid audio device.");
            if(mic.Length>0&&string.Equals(mic,audio,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Choose distinct game/system audio and microphone inputs. The same device cannot be captured twice.");
            SessionStatus.Text="Testing selected capture inputs…";
            bool gpuApp=approvedApps!=null&&UseGpuAppCapture.IsChecked==true;
            NativeEngineInstall? nativeEngine=null;
            bool gpuAudio=EnableNativeGpuAudio.IsChecked==true;
            int audioBackend=NativeAudioBackend.IsEnabled?Math.Clamp(NativeAudioBackend.SelectedIndex+1,1,3):2;
            int audioAdapter=audioBackend==1?Math.Clamp(NativeAudioAdapter.SelectedIndex,0,2):0;
            bool nativeWasapi=EnableNativeWasapi.IsChecked==true;
            string? nativeGame=null,nativeMic=null;
            if(nativeWasapi)
            {
                if(!gpuAudio||EnableNativeExtension.IsChecked!=true)throw new ArgumentException("Experimental WASAPI requires native GPU audio processing.");
                if(usePtt&&!nativeV3)throw new ArgumentException("Experimental WASAPI push to talk requires native end-to-end v0.1.3.");
                if(audio.Length>0)nativeGame=await Task.Run(()=>NativeWasapiInput.ResolveCaptureEndpoint(audio));
                if(mic.Length>0)nativeMic=await Task.Run(()=>NativeWasapiInput.ResolveCaptureEndpoint(mic));
                if(nativeGame!=null&&nativeGame==nativeMic)throw new ArgumentException("Game and microphone must use distinct WASAPI endpoints.");
            }
            if(gpuAudio&&EnableNativeExtension.IsChecked!=true)throw new ArgumentException("Enable native GPU capture before selecting GPU audio processing.");
            if(EnableNativeExtension.IsChecked==true)
            {
                if(!gpuApp&&!(nativeFull&&nativeV2&&display!=null))throw new ArgumentException("Native engine requires GPU selected-app capture, or an explicitly selected monitor on v0.2.0.");
                nativeEngine=NativeEngineExtension.Installed()??throw new ArgumentException("Import the native engine extension first.");
                if(nativeFull&&nativeEngine.Version is not ("0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))throw new ArgumentException("Native end-to-end session requires a supported v0.1.2–0.2.5 package (not v0.2.3).");
                if(!await Task.Run(()=>{using var module=new NativeEngineModule(nativeEngine);return module.Probe();}))throw new ArgumentException("Native engine GPU probe failed; disable the extension to explicitly return to the built-in capture engine.");
                if(gpuAudio)
                {
                    if(nativeEngine.Version is not ("0.1.1" or "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))throw new ArgumentException("GPU audio requires native engine v0.1.1 or later supported version.");
                    await Task.Run(()=>{using var module=new NativeEngineModule(nativeEngine);module.OpenAudio(audioBackend,audioAdapter);});
                    Log($"Native audio backend initialization passed: {(audioBackend==1?"D3D12":audioBackend==2?"D3D11":"SSE2")}.");
                }
                Log(nativeFull?$"SYS32 Native Engine v{nativeEngine.Version} · native zero-copy capture and encoding.":$"SYS32 Native Engine v{nativeEngine.Version} · GPU I420 capture enabled; FFmpeg downstream retained.");
            }
            bool borderless=false;
            if(gpuApp&&RequestBorderlessCapture.IsChecked==true)
            {
                borderless=await Task.Run(()=>{if(nativeEngine==null)return GpuWindowCapture.RequestBorderless();using var module=new NativeEngineModule(nativeEngine);return module.Borderless();});
                Log(borderless?"Windows granted borderless capture permission; requested for approved windows.":"Borderless capture unavailable or denied; Windows capture indicator retained.");
            }
            if(gpuApp&&nativeEngine==null&&!await Task.Run(GpuWindowCapture.Supported))throw new ArgumentException("GPU window capture unavailable on this Windows build or driver. Uncheck GPU window capture in Display & apps to explicitly use compatibility mode.");
            bool hasScenes=UseCustomLayout.IsChecked==true||EnableBreak.IsChecked==true||EnableEnding.IsChecked==true||EnableCamera.IsChecked==true;
            var pipeline=nativeEngine!=null?VideoPipeline.Compatible:await SelectVideoPipeline(approvedApps!=null,display,record!=null||targets.Any(t=>!t.Vertical),targets.Any(t=>t.Vertical),hasScenes,fps,bitrate,outputHeight,gpuApp,experimental);
            var probeSize=GpuVideoPipeline.Size(false,outputHeight);
            var probeDisplay=display??DisplayCapture.Enumerate().FirstOrDefault();
            int probeWidth=approvedApps!=null?(gpuApp?probeSize.W:AppWindowCapture.Width):probeDisplay?.Width??probeSize.W;
            int probeHeight=approvedApps!=null?(gpuApp?probeSize.H:AppWindowCapture.Height):probeDisplay?.Height??probeSize.H;
            if(experimental&&!hasScenes)
            {
                var gpuError=await VerifyExperimentalPipeline(pipeline,rateGroups,fps,outputHeight,probeWidth,probeHeight);
                if(gpuError!=null)throw new ArgumentException(gpuError);
            }
            var inputError=nativeFull?null:await VerifyCaptureInputs(nativeGame!=null?"":audio,nativeMic!=null?"":mic,display,approvedApps!=null,fps,GpuVideoPipeline.Desktop(pipeline));
            if(inputError!=null){Log(inputError);MessageBox.Show(this,inputError,"Capture input",MessageBoxButton.OK,MessageBoxImage.Warning);return;}

            string? cameraDevice=EnableCamera.IsChecked==true?CameraDevice.Text.Trim():null;
            CameraEffect background=cameraDevice==null?CameraEffect.None:SelectedCameraEffect();
            var route = new RouteConfig(mode,adapter,phone,fingerprint,token,relayTest);
            bool usePhoneAI=!nativeFull&&RemoteCameraEffects.UsePhone(mode,targets.Count>0,ExperimentalCameraOffload.IsChecked==true);
            if(cameraDevice!=null)
            {
                string? cameraError=null;
                if(cameraDevice.Length==0||cameraDevice.Length>256||cameraDevice.Any(char.IsControl))
                    cameraError="Select a valid camera device in Audio & camera.";
                else if(background!=CameraEffect.None)
                {
                    try {await Task.Run(()=>{if(usePhoneAI)CameraEffects.VerifiedModel(CameraEffects.ModelPath);else {using var model=new CameraEffects(CameraEffects.ModelPath);}});}
                    catch {cameraError="Install or reimport the verified PP-HumanSeg model in Audio & camera.";}
                }
                if(cameraError==null&&nativeFull&&!phoneCamera)
                {
                    try{var names=await Task.Run(()=>{using var module=new NativeEngineModule(nativeEngine!);return module.NativeCameraNames();});if(names.Count(n=>n==cameraDevice)!=1)cameraError="Select a unique exact Media Foundation camera name; use Detect cameras.";}
                    catch{cameraError="Native camera enumeration failed.";}
                }
                if(cameraError==null&&!nativeFull)
                {
                    try
                    {
                        using var cameraTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                        var probe=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-nostdin","-loglevel","error"}.Concat(CaptureInputOptions.Queue(resolvedInputQueue,background==CameraEffect.None?128:8)).Concat(new[]{"-f","dshow","-i","video="+cameraDevice,"-frames:v","1","-an","-f","null","-"}),cameraTimeout.Token);
                        if(probe.Code!=0)cameraError="Could not open selected camera. Check Windows permissions and close apps using the camera.";
                    }
                    catch {cameraError="Camera test failed or timed out.";}
                }
                if(cameraError==null&&background!=CameraEffect.None&&usePhoneAI)
                {
                    SessionStatus.Text="Preparing Android camera AI…";
                    try
                    {
                        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
                        pendingPhoneEffects=await RemoteCameraEffects.OpenAsync(route,background,(int)CameraBlurStrength.Value,timeout.Token);
                    }
                    catch {cameraError="Android camera AI unavailable. Update both apps, verify pairing and the installed model. No automatic PC AI fallback." ;}
                }
                if(cameraError!=null)
                {
                    if(MessageBox.Show(this,cameraError+" Continue this session without a camera?","Optional camera",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
                    cameraDevice=null;background=CameraEffect.None;
                    Log("Continuing without camera by user choice.");
                }
            }
            Log(cameraDevice==null?"Camera input disabled for this session.":phoneCamera?"Camera input enabled: paired Android camera (no virtual webcam).":nativeFull?"Camera input enabled: Media Foundation; actual frame readiness will be reported during capture.":"Camera input enabled: DirectShow; input probe passed.");
            if(!nativeV4&&(EnableBreak.IsChecked==true||EnableEnding.IsChecked==true||cameraDevice!=null))
            {
                using var sceneTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var filters=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-filters"},sceneTimeout.Token);
                if(filters.Code!=0||!System.Text.RegularExpressions.Regex.IsMatch(filters.Output,@"\bzmq\s+V->V"))
                    throw new ArgumentException("Live scene switching needs an FFmpeg build with the zmq video filter. Use a compatible full build or disable optional scenes.");
            }
            if(UseCustomLayout.IsChecked==true)
            {
                bool horizontal=record!=null||targets.Any(t=>!t.Vertical),vertical=targets.Any(t=>t.Vertical);
                SessionStatus.Text="Validating and preparing layout media…";
                preparedLayouts=LayoutMedia.Stage(layouts,horizontal,vertical,bakeText:!nativeFull);
                if(nativeV4)foreach(var group in rateGroups)
                    foreach(var gif in preparedLayouts.Layouts.For(group.Vertical).Layers.Where(l=>l.Visible&&l.Source==LayoutSource.Gif))
                        using(NativeSceneMedia.DecodeGif(gif.Path!)){}
                if(cameraDevice==null&&(horizontal&&layouts.Horizontal.Layers.Any(l=>l.Source==LayoutSource.Camera&&l.Visible)||vertical&&layouts.Vertical.Layers.Any(l=>l.Source==LayoutSource.Camera&&l.Visible)))
                    Log("Layout camera layer omitted: optional camera is not enabled or available.");
            }
            pendingBreakImage=PrepareBreakImage();pendingEndingImage=PrepareEndingImage();
            if(nativeV4&&CustomScenesEnabled.IsChecked==true&&customScenes.Count>0)
                preparedCustom=PreparedCustomScenes.Prepare(customScenes,rateGroups.Any(g=>!g.Vertical),rateGroups.Any(g=>g.Vertical),outputHeight);
            transitionCue=PrepareTransitionCue(nativeFull);
            SceneLiveValues? liveValues=null;
            BrowserSceneSource[] browserSources=Array.Empty<BrowserSceneSource>();
            if(nativeV4)
            {
                var activeLayouts=new List<SceneLayout>();
                bool h=rateGroups.Any(g=>!g.Vertical),v=rateGroups.Any(g=>g.Vertical);
                void Add(SceneLayouts layout){if(h)activeLayouts.Add(layout.Horizontal);if(v)activeLayouts.Add(layout.Vertical);}
                if(preparedLayouts!=null)Add(preparedLayouts.Layouts);
                if(preparedCustom!=null)foreach(var custom in preparedCustom.Scenes)Add(custom.Layouts);
                var bindingKeys=activeLayouts.SelectMany(l=>l.Layers).Where(l=>l.Visible).SelectMany(l=>l.Text!=null?SceneLiveValues.Keys(l.Text.Template):l.ImageBinding!=null?new[]{l.ImageBinding.Key}:Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
                if(bindingKeys.Length>0)liveValues=new SceneLiveValues(bindingKeys);
                browserSources=BrowserSceneSource.Collect(activeLayouts);
            }
            // The tracker owns only its supported keys; external data and manual overrides remain independent.
            if(trackerState.Installed&&liveValues!=null&&liveValues.AllowedKeys.Any(k=>ValorantTrackerStats.Keys.Contains(k,StringComparer.Ordinal)))
            {
                if(trackerState.ProviderPath!=null)trackerDataFile=new SceneDataFile(trackerState.ProviderPath,liveValues,true);
                else liveValues.ApplyJson(trackerState.Current.Snapshot(),true);
            }
            if(EnableLiveData.IsChecked==true)
            {
                if(liveValues==null||liveDataPath==null)throw new ArgumentException("External live data requires native streaming with visible text or image bindings and an explicitly selected JSON file.");
                liveDataFile=new SceneDataFile(liveDataPath,liveValues);
            }

            if(browserSources.Length>0)
            {
                if(!BrowserSourceInstalled)throw new ArgumentException("Install Browser Source in Settings → Extensions or hide browser layers.");
                if(MessageBox.Show(this,$"Load {browserSources.Length} configured browser overlay(s) in an isolated, muted browser session (automatic compatibility mode)? These sites can receive network requests and their visible content will be broadcast. Only use trusted overlay URLs.","Browser sources",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)throw new ArgumentException("Browser source loading canceled. Hide browser layers to stream without them.");
                browserFrames=new BrowserSceneFrames(browserSources,Log,BrowserRendererMode);
            }
            if(!nativeFull&&(mic.Length>0||audio.Length>0||appAudio))
            {
                using var micTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var filters=await ProbeEngine(EnginePath(),new[]{"-hide_banner","-filters"},micTimeout.Token);
                if(filters.Code!=0||!System.Text.RegularExpressions.Regex.IsMatch(filters.Output,@"\bazmq\s+A->A"))throw new ArgumentException("Live audio gain and microphone mute require an FFmpeg build with the azmq audio filter. Choose a compatible full build.");
            }
            var capture = new CaptureConfig(nativeFull?"":EnginePath(),nativeFull?"native_h264":ActualEncoder(),bitrate,fps,audio,record,pendingBreakImage,cameraDevice,background,(int)CameraBlurStrength.Value,pendingPhoneEffects,display,Layouts:preparedLayouts?.Layouts,ApprovedApps:approvedApps,MicrophoneDevice:mic.Length==0?null:mic,MicrophoneStartsMuted:usePtt||StartMicMuted.IsChecked==true,InputQueueSupported:resolvedInputQueue,PushToTalkKey:usePtt?pushToTalkKey:0,SelectedAppAudioEnabled:appAudio,EndingImage:pendingEndingImage,InitialGameGain:mixerState.Installed?mixerState.GameGainDb:0,InitialMicGain:mixerState.Installed?mixerState.MicGainDb:0,OutputHeight:outputHeight,VideoPipeline:pipeline,GpuAppCapture:gpuApp,ExperimentalGpu:experimental,AppSourceLimit:sourceLimit,GamePriority:gamePriority,BorderlessCapture:borderless,PhoneRawEncoding:false,NativeEngine:nativeEngine,NativeGpuAudio:gpuAudio,NativeAudioBackend:audioBackend,NativeAudioAdapter:audioAdapter,NativeGameEndpoint:nativeGame,NativeMicEndpoint:nativeMic,NativeRtmp:(nativeFull||EnableNativeRtmp.IsChecked==true)&&mode!=RouteMode.AndroidFanout,NativeFull:nativeFull,NativeAutoRate:nativeAutoAdapt,NativeAsync:nativeAsync,Enhancement:enhancement,CustomScenes:preparedCustom?.Scenes,TransitionCue:transitionCue,LiveValues:liveValues,BrowserFrames:browserFrames,PhoneCameraRoute:phoneCamera&&cameraDevice!=null?route:null,CameraOrientation:nativeFull&&!phoneCamera&&cameraDevice!=null?new LiveCameraOrientation():null);
            bool autoAdapt=!nativeFull&&!targets.Any(t=>t.BitrateOverride.HasValue)&&mic.Length==0&&audio.Length==0&&!appAudio&&managedSelected.Length==0&&AdaptiveRestartEnabled.IsChecked==true&&mode==RouteMode.AndroidFanout&&targets.Count>0&&record==null&&cameraDevice==null&&capture.BreakImage==null&&capture.EndingImage==null;
            if(AdaptiveRestartEnabled.IsChecked==true&&!autoAdapt&&!nativeAutoAdapt)Log("Adaptive restarts unavailable for this configuration; recovery remains active and bitrate suggestions are advisory.");
            capture=capture with {QualityCeilingKbps=bitrate};
            captureProbeBusy=false;
            Config.IsEnabled=false; StartButton.IsEnabled=false; StopButton.IsEnabled=true; Events.Clear();
            SessionStatus.Text="Session starting / waiting for media";
            var active = new StreamingSession(capture,route,targets,Log);
            session=active;
            StartPowerMonitor();
            ShowWorkflowMonitor();
            RefreshEnhancement();
            if(nativeFull)Log($"Video pipeline: native WGC texture → hardware H.264 + native AAC → FLV · {outputHeight}p · {fps} fps.");
            else Log($"Video pipeline: {(gpuApp?"Windows Graphics Capture + GPU resize / ":"")}{GpuVideoPipeline.Label(pipeline)} · {outputHeight}p · {fps} fps · {ActualEncoder()}.");
            if(experimental)Log("Experimental GPU-first: NVENC P2 / low latency / no lookahead, "+(hasScenes?"compatible scene compositor":"shared resize per orientation")+". "+(approvedApps!=null?$"Selected-app source {ExperimentalCapture.AppSourceFps(fps,sourceLimit,gpuApp)} fps; CPU transfer remains. ":"")+(gamePriority?"Capture priority below normal requested.":"Capture priority unchanged."));
            pendingPhoneEffects=null; // Ownership transferred to the session.
            breakActive=false; cameraActive=false;endingActive=false;customActive=-1; RenderSceneControls();
            RegisterSessionHotkey();
            if(relayTest)CloseAllChatRooms();
            StartPhoneControls(route,targets.Count>0);
            if(!relayTest)StartIngestHealth(targets);
            StartManagedYouTube(managedSelected,active);
            if(relayTest)Log("LOCAL RELAY STRESS TEST: no internet publishing. "+(record==null?"Recording off.":"Local recording enabled."));
            RefreshLivePreview();
            if(mode != RouteMode.Default && targets.Count>0) StartTelemetry(game,adapter);
            while(true)
            {
                var started=Environment.TickCount64;
                int next=0;
                while(!captureStopRequested&&!active.Completion.IsCompleted)
                {
                    if(await Task.WhenAny(active.Completion,Task.Delay(500))==active.Completion)break;
                    if(!autoAdapt||bitrateRestarting||Environment.TickCount64-started<60000||!active.AdaptiveChangeReady)continue;
                    int candidate=active.RecommendedKbps;
                    if(candidate==capture.Bitrate||candidate<500||candidate>bitrate)continue;
                    next=candidate;active.Stop(StopInitiator.Recovery,StopReason.AdaptiveRestart);break;
                }
                await active.Completion;
                var request=pendingBitrate;pendingBitrate=null;
                if(request!=null)next=request.Index<0?request.Kbps:capture.Bitrate;
                if(nativeFull||next==0||captureStopRequested||closingAfterStop)break;
                if((mode!=RouteMode.Default&&targets.Count>0&&(game==null||adapter==null||!GameProtection.IsSampleDefaultRoute(game)||!GameProtection.Read(adapter).Up))||display!=null&&!DisplayCapture.Enumerate().Contains(display)||GpuVideoPipeline.Desktop(pipeline)&&DisplayCapture.Enumerate().Count!=1)
                {Log("Bitrate restart canceled: route or display changed. No fallback.");break;}
                if(request!=null)
                {
                    if(request.Index<0)targets=targets.Select(t=>t with {BitrateOverride=null}).ToList();
                    else targets=targets.Select((t,i)=>i==request.Index?t with {BitrateOverride=request.Kbps}:t).ToList();
                }
                if(relayTest)
                    targets=BitrateGroups.Plan(targets.Select(t=>new BitrateFeed(t.Vertical,t.EffectiveKbps(next)))).Select(feed=>Target.LocalTest(feed,next)).ToList();
                capture=capture with {Bitrate=next,QualityCeilingKbps=Math.Max(bitrate,next)};
                if(request!=null)
                {
                    autoAdapt=false; // Explicit operator choice wins for the rest of this session.
                    capture=capture with {InitialGameGain=request.Game,InitialMicGain=request.Mic,MicrophoneStartsMuted=request.Muted,InitialPttArmed=request.PttArmed,InitialBreak=request.Break,InitialCamera=request.Camera,InitialEnding=request.Ending};
                }
                if(request!=null)
                {
                    var nextGroups=BitrateGroups.Plan(targets.Select(t=>new BitrateFeed(t.Vertical,t.EffectiveKbps(next))));
                    SessionStatus.Text="Testing new encoder groups…";
                    var probeError=experimental&&!hasScenes?await VerifyExperimentalPipeline(pipeline,nextGroups,fps,outputHeight,probeWidth,probeHeight):await VerifyOutputFormats(nextGroups.Any(g=>!g.Vertical),nextGroups.Any(g=>g.Vertical),fps,next,outputHeight,nextGroups,experimental);
                    if(captureStopRequested||closingAfterStop)break;
                    if(probeError!=null){Log("Bitrate change failed preflight; session stopped. "+probeError);break;}
                    if((mode!=RouteMode.Default&&targets.Count>0&&(game==null||adapter==null||!GameProtection.IsSampleDefaultRoute(game)||!GameProtection.Read(adapter).Up))||display!=null&&!DisplayCapture.Enumerate().Contains(display)||GpuVideoPipeline.Desktop(pipeline)&&DisplayCapture.Enumerate().Count!=1)
                    {Log("Bitrate restart canceled after preflight: route or display changed. No fallback.");break;}
                }
                active=new StreamingSession(capture,route,targets,Log);session=active;
                bitrateRestarting=false;RegisterSessionHotkey();
                Log($"Capture restarted at {active.BitrateSummary}; reconnecting the same destinations.");
                SessionStatus.Text="Capture reconnecting";
                RefreshLivePreview();RenderSceneControls();
            }
        }
        catch (ArgumentException ex) { MessageBox.Show(this,ex.Message,"Check configuration",MessageBoxButton.OK,MessageBoxImage.Warning); }
        catch { Log("Could not start session. Check settings and FFmpeg installation."); }
        finally { StopPowerMonitor(); await FinishManagedYouTube(captureStopRequested); StopIngestHealth(); StopPhoneControls(); pendingPhoneEffects?.Dispose(); preparedLayouts?.Dispose();liveDataFile?.Dispose();trackerDataFile?.Dispose();if(browserFrames!=null)await browserFrames.DisposeAsync();preparedCustom?.Dispose();transitionCue?.Dispose(); if(pendingBreakImage!=null)try{File.Delete(pendingBreakImage);}catch{} if(pendingEndingImage!=null)try{File.Delete(pendingEndingImage);}catch{} pendingBitrate=null;bitrateRestarting=false;captureProbeBusy=false; ReleaseSessionHotkey(); telemetry.Stop(); monitoredGame=null; monitoredStream=null; NetworkHealth.Text="Network telemetry: idle"; session=null; monitorEnded=Environment.TickCount64; breakActive=false; cameraActive=false;endingActive=false;customActive=-1; RefreshLivePreview(); RenderSceneControls(); Config.IsEnabled=true; StartButton.IsEnabled=youtubeOperation==null; StopButton.IsEnabled=false; SessionStatus.Text="Idle"; }
    }
    private void OpenDeveloperProfile(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/Anshul-sys32") { UseShellExecute = true }); }
        catch { MessageBox.Show(this, "https://github.com/Anshul-sys32", "Developer GitHub profile"); }
    }
    private void OpenSupportPage(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://support.anshulchauhan405405.workers.dev/") { UseShellExecute = true }); }
        catch { MessageBox.Show(this, "https://support.anshulchauhan405405.workers.dev/", "Support the developer"); }
    }
    private void StopClick(object sender, RoutedEventArgs e) { SessionStatus.Text="Stopping…"; RequestCaptureStop(StopInitiator.User,StopReason.StopButton); }
}

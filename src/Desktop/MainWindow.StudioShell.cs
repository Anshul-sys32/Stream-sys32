using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using StreamSys32.Studio;
using Canvas=System.Windows.Controls.Canvas;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool studioRightHidden,studioSafe,studioShorts,studioChatEnabled;
    private readonly HashSet<string> studioLocked=new(StringComparer.Ordinal);
    private readonly SceneLayouts studioDefaultLayouts=SceneLayouts.Default();
    private string? studioAddKind;
    private string StudioLockKey(LayoutLayer layer)=>((StudioSceneChoices.SelectedItem as StudioSceneChoice)?.Id??"main")+"|"+(studioVertical?"v":"h")+"|"+layer.Source+"|"+layer.Name;
    private bool StudioLayerLocked(LayoutLayer layer)=>studioLocked.Contains(StudioLockKey(layer));
    private readonly HashSet<string> studioChatIds=new(StringComparer.Ordinal);
    private LayoutLayer? studioInspected;
    private void StudioShellKeyDown(object sender,KeyEventArgs e)
    {
        if(!shortcutCapture&&!capturingPushToTalkBinding&&Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.OemComma){
            OpenStudioSettings();e.Handled=true;
        }
    }
    private static Visibility StudioVisible(bool visible)=>visible?Visibility.Visible:Visibility.Collapsed;
    private bool idleLogOpen;
    private void RefreshStudioShell(bool home,bool workspace)
    {
        if(StudioReview==null)return;
        bool available=Config.IsEnabled&&session==null;
        bool live=monitoring&&!idleLogOpen;
        StudioSetupTools.Visibility=StudioReview.Visibility=StudioSetupSummary.Visibility=StudioVisible(home);
        StudioSetupTools.IsEnabled=StudioReview.IsEnabled=StudioSceneMenu.IsEnabled=available;
        StudioSceneMenu.Visibility=StudioSafeMenu.Visibility=StudioShortsMenu.Visibility=StudioVisible(home);
        StudioDockMenu.Visibility=StudioViewSeparator.Visibility=StudioVisible(workspace);
        StudioProfilesMenu.Visibility=StudioRecordMenu.Visibility=StudioFileSeparator.Visibility=StudioVisible(!monitoring);
        StudioProfilesMenu.IsEnabled=StudioRecordMenu.IsEnabled=available;
        StudioLiveTools.Visibility=StudioVisible(live&&workspace);
        StudioIdleStatus.Visibility=StudioVisible(!live);
        StudioMonitorStatus.Visibility=StudioVisible(live);
        StudioSettingsButton.IsEnabled=!idleLogOpen&&(live||available);
        StudioLogMenu.IsEnabled=(live||available)&&!idleLogOpen&&(!live||WorkflowMonitor.SelectedIndex!=3);
        StudioPageHeader.Visibility=StudioVisible(!workspace);
        StudioPageTitle.Text=((monitoring?WorkflowMonitor.SelectedItem:Config.SelectedItem) as TabItem)?.Header?.ToString()??"Studio";
        StudioReturn.Content=live&&session!=null?"Live studio":"Studio";
        StudioReturn.IsEnabled=live||available;
        StudioPageHost.MaxWidth=workspace?double.PositiveInfinity:1100;
        StudioPageHost.Margin=workspace?new Thickness(0):new Thickness(12,8,12,4);
        StudioDockMenu.IsChecked=!studioRightHidden;
        StudioSafeMenu.IsChecked=studioSafe;
        StudioShortsMenu.IsChecked=studioShorts;
        FitStudioDocks();RefreshStudioTelemetry(session);
    }
    private double studioRightSize=300,studioLiveRightSize=300;
    private void SetStudioRightHidden(bool hidden)
    {
        if(hidden==studioRightHidden)return;
        if(hidden){
            studioRightSize=StudioRightWidth.Width.Value;
            studioLiveRightSize=StudioLiveRightWidth.Width.Value;
        }
        studioRightHidden=hidden;
        StudioDockMenu.IsChecked=!hidden;
        StudioInspectorDock.Visibility=StudioLiveRightDock.Visibility=
            StudioRightSplitter.Visibility=StudioLiveRightSplitter.Visibility=StudioVisible(!hidden);
        StudioRightWidth.MinWidth=StudioLiveRightWidth.MinWidth=hidden?0:220;
        StudioRightWidth.Width=new GridLength(hidden?0:studioRightSize);
        StudioLiveRightWidth.Width=new GridLength(hidden?0:studioLiveRightSize);
        StudioRightGap.Width=StudioLiveRightGap.Width=new GridLength(hidden?0:7);
        FitStudioDocks();
    }
    private void FitStudioDocks()
    {
        if(StudioLeftWidth==null||StudioLiveLeftWidth==null)return;
        double width=ActualWidth>0?ActualWidth:Width;
        double maxSide=Math.Max(220,(width-340)/2);
        foreach(var col in new[]{StudioLeftWidth,StudioLiveLeftWidth,StudioRightWidth,StudioLiveRightWidth}){
            col.MaxWidth=maxSide;
            if(col.Width.IsAbsolute&&col.Width.Value>maxSide)col.Width=new GridLength(maxSide);
        }
    }
    private void OpenStudioSettings()
    {
        if(!StudioSettingsButton.IsEnabled)return;
        if(monitoring){WorkflowMonitor.SelectedItem=LiveSettingsPage;return;}
        OpenStudioCard(5);
    }
    // A shortcut to a parent should unwind to it instead of adding another copy to Back.
    private void OpenStudioCard(int page)
    {
        if(!Config.IsEnabled||session!=null||monitoring||Config.SelectedIndex==page)return;
        if(workflowParents.Contains(page)){
            while(workflowParents.Pop()!=page){}
            Config.SelectedIndex=page;
        }else NavigateCard(page);
    }
    private void ReturnStudio()
    {
        if(monitoring&&session!=null){WorkflowMonitor.SelectedIndex=0;return;}
        if(!Config.IsEnabled||session!=null)return;
        RestoreLiveSettingsDetail();
        monitoring=idleLogOpen=false;
        WorkflowMonitor.Visibility=Visibility.Collapsed;Config.Visibility=Visibility.Visible;
        workflowParents.Clear();
        Config.SelectedItem=StudioHomePage;RefreshWorkflow();
    }
    private void OpenStudioLog()
    {
        if(!StudioLogMenu.IsEnabled)return;
        if(!monitoring){
            idleLogOpen=monitoring=true;
            Config.Visibility=Visibility.Collapsed;WorkflowMonitor.Visibility=Visibility.Visible;
        }
        WorkflowMonitor.SelectedIndex=3;
    }
    private void ShowStudioChat(bool show)
    {
        bool allowed=session?.IsRelayTest!=true;
        show&=allowed;
        StudioChatTab.Visibility=StudioVisible(allowed);
        StudioChatTab.IsChecked=show;StudioDestinationsTab.IsChecked=!show;
        StudioChatDock.Visibility=StudioVisible(show);
        LiveDestinationCard.Visibility=StudioVisible(!show);
        if(show)RefreshStudioChat();
    }
    private void StudioShellCommand(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement item||item.Tag is not string command)return;
        switch(command){
            case "exit":Close();return;
            case "settings":OpenStudioSettings();return;
            case "home":ReturnStudio();return;
            case "logs":OpenStudioLog();return;
            case "help":ShowFirstStreamGuide(sender,e);return;
            case "about":
                if(monitoring&&!idleLogOpen)NavigateLiveDetail(AboutSettingsPage);
                else if(idleLogOpen){WorkflowBackClick(sender,e);OpenStudioCard(Config.Items.IndexOf(AboutSettingsPage));}
                else OpenStudioCard(Config.Items.IndexOf(AboutSettingsPage));
                return;
            case "profiles":OpenStudioCard(10);return;
            case "record":OpenStudioCard(9);return;
            case "dock":SetStudioRightHidden(!studioRightHidden);return;
            case "safe":studioSafe=StudioSafeMenu.IsChecked;RenderStudioLayout();return;
            case "shorts":studioShorts=StudioShortsMenu.IsChecked;RenderStudioLayout();return;
            case "chatdock":ShowStudioChat(true);return;
            case "destdock":ShowStudioChat(false);return;
            case "chatconnect":ConnectStudioChat();return;
        }
        if(monitoring||!SceneEditIdle)return;
        switch(command){
            case "layout":StudioEditScene(sender,e);return;
            case "library":OpenCustomSceneLibrary(sender,e);return;
            case "up":case "down":case "lock":case "apply":case "center":case "fit":case "reset":
                if(studioInspected is {} selected)StudioChangeLayer(selected,command);
                return;
        }
        int page=command switch{"setup"=>0,"display"=>1,"audio"=>33,"destinations"=>2,"scenes"=>3,"review"=>4,_=>-1};
        if(page<0)return;
        workflowParents.Clear();routeBack=NetworkMode.SelectedIndex==2?0:13;
        if(page==33)LoadPlaybackOutputs();
        if(page==3)RefreshThumbnailTargets();
        Config.SelectedIndex=page;
    }
    private void RefreshStudioTelemetry(StreamingSession? active)
    {
        if(StudioTelemetryFPS==null)return;
        StudioTelemetryFPS.Text=(active?.StudioMeasuredFps??"—")+" fps";
        StudioTelemetrySkipped.Text="Skipped frames: "+(active?.StudioSkippedFrames??"—");
        StudioTelemetryGPU.Text="Encoder: "+(active?.StudioGpuStatus??"—");
        StudioTelemetryRelay.Text=active==null?"Relay: idle":active.StudioRelayStatus;
        if(active==null){StudioMixerReadout.Text="Audio idle";return;}
        string mic=!active.CanToggleMicrophone?"Mic unavailable":active.PushToTalkEnabled?"Push to talk":active.MicrophoneMuted?"Mic muted":"Mic live";
        StudioMixerReadout.Text=(active.AppCaptureEnabled?active.AppAudioStatus:"System audio")+" · "+mic+
            (mixerState.Installed?$" · gain {active.GameGainDb:+0;-0;0}/{active.MicGainDb:+0;-0;0} dB":"");
    }
    private void ConnectStudioChat()
    {
        if(session?.IsRelayTest==true){StudioChatStatus.Text="Local relay test: platform chat disabled.";return;}
        var choices=AvailableChatAccounts().Where(c=>c.Platform is "YouTube" or "Kick").ToArray();
        foreach(var choice in choices){OpenRoom(choice);studioChatIds.Add(choice.Id);}
        studioChatEnabled=choices.Length>0;
        StudioChatStatus.Text=studioChatEnabled?"Authorized rooms: "+choices.Length:"No matched authorized YouTube / Kick room. Configure destinations first.";
        RefreshStudioChat();
    }
    private void RefreshStudioChat()
    {
        if(StudioChatLines==null||!studioChatEnabled||StudioChatDock.Visibility!=Visibility.Visible)return;
        var rooms=chatRooms.Values.Where(r=>studioChatIds.Contains(r.Id)).ToArray();
        var lines=rooms.SelectMany(r=>r.Lines.TakeLast(30).Select(l=>r.Platform+" · "+l)).ToArray();
        if(StudioChatLines.ItemsSource is not string[] previous||!previous.SequenceEqual(lines)){
            StudioChatLines.ItemsSource=lines;if(lines.Length>0)StudioChatLines.ScrollIntoView(lines[^1]);
        }
        StudioChatStatus.Text=rooms.Length==0?"No active authorized rooms.":string.Join(" · ",rooms.Select(r=>r.Platform+": "+r.Status));
    }
    private FrameworkElement StudioSourceRow(TextBlock label,LayoutLayer layer)
    {
        var row=new DockPanel();
        bool locked=StudioLayerLocked(layer);
        void Add(string action,string command,Geometry icon,bool enabled=true)
        {
            string title=action+" "+layer.Name;
            var button=new Button{Style=(Style)FindResource("StudioGlyph"),ToolTip=title,IsEnabled=enabled};
            StudioIcon.SetData(button,icon);
            System.Windows.Automation.AutomationProperties.SetName(button,title);
            button.Click+=(_,e)=>{StudioSelectLayer(layer);StudioChangeLayer(layer,command);e.Handled=true;};
            DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
        }
        Add(locked?"Unlock":"Lock","lock",locked?StudioIcon.Locked:StudioIcon.Unlocked);
        Add(layer.Visible?"Hide":"Show","eye",layer.Visible?StudioIcon.Eye:StudioIcon.EyeOff,!locked);
        label.VerticalAlignment=VerticalAlignment.Center;
        label.Opacity=layer.Visible?1:.65;
        row.Children.Add(label);
        return row;
    }
    private void ClearStudioSelection(object sender,RoutedEventArgs e)=>StudioSelectLayer(null);
    private void LoadStudioInspector(LayoutLayer? layer)
    {
        if(StudioEditX==null)return;
        studioInspected=layer;
        bool locked=layer!=null&&StudioLayerLocked(layer);
        StudioOverview.Visibility=StudioVisible(layer==null);
        StudioInspector.Visibility=StudioVisible(layer!=null);
        StudioOrderTools.Visibility=StudioProperties.Visibility=StudioVisible(layer!=null&&!locked);
        StudioUnlock.Visibility=StudioVisible(locked);
        StudioRadiusField.Visibility=StudioVisible(layer?.Source==LayoutSource.Camera);
        StudioEditStatus.Text=locked?"This source is locked.":"";
        if(layer==null||locked)return;
        var layers=studioStageLayout?.Layers.ToList();
        int index=layers?.FindIndex(item=>ReferenceEquals(item,layer))??-1;
        StudioMoveUp.IsEnabled=layers!=null&&index>=0&&index+1<layers.Count&&!StudioLayerLocked(layers[index+1]);
        StudioMoveDown.IsEnabled=layers!=null&&index>0&&!StudioLayerLocked(layers[index-1]);
        static void SetField(TextBox field,int value)=>field.Text=value.ToString(CultureInfo.InvariantCulture);
        SetField(StudioEditX,layer.X);SetField(StudioEditY,layer.Y);
        SetField(StudioEditWidth,layer.Width);SetField(StudioEditHeight,layer.Height);
        SetField(StudioEditRadius,layer.CameraRoundness);
        SetField(StudioCropLeft,layer.Crop.Left);SetField(StudioCropRight,layer.Crop.Right);
        SetField(StudioCropTop,layer.Crop.Top);SetField(StudioCropBottom,layer.Crop.Bottom);
    }
    private void StudioInspectorSectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(StudioTransformFields==null||StudioCropFields==null)return;
        bool crop=StudioInspectorSection.SelectedIndex==1;
        StudioTransformFields.Visibility=crop?Visibility.Collapsed:Visibility.Visible;
        StudioCropFields.Visibility=crop?Visibility.Visible:Visibility.Collapsed;
    }
    private void StudioAddSourceMenu(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle||sender is not Button button)return;
        var menu=new ContextMenu();
        void Add(string title,Action action){var item=new MenuItem{Header=title};item.Click+=(_,_)=>action();menu.Items.Add(item);}
        if((StudioSceneChoices.SelectedItem as StudioSceneChoice)?.Id==null){
            Add("Display or app…",()=>StudioShellCommand(StudioDisplay,new RoutedEventArgs()));
            Add("Camera…",()=>StudioShellCommand(StudioDevices,new RoutedEventArgs()));
            menu.Items.Add(new Separator());
        }
        void Media(string title,string kind)=>Add(title,()=>{studioAddKind=kind;try{StudioEditScene(button,new RoutedEventArgs());}finally{studioAddKind=null;}});
        Media("Image or GIF…","media");Media("Text…","text");Media("Dynamic image…","dynamic");
        if(BrowserSourceInstalled){Media("Browser source…","browser");if(ValorantWidget!=null)Media("Tracker.gg overlay","tracker");}
        Media("Valorant stats layer","stats");
        menu.PlacementTarget=button;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;
    }
    private void DrawStudioGuides(SceneLayout layout)
    {
        void Guide(double x,double y,double w,double h,Brush color){
            var r=new Rectangle{Width=w,Height=h,Stroke=color,StrokeThickness=4,StrokeDashArray=new DoubleCollection{6,4},IsHitTestVisible=false};
            Canvas.SetLeft(r,x);Canvas.SetTop(r,y);StudioLayoutCanvas.Children.Add(r);
        }
        if(studioSafe)Guide(layout.Width*.05,layout.Height*.05,layout.Width*.9,layout.Height*.9,Brushes.Gold);
        if(studioShorts&&!layout.Vertical){double w=layout.Height*9d/16;Guide((layout.Width-w)/2,0,w,layout.Height,Brushes.Cyan);}
    }
}

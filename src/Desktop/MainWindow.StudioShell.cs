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
    private void RefreshStudioShell(bool home,bool workspace)
    {
        if(StudioPageHeader==null)return;
        StudioPageHeader.Visibility=workspace?Visibility.Collapsed:Visibility.Visible;
        StudioPageTitle.Text=((monitoring?WorkflowMonitor.SelectedItem:Config.SelectedItem) as TabItem)?.Header?.ToString()?.ToUpperInvariant()??"STUDIO";
        StudioSettingsSections.Visibility=monitoring?Visibility.Collapsed:Visibility.Visible;
        StudioSettingsSections.IsEnabled=Config.IsEnabled&&session==null;
        StudioAllSettings.IsEnabled=monitoring||Config.IsEnabled&&session==null;
        int page=Config.SelectedIndex;
        int step=monitoring?4:home?2:page is 1 or 13 or 30 or 32 or 0?1:page is 8 or 14 or 22 or 33 or 34?3:page is 2 or 4 or 6 or 7 or 9 or 17 or 41 or 42?4:2;
        var steps=new[]{StudioStepCapture,StudioStepScenes,StudioStepAudio,StudioStepBroadcast};
        for(int i=0;i<steps.Length;i++){steps[i].SetResourceReference(Control.BorderBrushProperty,i+1==step?"AccentBrush":"BorderBrush");}
        FitStudioDocks();RefreshStudioTelemetry(session);
    }
    private void FitStudioDocks()
    {
        if(StudioLeftWidth==null||StudioLiveLeftWidth==null)return;
        double width=ActualWidth>0?ActualWidth:Width;
        // At compact logical sizes preserve a useful center stage; at larger
        // sizes honor user splitter widths instead of resetting on every tick.
        double maxSide=Math.Max(165,(width-300)/2-20);
        foreach(var col in new[]{StudioLeftWidth,StudioLiveLeftWidth}){col.MaxWidth=maxSide;if(col.Width.IsAbsolute&&col.Width.Value>maxSide)col.Width=new GridLength(maxSide);}
        foreach(var col in new[]{StudioRightWidth,StudioLiveRightWidth}){col.MaxWidth=maxSide;if(!studioRightHidden&&col.Width.IsAbsolute&&col.Width.Value>maxSide)col.Width=new GridLength(maxSide);}
    }
    private void OpenStudioSettings()
    {
        if(!monitoring&&(!Config.IsEnabled||session!=null))return;
        OpenSettings(this,new RoutedEventArgs());
        RefreshWorkflow();
    }
    private void ReturnStudio()
    {
        if(monitoring&&session!=null){WorkflowMonitor.SelectedIndex=0;RefreshWorkflow();return;}
        NavigateStudio("home",this,new RoutedEventArgs());
    }
    private void StudioShellCommand(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement item||item.Tag is not string command)return;
        bool idle=SceneEditIdle;
        switch(command){
            case "exit":Close();return;
            case "settings":OpenStudioSettings();return;
            case "settingsroot":
                if(monitoring){WorkflowMonitor.SelectedItem=LiveSettingsPage;RefreshWorkflow();}
                else if(idle){workflowParents.Clear();Config.SelectedIndex=5;RefreshWorkflow();}return;
            case "close":case "home":ReturnStudio();return;
            case "logs":NavigateStudio("logs",sender,e);return;
            case "help":NavigateStudio("help",sender,e);return;
            case "profiles":if(idle)NavigateStudio("profiles",sender,e);return;
            case "dock":
                studioRightHidden=!studioRightHidden;
                StudioInspectorDock.Visibility=StudioLiveRightDock.Visibility=studioRightHidden?Visibility.Collapsed:Visibility.Visible;
                StudioRightWidth.Width=StudioLiveRightWidth.Width=new GridLength(studioRightHidden?0:300);
                StudioRightGap.Width=StudioLiveRightGap.Width=new GridLength(studioRightHidden?0:5);FitStudioDocks();return;
            case "safe":studioSafe=!studioSafe;RenderStudioLayout();return;
            case "shorts":studioShorts=!studioShorts;RenderStudioLayout();return;
            case "mode":
                // Do not mislabel a layout guide as a second live compositor.
                if(session!=null){WorkflowMonitor.SelectedIndex=0;RefreshWorkflow();if(!desktopPreview)TogglePreview(sender,e);}
                else ReturnStudio();return;
            case "qr":if(idle)ShowPairingQr(sender,e);return;
            case "layout":if(idle)StudioEditScene(sender,e);return;
            case "addscene":if(idle)StudioAddScene(sender,e);return;
            case "library":if(idle)OpenCustomSceneLibrary(sender,e);return;
            case "eye":if(idle&&studioInspected is {} layer)StudioChangeLayer(layer,"eye");return;
            case "apply":case "center":case "fit":case "reset":if(idle&&studioInspected is {} selected)StudioChangeLayer(selected,command);return;
            case "chatdock":StudioChatDock.Visibility=Visibility.Visible;LiveDestinationCard.Visibility=Visibility.Collapsed;RefreshStudioChat();return;
            case "destdock":StudioChatDock.Visibility=Visibility.Collapsed;LiveDestinationCard.Visibility=Visibility.Visible;return;
            case "chatconnect":ConnectStudioChat();return;
            case "mixer":if(monitoring)StudioOpenMixer(sender,e);else if(idle&&mixerState.Installed)OpenAudioMixerExtension(sender,e);return;
            case "updates":
                if(monitoring){NavigateLiveDetail(AboutSettingsPage);}
                else if(idle){NavigateCard(Config.Items.IndexOf(AboutSettingsPage));}
                RefreshWorkflow();if(AboutCheckUpdates.IsEnabled)CheckForUpdates(AboutCheckUpdates,e);return;
        }
        if(monitoring&&session!=null){
            if(command=="hotkeys"||command=="appearance"){NavigateLiveDetail(command=="hotkeys"?ShortcutSettingsPage:AppearanceSettingsPage);}
            else if(command=="destinations"){
                WorkflowMonitor.SelectedIndex=0;
                if(studioRightHidden)StudioShellCommand(new Button{Tag="dock"},e);
                StudioShellCommand(new Button{Tag="destdock"},e);
                FocusLiveDestinations(sender,e);RefreshWorkflow();
            }
            else if(command=="audio")StudioOpenMixer(sender,e);
            else if(command=="review"){WorkflowMonitor.SelectedIndex=0;RefreshWorkflow();}
            return;
        }
        if(!idle)return;
        int page=command switch{"setup"=>0,"scenes"=>3,"capture"=>13,"destinations"=>2,"video"=>8,"audio"=>33,"hotkeys"=>22,"appearance"=>40,"record"=>9,"review"=>4,_=>-1};
        if(page<0)return;
        if(monitoring)ReturnStudio();
        workflowParents.Clear();routeBack=NetworkMode.SelectedIndex==2?0:13;
        if(page==33)LoadPlaybackOutputs();
        if(page==3)RefreshThumbnailTargets();
        Config.SelectedIndex=page;RefreshWorkflow();
    }
    private void RefreshStudioTelemetry(StreamingSession? active)
    {
        if(StudioTelemetryFPS==null)return;
        StudioTelemetryFPS.Text="FPS: "+(active?.StudioMeasuredFps??"—");
        StudioTelemetryBitrate.Text="Rate: "+(active?.BitrateSummary??Bitrate.Text+" kbps (set)");
        StudioTelemetrySkipped.Text="Skipped: "+(active?.StudioSkippedFrames??"—");
        StudioTelemetryGPU.Text="GPU/enc: "+(active?.StudioGpuStatus??"—");
        StudioTelemetryRelay.Text=active==null?"Relay: idle":active.StudioRelayStatus;
        StudioMixerReadout.Text=active==null?"Audio idle":(active.AppCaptureEnabled?active.AppAudioStatus:"System audio")+" · "+(active.PushToTalkEnabled?"HOLD PTT":"Mic "+(active.MicrophoneMuted?"muted":"live"))+(mixerState.Installed?$" · gain {active.GameGainDb:+0;-0;0}/{active.MicGainDb:+0;-0;0} dB":"");
        StudioStatusDetails.Text="Local preferences · "+(active==null?(Encoder.SelectedItem as ComboBoxItem)?.Content?.ToString()??"auto":active.CaptureFormat)+" · "+(string.IsNullOrWhiteSpace(PhoneAddress.Text)?"Relay not configured":PhoneAddress.Text)+" · v"+WindowsUpdater.CurrentVersion;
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
        // Labels name the action a click performs; Item2 is the command passed to StudioChangeLayer.
        bool locked=StudioLayerLocked(layer);
        foreach(var action in new[]{("↓","down","Move source down"),("↑","up","Move source up"),(locked?"Unlock":"Lock","lock",locked?"Unlock source":"Lock source"),(layer.Visible?"Hide":"Show","eye",layer.Visible?"Hide source":"Show source")}){
            var b=new Button{Content=action.Item1,ToolTip=action.Item3,FontSize=11,Padding=new Thickness(3),Margin=new Thickness(1),MinWidth=22,MinHeight=24,Style=(Style)FindResource("StudioCompactButton")};
            System.Windows.Automation.AutomationProperties.SetName(b,action.Item3);
            DockPanel.SetDock(b,Dock.Right);b.Click+=(_,e)=>{StudioChangeLayer(layer,action.Item2);e.Handled=true;};row.Children.Add(b);
        }
        label.MaxWidth=double.PositiveInfinity;label.FontSize=11;row.Children.Add(label);return row;
    }
    private void LoadStudioInspector(LayoutLayer? layer)
    {
        if(StudioEditX==null)return;
        studioInspected=layer;
        var fields=new[]{StudioEditX,StudioEditY,StudioEditWidth,StudioEditHeight,StudioEditRadius};
        int[] data=layer==null?new int[5]:new[]{layer.X,layer.Y,layer.Width,layer.Height,layer.CameraRoundness};
        for(int i=0;i<fields.Length;i++){fields[i].Text=layer==null?"":data[i].ToString(CultureInfo.InvariantCulture);fields[i].IsEnabled=layer!=null&&!StudioLayerLocked(layer)&&(i!=4||layer.Source==LayoutSource.Camera);}
        var cropFields=new[]{StudioCropLeft,StudioCropTop,StudioCropRight,StudioCropBottom};
        int[] crop=layer==null?new int[4]:new[]{layer.Crop.Left,layer.Crop.Top,layer.Crop.Right,layer.Crop.Bottom};
        for(int i=0;i<cropFields.Length;i++){cropFields[i].Text=layer==null?"":crop[i].ToString(CultureInfo.InvariantCulture);cropFields[i].IsEnabled=layer!=null&&!StudioLayerLocked(layer);}
        StudioEditStatus.Text=layer!=null&&StudioLayerLocked(layer)?"Source locked in Studio dock.":"";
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
        Add("Game / window capture setup",()=>StudioShellCommand(new Button{Tag="capture"},new RoutedEventArgs()));
        Add("Android phone relay setup",()=>StudioShellCommand(new Button{Tag="qr"},new RoutedEventArgs()));
        void Media(string title,string kind)=>Add(title,()=>{studioAddKind=kind;try{StudioEditScene(button,new RoutedEventArgs());}finally{studioAddKind=null;}});
        Media("Image / GIF","media");Media("Text overlay","text");Media("Dynamic image","dynamic");
        if(BrowserSourceInstalled){Media("CEF browser source","browser");if(ValorantWidget!=null)Media("Tracker.gg overlay","tracker");}
        Media("Valorant stats layer","stats");
        button.ContextMenu=menu;menu.PlacementTarget=button;menu.IsOpen=true;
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

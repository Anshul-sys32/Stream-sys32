using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool desktopPreview,phonePreview;
    private int lastSuggestedBitrate;
    private void ApplySuggestedBitrate(object sender,RoutedEventArgs e)
    {
        if(session==null&&lastSuggestedBitrate>=500){Bitrate.Text=lastSuggestedBitrate.ToString(System.Globalization.CultureInfo.InvariantCulture);Log("Suggested bitrate applied for the next session.");}
    }
    private byte[]? lastPreview;
    private readonly DispatcherTimer liveTimer=new(){Interval=TimeSpan.FromMilliseconds(500)};
    private CancellationTokenSource? phoneControlStop;
    private readonly Dictionary<string,LiveChatRoom> chatRooms=new();
    private readonly Dictionary<string,Window> chatWindows=new();
    private string remoteResult="";
    private int remoteChatGeneration;
    private string? phoneChatId;
    private void InitLiveControls()
    {
        liveTimer.Tick+=(_,_)=>RefreshLivePreview();
        liveTimer.Start();
    }
    private bool microphoneBusy;
    private async void ToggleMicrophone(object sender,RoutedEventArgs e)=>await ToggleMicrophoneAsync();
    private async Task ToggleMicrophoneAsync()
    {
        var active=session;if(active?.CanToggleMicrophone!=true||microphoneBusy||bitrateRestarting)return;
        if(active.PushToTalkEnabled){active.SetPushToTalkArmed(!active.PushToTalkArmed);RefreshLivePreview();return;}
        microphoneBusy=true;RefreshLivePreview();
        try{await active.SetMicrophoneMutedAsync(!active.MicrophoneMuted);}
        finally{microphoneBusy=false;RefreshLivePreview();}
    }
    private void RefreshLivePreview()
    {
        var active=session;
        bool micAvailable=active?.CanToggleMicrophone==true;
        MicrophoneToggle.Visibility=StudioVisible(micAvailable);
        MicrophoneToggle.IsEnabled=micAvailable&&!microphoneBusy;
        bool muted=active?.MicrophoneMuted==true;
        bool ptt=active?.PushToTalkEnabled==true;
        MicrophoneToggle.Content=micAvailable?(ptt?(active!.PushToTalkArmed?"Disable push to talk":"Arm push to talk"):microphoneBusy?"Changing microphone…":muted?"Unmute microphone":"Mute microphone"):ptt?"Push to talk · waiting for audio":"Microphone unavailable";
        StudioIcon.SetData(MicrophoneToggle,Geometry.Parse(muted?"M3,3 L21,21 M9,9 V12 A3,3 0 0 0 15,12 M9,4 A3,3 0 0 1 15,4 V8 M5,10 V12 A7,7 0 0 0 19,12 M12,19 V22 M8,22 H16":"M9,4 A3,3 0 0 1 15,4 V12 A3,3 0 0 1 9,12 Z M5,10 V12 A7,7 0 0 0 19,12 V10 M12,19 V22 M8,22 H16"));
        MicrophoneLiveStatus.Text=ptt?(micAvailable?(active!.PushToTalkArmed?(muted?"PTT READY · hold "+PushToTalkKeyText():"TALKING · release "+PushToTalkKeyText()):"PTT DISABLED · microphone silent")+" · "+ShortcutText(microphoneShortcut):"PTT · waiting for audio; microphone silent"):micAvailable?(microphoneBusy?"Waiting for audio engine confirmation…":(muted?"MIC MUTED":"MIC LIVE")+" · "+ShortcutText(microphoneShortcut)):"Live microphone control unavailable.";
        MicrophoneLiveStatus.SetResourceReference(TextBlock.ForegroundProperty,micAvailable?(muted?"WarningBrush":"SuccessBrush"):"MutedBrush");
        RenderLiveAudioMixer(active);
        RenderSceneControls();
        RenderLiveDashboard(active);
        RefreshStudioTelemetry(active);
        RefreshStudioChat();
        RenderLiveRate(active);
        YouTubePublishButton.IsEnabled=active!=null&&!active.IsRelayTest&&!active.Completion.IsCompleted&&youtubeOperation==null&&youtube?.IsConnected==true&&autoYouTubeTask is not {IsCompleted:false};
        YouTubePublishButton.ToolTip=active==null?"Start streaming from the setup review first.": "Checks YouTube ingest before publishing the selected broadcast.";
        if(active!=null)lastSuggestedBitrate=active.HasIndependentRates?0:active.RecommendedKbps;
        RecoveryBanner.Text=active?.RecoveryHeadline()??"Recovery: idle";
        AppPrivacyPanel.Visibility=active?.AppCaptureEnabled==true?Visibility.Visible:Visibility.Collapsed;
        AppPrivacyStatus.Text=active?.AppPrivacyStatus??"Selected-app capture idle";
        AppAudioLiveStatus.Text=active?.AppAudioStatus??"";
        AppPrivacyPanel.ToolTip="Selected-app audio and video follow the approved foreground identity independently. Microphone, camera and scene layers remain independent.";
        RecoveryHealth.Text=active!=null?CombinedRecoveryHealth():(lastSuggestedBitrate>=500?$"Idle · last suggested bitrate {lastSuggestedBitrate} kbps":"Recovery telemetry: idle");
        ApplyRecoveryBitrate.IsEnabled=active==null&&lastSuggestedBitrate>=500;
        active?.Preview.Enable(desktopPreview||phonePreview);
        var bytes=desktopPreview?active?.Preview.Image:null;
        if(!ReferenceEquals(bytes,lastPreview))
        {
            lastPreview=bytes;
            try
            {
                if(bytes==null)LivePreviewImage.Source=null;
                else
                {
                    using var ms=new MemoryStream(bytes);
                    var bmp=new BitmapImage();bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.StreamSource=ms;bmp.EndInit();bmp.Freeze();
                    LivePreviewImage.Source=bmp;
                }
            }
            catch{LivePreviewImage.Source=null;}
        }
        PreviewToggle.IsEnabled=active!=null&&(!active.NativeFull||active.NativePreviewAvailable)&&!active.Completion.IsCompleted;
        PreviewToggle.Content=desktopPreview?"Pause preview":"Enable preview";
        StudioIcon.SetData(PreviewToggle,desktopPreview?StudioIcon.EyeOff:StudioIcon.Eye);
        bool hasPreview=desktopPreview&&bytes!=null&&active?.CaptureFresh==true&&LivePreviewImage.Source!=null;
        PreviewPanel.Visibility=hasPreview?Visibility.Visible:Visibility.Collapsed;
        PreviewPlaceholder.Visibility=hasPreview?Visibility.Collapsed:Visibility.Visible;
        PreviewPlaceholderTitle.Text=!desktopPreview?"Preview paused":active==null?"No active capture":"Waiting for video";
        PreviewPlaceholderHint.Text=!desktopPreview?"Enable to inspect outgoing video. Leave paused to reduce overhead.":active==null?"Start a session from setup.":"Preview appears when fresh capture arrives.";
        PreviewStatus.Text=active?.NativeFull==true&&!active.NativePreviewAvailable?"PC preview requires native v0.1.4":!desktopPreview?"Preview disabled · saves processing resources":hasPreview?(active?.NativePreviewAvailable==true?"Native GPU composition preview · up to 2 fps":"Local outgoing video · 2 fps"):"No fresh preview available";
    }
    private void TogglePreview(object sender,RoutedEventArgs e){if(session?.NativeFull==true&&!session.NativePreviewAvailable)return;desktopPreview=!desktopPreview;RefreshLivePreview();}
    private void StartPhoneControls(RouteConfig route,bool publishing)
    {
        if(!publishing||route.Mode is not (RouteMode.Android or RouteMode.AndroidFanout))return;
        phoneControlStop?.Cancel();
        var stop=new CancellationTokenSource();phoneControlStop=stop;
        _=RunPhoneControls(route,stop);
    }
    private async Task RunPhoneControls(RouteConfig route,CancellationTokenSource stop)
    {
        try
        {
            while(!stop.IsCancellationRequested&&session!=null)
            {
                try{await PhoneLiveControl.Run(route,BuildPhoneSnapshot,HandlePhoneCommand,stop.Token);}
                catch when(stop.IsCancellationRequested){break;}
                catch(Exception ex)
                {
                    if(phoneControlStop!=stop)break;
                    if(ex is RelayHandshakeException failure)Log("Phone control TLS: "+failure.Diagnostic);
                    phonePreview=false;ClearPhoneChat();RefreshLivePreview();
                    Log("Phone live controls disconnected; streaming is unaffected. Retrying local connection.");
                    await Task.Delay(5000,stop.Token);
                }
            }
        }
        catch when(stop.IsCancellationRequested){}
        finally
        {
            if(phoneControlStop==stop){phoneControlStop=null;phonePreview=false;ClearPhoneChat();RefreshLivePreview();}
            stop.Dispose();
        }
    }
    private void StopPhoneControls()
    {
        var previous=phoneControlStop;phoneControlStop=null;previous?.Cancel();
        phonePreview=false;ClearPhoneChat();remoteResult="";remoteChatGeneration++;RefreshLivePreview();
    }
    private PhoneLiveSnapshot BuildPhoneSnapshot()
    {
        var active=session;
        var chats=chatRooms.Values.Where(room=>room.Id==phoneChatId).Select(room=>new PhoneChatSnapshot(room.Id,room.Label,room.Platform,room.ViewerText+" · "+room.Status,room.CanSend,room.Lines.TakeLast(40).ToArray())).ToArray();
        var accounts=AvailableChatAccounts().Select(x=>new PhoneChatAccount(x.Id,x.Label,x.Platform)).ToArray();
        return new PhoneLiveSnapshot(active!=null,breakActive,cameraActive,active?.CanSwitchScene==true&&!sceneBusy&&!endingActive&&!bitrateRestarting,active?.CanSwitchCamera==true&&!sceneBusy&&!breakActive&&!endingActive&&!bitrateRestarting,
            phonePreview,phonePreview?active?.Preview.Image:null,accounts,chats,remoteResult,CombinedRecoveryHealth(),
            LocalTest:active?.IsRelayTest==true,EndingActive:endingActive,CanEnding:active?.IsRelayTest==true&&active.CanSwitchEnding&&!sceneBusy&&!bitrateRestarting,
            CustomActive:customActive,CanCustom:active?.IsRelayTest==true&&active.CanSwitchCustomScene&&!sceneBusy&&!endingActive&&!bitrateRestarting,
            Scenes:active?.CustomScenes.Select((s,i)=>new PhoneSceneChoice(i,s.Name)).ToArray()??Array.Empty<PhoneSceneChoice>(),
            CanMic:active?.CanToggleMicrophone==true&&!microphoneBusy&&!bitrateRestarting,MicMuted:active?.MicrophoneMuted!=false,
            Ptt:active?.PushToTalkEnabled==true,PttArmed:active?.PushToTalkArmed==true,
            CanRate:active?.IsRelayTest==true&&active.CanChangeNativeBitrate&&RateAvailable(active),
            Rates:active?.DestinationRates().Select((r,i)=>new PhoneRateChoice(i,r.Label,r.Kbps)).ToArray()??Array.Empty<PhoneRateChoice>(),
            CanStop:active?.IsRelayTest==true&&!active.IsStopping);
    }
    private async Task HandlePhoneCommand(PhoneLiveCommand cmd)
    {
        var active=session;if(active==null||active.IsStopping||active.Completion.IsCompleted)return;
        if(cmd.Action=="stop-test"&&active.IsRelayTest){RequestCaptureStop(StopInitiator.User,StopReason.StopButton);return;}
        if(bitrateRestarting)return;
        if(active.IsRelayTest&&cmd.Action.StartsWith("chat-",StringComparison.Ordinal))return;
        switch(cmd.Action)
        {
            case "preview":phonePreview=cmd.Enabled;RefreshLivePreview();break;
            case "break":if(!sceneBusy&&breakActive!=cmd.Enabled)await SwitchSceneAsync(false,"paired phone control");break;
            case "camera":if(!sceneBusy&&!breakActive&&cameraActive!=cmd.Enabled)await SwitchSceneAsync(true,"paired phone control");break;
            case "ending":if(active.IsRelayTest&&endingActive!=cmd.Enabled)await SwitchEndingSceneAsync();break;
            case "custom":if(active.IsRelayTest&&cmd.Index is int scene&&scene>=-1&&scene<active.CustomScenes.Count&&active.CanSwitchCustomScene)await SelectCustomScene(active,scene);break;
            case "mic-mute":
                // Never remotely unmute or transmit through an armed PTT gate. The operator speaks/arms locally.
                if(active.IsRelayTest&&cmd.Enabled&&active.CanToggleMicrophone&&!active.PushToTalkEnabled&&!active.MicrophoneMuted&&!microphoneBusy)
                {microphoneBusy=true;try{await active.SetMicrophoneMutedAsync(true);}finally{microphoneBusy=false;RefreshLivePreview();}}
                break;
            case "ptt-arm":
                if(active.IsRelayTest&&active.PushToTalkEnabled&&!cmd.Enabled&&active.CanToggleMicrophone)active.SetPushToTalkArmed(false);
                break;
            case "native-rate":
                if(active.IsRelayTest&&active.CanChangeNativeBitrate&&RateAvailable(active)&&cmd.Index is int rateIndex&&rateIndex>=-1&&cmd.Kbps is int kbps&&kbps is >=500 and <=25000&&active.RequestNativeBitrate(rateIndex,kbps))
                    Log("Phone local test: native encoder rate requested.");
                break;
            case "chat-open":
                if(AvailableChatAccounts().FirstOrDefault(a=>a.Id==cmd.Account) is { } selected)
                {
                    if(phoneChatId!=selected.Id){ClearPhoneChat();phoneChatId=selected.Id;}
                    OpenRoom(selected);
                }
                break;
            case "chat-close":ClearPhoneChat();break;
            case "chat-send":
                if(cmd.Account!=null&&cmd.Account==phoneChatId&&cmd.Text!=null&&chatRooms.TryGetValue(cmd.Account,out var room))
                {
                    // Do not block the preview/control heartbeat on a provider API request.
                    int generation=remoteChatGeneration;
                    _=SendFromPhone(room,cmd.Text,generation);
                }
                break;
        }
    }
    private async Task SendFromPhone(LiveChatRoom room,string message,int generation)
    {
        try{await room.Send(message);if(generation==remoteChatGeneration)remoteResult=room.Label+(room.Platform=="Twitch"?": message submitted to Twitch.":": message sent.");}
        catch{if(generation==remoteChatGeneration)remoteResult=room.Label+": message not confirmed. Check connection and permissions.";}
    }
    private sealed record ChatChoice(string Id,string Label,string Platform,Func<LiveChatRoom> Create)
    {public override string ToString()=>Label;}
    private YouTubeOAuth? chatDiscoveryOwner;
    private YouTubeBroadcast[] chatDiscoveredBroadcasts=Array.Empty<YouTubeBroadcast>();
    private YouTubeStream[] chatDiscoveredStreams=Array.Empty<YouTubeStream>();
    private bool chatDiscoveryBusy;
    private IEnumerable<ChatChoice> AvailableChatAccounts()
    {
        if(session?.IsRelayTest==true)yield break;
        if(youtube is {IsConnected:true} api)
        {
            var active=session;
            var known=((YouTubeBroadcastList.ItemsSource as IEnumerable<YouTubeBroadcast>)??Array.Empty<YouTubeBroadcast>())
                .Concat(ReferenceEquals(chatDiscoveryOwner,api)?chatDiscoveredBroadcasts:Array.Empty<YouTubeBroadcast>()).GroupBy(b=>b.Id).Select(g=>g.Last()).ToArray();
            var streams=((YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)??Array.Empty<YouTubeStream>())
                .Concat(ReferenceEquals(chatDiscoveryOwner,api)?chatDiscoveredStreams:Array.Empty<YouTubeStream>()).GroupBy(s=>s.Id).Select(g=>g.Last()).ToArray();
            var selected=YouTubeBroadcastList.SelectedItem as YouTubeBroadcast;
            var matches=new List<YouTubeBroadcast>();
            bool Eligible(YouTubeBroadcast b)=>b.Status is not ("complete" or "revoked");
            if(active!=null&&!active.Completion.IsCompleted)
            {
                foreach(var m in currentYouTube.Where(m=>active.HasYouTubeTarget(m.Stream)))
                {
                    var b=known.FirstOrDefault(x=>x.Id==m.Broadcast.Id)??m.Broadcast;
                    if(Eligible(b)&&b.StreamId==m.Stream.Id)matches.Add(b);
                }
                foreach(var stream in streams.Where(active.HasYouTubeTarget))
                {
                    if(currentYouTube.Any(m=>m.Stream.Id==stream.Id))continue;
                    var candidates=known.Where(b=>b.StreamId==stream.Id&&Eligible(b)).ToArray();
                    var live=candidates.Where(b=>b.Status is "live" or "liveStarting").ToArray();
                    if(live.Length==1)matches.Add(live[0]);
                    else if(live.Length==0&&candidates.Length==1)matches.Add(candidates[0]);
                    else
                    {
                        // Ambiguous events: offer explicit choices, never guess a destination.
                        matches.AddRange(live.Length>0?live:candidates);
                    }
                }
            }
            else if(selected!=null&&Eligible(selected))matches.Add(selected);
            foreach(var b in matches.DistinctBy(x=>x.Id))
                yield return new("youtube:"+b.Id,"YouTube — "+b.Title+" ("+b.Status+")","YouTube",()=>LiveChatRoom.YouTube(api,b));
        }
        foreach(var entry in platformChatAccounts)
        {
            var account=entry.Value;
            if(!importedPlatforms.TryGetValue(entry.Key,out var row)||!rows.Contains(row)||DateTimeOffset.UtcNow>=account.Expires)continue;
            if(session is {} active&&!active.Completion.IsCompleted&&!active.HasPublishingTarget(account.Server,account.Key))continue;
            yield return new(account.Platform.ToLowerInvariant()+":"+account.Id,account.ToString(),account.Platform,()=>account.Platform=="Kick"?CreateKickRoom(account):LiveChatRoom.Twitch(account));
        }
    }
    private LiveChatRoom CreateKickRoom(PlatformAccount account)
    {
        var settings=GetKickReaderSettings();
        bool direct=KickWebhooksEnabled.IsChecked!=true&&KickDirectAllowed.IsChecked==true;
        kickRoomIds.TryGetValue(account.Id,out var roomId);
        return LiveChatRoom.Kick(account,settings.Url,settings.Token,direct,roomId);
    }
    private LiveChatRoom OpenRoom(ChatChoice choice)
    {
        if(chatRooms.TryGetValue(choice.Id,out var existing))return existing;
        var room=choice.Create();chatRooms.Add(choice.Id,room);return room;
    }
    private void ClearPhoneChat()
    {
        var id=phoneChatId;phoneChatId=null;remoteResult="";remoteChatGeneration++;
        if(id!=null&&!chatWindows.ContainsKey(id)&&!studioChatIds.Contains(id)&&chatRooms.Remove(id,out var room))room.Dispose();
    }
    private void RemoveChatRoom(string id)
    {
        if(chatWindows.Remove(id,out var window))window.Close();
        if(chatRooms.Remove(id,out var room))room.Dispose();
        if(phoneChatId==id){phoneChatId=null;remoteChatGeneration++;remoteResult="";}
    }
    private void CloseYouTubeChatRooms()
    {
        chatDiscoveryOwner=null;chatDiscoveredBroadcasts=Array.Empty<YouTubeBroadcast>();chatDiscoveredStreams=Array.Empty<YouTubeStream>();
        foreach(var id in chatRooms.Keys.Where(k=>k.StartsWith("youtube:",StringComparison.Ordinal)).ToArray())RemoveChatRoom(id);
    }
    private void CloseAllChatRooms()
    {
        studioChatIds.Clear();studioChatEnabled=false;if(StudioChatLines!=null){StudioChatLines.ItemsSource=null;StudioChatStatus.Text="Connect authorized chat accounts.";}
        foreach(var id in chatRooms.Keys.ToArray())RemoveChatRoom(id);
        foreach(var account in platformChatAccounts.Values)account.Disconnect();
        platformChatAccounts.Clear();
    }
    private async void ShowComments(object sender,RoutedEventArgs e)
    {
        if(chatDiscoveryBusy)return;
        if(session?.IsRelayTest==true){MessageBox.Show(this,"Local relay tests do not publish to a platform.","Comments");return;}
        var active=session;var api=youtube;
        var choices=AvailableChatAccounts().ToArray();
        if(active!=null&&api?.IsConnected==true&&youtubeOperation==null&&autoYouTubeTask is not {IsCompleted:false})
        {
            chatDiscoveryBusy=true;
            try
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var broadcasts=await api.Broadcasts(timeout.Token);
                var streams=await api.Streams(timeout.Token);
                if(ReferenceEquals(youtube,api)&&ReferenceEquals(session,active)&&api.IsConnected)
                {chatDiscoveryOwner=api;chatDiscoveredBroadcasts=broadcasts.ToArray();chatDiscoveredStreams=streams.ToArray();}
            }
            catch{Log("Comments: could not refresh YouTube metadata; using previously authorized matches.");}
            finally{chatDiscoveryBusy=false;}
            if(!ReferenceEquals(session,active))return;
            choices=AvailableChatAccounts().ToArray();
        }
        if(choices.Length==0)
        {
            string reason=api?.IsConnected==true?"No accessible YouTube broadcast matches the running ingest. Include an existing broadcast or prepare one under Destinations. For manual RTMP, chat requires a connected account and matching broadcast.":api!=null?"YouTube authorization expired. Reconnect in Settings after stopping the session.":"No connected account matches this session. Manual stream keys do not grant chat access; connect your platform account before streaming.";
            MessageBox.Show(this,reason,"Comments");return;
        }
        if(choices.Length==1){ShowChatWindow(choices[0]);return;}
        var menu=new ContextMenu();
        foreach(var choice in choices)
        {
            var item=new MenuItem{Header=choice.Label};item.Click+=(_,_)=>ShowChatWindow(choice);menu.Items.Add(item);
        }
        if(sender is Button button){button.ContextMenu=menu;menu.PlacementTarget=button;menu.IsOpen=true;}
    }
    private void ShowChatWindow(ChatChoice choice)
    {
        if(chatWindows.TryGetValue(choice.Id,out var existing)){if(existing.WindowState==WindowState.Minimized)existing.WindowState=WindowState.Normal;existing.Activate();return;}
        var room=OpenRoom(choice);
        var bg=(Brush)FindResource("CanvasBrush");var ink=(Brush)FindResource("InkBrush");
        var muted=(Brush)FindResource("MutedBrush");var field=(Brush)FindResource("FieldBrush");
        // A normal independent OS window (not owned/modal): drag to another monitor, snap, resize or minimize.
        var window=new Window{Title=choice.Label+" · Comments",Width=420,Height=650,MinWidth=280,MinHeight=280,
            Background=bg,Foreground=ink,ResizeMode=ResizeMode.CanResize,ShowInTaskbar=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        ApplySecondaryTheme(window,this);
        var root=new Grid{Margin=new Thickness(14)};
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var header=new StackPanel();
        header.Children.Add(new TextBlock{Text=choice.Label,FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=ink,TextWrapping=TextWrapping.Wrap});
        var status=new TextBlock{Foreground=muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,10)};
        var viewers=new TextBlock{Text=room.ViewerText,FontWeight=FontWeights.SemiBold,Foreground=(Brush)FindResource("AccentBrush"),Margin=new Thickness(0,5,0,0)};
        header.Children.Add(viewers);header.Children.Add(status);root.Children.Add(header);
        var list=new ListBox{Background=field,Foreground=ink,BorderThickness=new Thickness(0),Margin=new Thickness(0,0,0,10)};
        var style=new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        list.ItemContainerStyle=style;
        var template=new DataTemplate();var text=new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding());text.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);text.SetValue(TextBlock.MarginProperty,new Thickness(4));
        template.VisualTree=text;list.ItemTemplate=template;
        Grid.SetRow(list,1);root.Children.Add(list);
        var bottom=new StackPanel();var row=new DockPanel();
        var input=new TextBox{MaxLength=200,Background=field,Foreground=ink,Padding=new Thickness(8),MinHeight=38,Margin=new Thickness(0)};
        var send=new Button{Content="Send",Padding=new Thickness(12,8,12,8),Margin=new Thickness(6,0,0,0)};
        StudioIcon.Apply(send,StudioIcon.Send);
        send.SetResourceReference(Control.BackgroundProperty,"PrimaryBrush");send.SetResourceReference(Control.ForegroundProperty,"OnPrimaryBrush");send.SetResourceReference(Control.BorderBrushProperty,"PrimaryBrush");
        DockPanel.SetDock(send,Dock.Right);row.Children.Add(send);row.Children.Add(input);bottom.Children.Add(row);
        var result=new TextBlock{Foreground=muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)};bottom.Children.Add(result);
        Grid.SetRow(bottom,2);root.Children.Add(bottom);
        string[] previous=Array.Empty<string>();bool sending=false;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        timer.Tick+=(_,_)=>{
            viewers.Text=room.ViewerText;status.Text=room.Status;send.IsEnabled=room.CanSend&&!sending;
            var lines=room.Lines;
            if(!previous.SequenceEqual(lines)){previous=lines;list.ItemsSource=lines;if(lines.Length>0)list.ScrollIntoView(lines[^1]);}
        };
        async Task Send()
        {
            if(sending||!room.CanSend)return;sending=true;send.IsEnabled=false;
            try{await room.Send(input.Text);input.Clear();result.Text=room.Platform=="Twitch"?"Message submitted to Twitch.":"Message sent.";}
            catch{result.Text="Message not confirmed. Check connection, permissions and length.";}
            finally{sending=false;}
        }
        send.Click+=async (_,_)=>await Send();
        input.KeyDown+=async (_,args)=>{if(args.Key==System.Windows.Input.Key.Enter){args.Handled=true;await Send();}};
        window.Content=root;chatWindows[choice.Id]=window;
        window.Closed+=(_,_)=>{timer.Stop();chatWindows.Remove(choice.Id);if(phoneChatId!=choice.Id&&!studioChatIds.Contains(choice.Id)&&chatRooms.Remove(choice.Id,out var unused))unused.Dispose();};
        timer.Start();window.Show();
    }
}

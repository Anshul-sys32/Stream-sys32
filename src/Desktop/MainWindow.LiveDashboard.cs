using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private long monitorStarted,monitorEnded;
    private StreamingSession? dashboardSession;
    private readonly List<(TextBlock State,TextBlock Detail,System.Windows.Shapes.Ellipse Dot)> dashboardRows=new();
    private void RenderLiveDashboard(StreamingSession? active)
    {
        if(LiveCaptureState==null)return;
        bool running=active!=null&&!active.Completion.IsCompleted&&!active.IsStopping;
        long elapsed=monitorStarted==0?0:Math.Max(0,(monitorEnded>0?monitorEnded:Environment.TickCount64)-monitorStarted);
        var duration=TimeSpan.FromMilliseconds(elapsed);
        LiveElapsed.Text=$"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
        var views=active?.DestinationViews()??Array.Empty<StreamingSession.DestinationView>();
        int sending=views.Count(v=>v.Sending);
        bool test=active?.IsRelayTest==true;
        OpenShareStreamLinks.IsEnabled=running&&views.Count>0&&!test;
        bool fresh=running&&active!.CaptureFresh;
        string state=active==null?"Idle":active.IsStopping?"Stopping":active.Completion.IsCompleted?"Ended":fresh?"Capturing":active.CaptureHasFrames?"Video delayed":"Starting";
        LiveCaptureState.Text=state;
        LiveCaptureState.SetResourceReference(TextBlock.ForegroundProperty,fresh?"SuccessBrush":running?"WarningBrush":"MutedBrush");
        LiveCaptureFormat.Text=active==null?"No capture":active.CaptureFormat+"\n"+active.VideoPipelineLabel;
        if(active!=null&&!string.IsNullOrEmpty(active.NativeVideoSummary))LiveCaptureFormat.Text+="\n"+active.NativeVideoSummary;
        LiveBitrate.Text=active==null?"—":active.BitrateSummary;
        LivePlannedUpload.Text=active==null?"—":$"{active.PlannedUploadMbps:F2} Mbps";
        LiveUploadBudget.Text=test?"Local LAN payload only · no platform upload":active==null?"No active session":$"{active.PlannedUploadMbps*1.3:F2} Mbps with 30% headroom";
        LiveEncoderGroups.Text=active==null?"—":active.PlannedEncoderGroups.ToString();
        LiveCaptureCpu.Text=active?.CaptureCpuPercent is double cpu?$"Capture FFmpeg CPU: {cpu:F1}% of logical CPU capacity (excludes publishers)":"Capture FFmpeg CPU: —";
        LiveDestinationCount.Text=active==null?"—":$"{sending} / {views.Count}";
        LiveDestinationHint.Text=test?"Phone receives and discards encoded media":views.Count==0?(active?.HasRecording==true?"Recording configured":"No publishing destinations"):"Reporting upload progress";
        LiveSessionHeadline.Text=test?"LOCAL STRESS TEST · "+(fresh?"capturing; no publishing":"waiting for encoded media"):!running?state:fresh?(views.Count==0?"Local capture is producing video.":sending==views.Count?"Capture and transport are reporting progress.":"Capture active · destination recovery or startup."):"Waiting for fresh outgoing video.";
        bool youtubeConnected=youtube?.IsConnected==true;
        bool manualYouTube=rows.Any(r=>r.Enabled.IsChecked==true&&Uri.TryCreate(r.Server.Text.Trim(),UriKind.Absolute,out var server)&&
            (server.IdnHost.Equals("youtube.com",StringComparison.OrdinalIgnoreCase)||server.IdnHost.EndsWith(".youtube.com",StringComparison.OrdinalIgnoreCase)));
        OpenYouTubeControlRoom.Visibility=!test&&(youtubeConnected||manualYouTube)?Visibility.Visible:Visibility.Collapsed;
        YouTubeControlUnavailable.Visibility=youtubeConnected?Visibility.Collapsed:Visibility.Visible;
        if(!ReferenceEquals(dashboardSession,active)||dashboardRows.Count!=views.Count)
        {
            dashboardSession=active;dashboardRows.Clear();LiveDestinationRows.Children.Clear();
            foreach(var view in views)
            {
                var row=new Grid{Margin=new Thickness(0,6,0,6)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                var label=new TextBlock{Text=view.Label,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
                var format=new TextBlock{Text=view.Format,FontSize=11};format.SetResourceReference(TextBlock.ForegroundProperty,"MutedBrush");
                var left=new StackPanel();left.Children.Add(label);left.Children.Add(format);
                var identity=new DockPanel();var mark=StudioIcon.PlatformMark(active?.DestinationPlatform(dashboardRows.Count));DockPanel.SetDock(mark,Dock.Left);identity.Children.Add(mark);identity.Children.Add(left);row.Children.Add(identity);
                var status=new TextBlock{Text=view.State,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Right};
                // The dot repeats the state color for quick scanning; the state text always accompanies it.
                var dot=new System.Windows.Shapes.Ellipse{Width=9,Height=9,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
                var statusLine=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};statusLine.Children.Add(dot);statusLine.Children.Add(status);
                var detail=new TextBlock{Text=view.Detail,FontSize=12,TextAlignment=TextAlignment.Right,TextWrapping=TextWrapping.Wrap,MaxWidth=480};
                detail.SetResourceReference(TextBlock.ForegroundProperty,"MutedBrush");
                var right=new StackPanel{Margin=new Thickness(16,0,0,0)};right.Children.Add(statusLine);right.Children.Add(detail);Grid.SetColumn(right,1);row.Children.Add(right);
                bool lastRow=dashboardRows.Count==views.Count-1;
                var shell=new Border{Child=row,Padding=new Thickness(0,5,0,5),BorderThickness=new Thickness(0,0,0,lastRow?0:1)};
                shell.SetResourceReference(Border.BorderBrushProperty,"HoverBrush");
                LiveDestinationRows.Children.Add(shell);
                dashboardRows.Add((status,detail,dot));
            }
        }
        LiveNoDestinations.Visibility=views.Count==0?Visibility.Visible:Visibility.Collapsed;
        for(int i=0;i<views.Count;i++)
        {
            var view=views[i];var row=dashboardRows[i];
            row.State.Text=view.State;row.Detail.Text=view.Detail;
            string tone=view.Sending?"SuccessBrush":view.Warning?"WarningBrush":"MutedBrush";
            row.State.SetResourceReference(TextBlock.ForegroundProperty,tone);
            row.Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,tone);
        }
    }
    private void CopyLiveLog(object sender,RoutedEventArgs e)
    {
        try{if(Events.Text.Length>0)Clipboard.SetText(Events.Text);}catch{MessageBox.Show(this,"Could not copy the log.","Event log");}
    }
    private void ClearLiveLog(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,"Clear the visible session log?","Event log",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes){Events.Clear();LatestActivity.Text="Visible log cleared.";}
    }
}

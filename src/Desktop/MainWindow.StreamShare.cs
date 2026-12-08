using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private sealed record ShareChoice(string Label,string Url);

    private ShareChoice[] CurrentStreamLinks()
    {
        var active=session;
        if(active==null||active.Completion.IsCompleted||active.IsStopping)return Array.Empty<ShareChoice>();
        var links=new List<ShareChoice>();
        var known=(YouTubeBroadcastList.ItemsSource as IEnumerable<YouTubeBroadcast>)?.ToArray()??Array.Empty<YouTubeBroadcast>();
        void AddYouTube(YouTubeBroadcast b)
        {
            if(b.Status is "complete" or "revoked")return;
            var url=StreamShareLinks.YouTube(b.Id,b.Privacy);
            if(url!=null)links.Add(new("YouTube — "+b.Title+(b.Privacy=="unlisted"?" (unlisted)":""),url));
        }
        foreach(var m in currentYouTube.Where(m=>active.HasYouTubeTarget(m.Stream)))
        {
            // Do not share an unrelated or newly rebound broadcast.
            var b=known.FirstOrDefault(b=>b.Id==m.Broadcast.Id)??m.Broadcast;
            if(b.StreamId==m.Stream.Id)AddYouTube(b);
        }
        // A manually imported authorized ingest can be matched only when its event is unambiguous.
        var streams=(YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)??Array.Empty<YouTubeStream>();
        foreach(var stream in streams.Where(active.HasYouTubeTarget))
        {
            if(currentYouTube.Any(m=>m.Stream.Id==stream.Id))continue;
            var candidates=known.Where(b=>b.StreamId==stream.Id&&b.Status is "live" or "liveStarting" or "ready" or "testing" or "testStarting").ToArray();
            var selected=YouTubeBroadcastList.SelectedItem as YouTubeBroadcast;
            var live=candidates.Where(b=>b.Status is "live" or "liveStarting").ToArray();
            var match=live.Length==1?live[0]:live.Length>1?live.FirstOrDefault(b=>b.Id==selected?.Id):
                candidates.Length==1?candidates[0]:candidates.FirstOrDefault(b=>b.Id==selected?.Id);
            if(match!=null)AddYouTube(match);
        }
        foreach(var account in platformChatAccounts.Values)
        {
            if(!active.HasPublishingTarget(account.Server,account.Key))continue;
            var url=StreamShareLinks.Channel(account.Platform,account.Platform=="Kick"?account.ChannelSlug:account.Name);
            if(url!=null)links.Add(new(account.Platform+" — "+account.Name,url));
        }
        return links.DistinctBy(x=>x.Url).ToArray();
    }

    private void ShowStreamShareLinks(object sender,RoutedEventArgs e)
    {
        if(!monitoring||session==null)return;
        WorkflowMonitor.SelectedIndex=7;
        RefreshStreamShareLinks();
        RefreshWorkflow();
    }

    private void RefreshStreamShareLinksClick(object sender,RoutedEventArgs e)=>RefreshStreamShareLinks();

    private void RefreshStreamShareLinks()
    {
        ShareStreamRows.Children.Clear();
        ShareStreamStatus.Text="";
        var links=CurrentStreamLinks();
        foreach(var link in links)
        {
            var panel=new StackPanel();
            var heading=new DockPanel();var mark=StudioIcon.PlatformMark(new Uri(link.Url).Host switch{"www.youtube.com"=>"YouTube","www.twitch.tv"=>"Twitch","kick.com"=>"Kick",_=>null});DockPanel.SetDock(mark,Dock.Left);heading.Children.Add(mark);heading.Children.Add(new TextBlock{Text=link.Label,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});panel.Children.Add(heading);
            var address=new TextBox{Text=link.Url,IsReadOnly=true,TextWrapping=TextWrapping.Wrap};
            System.Windows.Automation.AutomationProperties.SetName(address,"Viewer link");
            panel.Children.Add(address);
            var actions=new WrapPanel();
            var copy=new Button{Content="Copy link"};StudioIcon.Apply(copy,StudioIcon.Copy);copy.Click+=(_,_)=>CopyViewerLink(link);
            var open=new Button{Content="Open stream"};StudioIcon.Apply(open,StudioIcon.External);open.Click+=(_,_)=>{
                if(CurrentStreamLinks().Any(x=>x.Url==link.Url))OpenFixedUrl(link.Url);
                else RefreshStreamShareLinks();
            };
            actions.Children.Add(copy);actions.Children.Add(open);panel.Children.Add(actions);
            var card=new Border{Child=panel,Margin=new Thickness(0,0,0,10),Padding=new Thickness(14),CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1)};
            card.SetResourceReference(Border.BackgroundProperty,"FieldBrush");card.SetResourceReference(Border.BorderBrushProperty,"BorderBrush");
            ShareStreamRows.Children.Add(card);
        }
        CopyAllStreamLinks.IsEnabled=links.Length>0;
        ShareStreamHint.Text=links.Length==0?"No shareable viewer links for the active session. Connect the platform account or copy the viewer URL directly from its dashboard. Private YouTube events are excluded.":"Only matched destinations are listed. Manual RTMP outputs without an identified account or event, private YouTube events and unknown channel slugs are omitted.";
    }

    private void CopyViewerLink(ShareChoice link)
    {
        if(!CurrentStreamLinks().Any(x=>x.Url==link.Url)){RefreshStreamShareLinks();return;}
        CopyShareText(link.Url,"Link copied.");
    }
    private void CopyAllStreamLinksClick(object sender,RoutedEventArgs e)
    {
        var links=CurrentStreamLinks();
        if(links.Length==0){RefreshStreamShareLinks();return;}
        CopyShareText(string.Join(Environment.NewLine,links.Select(x=>x.Label+": "+x.Url)),"All viewer links copied.");
    }
    private void CopyShareText(string value,string success)
    {
        try{Clipboard.SetText(value);ShareStreamStatus.Text=success;}
        catch{ShareStreamStatus.Text="Clipboard unavailable. Select and copy a viewer link manually.";}
    }
}

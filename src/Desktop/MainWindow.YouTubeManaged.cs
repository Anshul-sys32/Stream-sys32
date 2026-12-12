using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private sealed record ManagedYouTube(DestinationRow Row,YouTubeStream Stream,YouTubeBroadcast Broadcast,string Privacy);
    private readonly List<ManagedYouTube> managedYouTube=new();
    private ManagedYouTube[] currentYouTube=Array.Empty<ManagedYouTube>();
    private CancellationTokenSource? autoYouTubeStop;
    private Task? autoYouTubeTask;
    private readonly HashSet<string> attemptedYouTubeLive=new(StringComparer.Ordinal);
    private bool preparingYouTube;
    private async void PrepareYouTubeBroadcast(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null||youtube?.IsConnected!=true)return;
        if(rows.Count>=16){YouTubePrepareStatus.Text="Remove an unused destination first (maximum 16).";return;}
        var title=YouTubeBroadcastTitle.Text.Trim();
        if(title.Length==0||YouTubeAudience.SelectedIndex<0){YouTubePrepareStatus.Text="Enter a title and choose the audience.";return;}
        var privacy=(YouTubePrivacy.SelectedItem as ComboBoxItem)?.Content?.ToString()??"unlisted";
        var description=YouTubeDescription.Text;
        var vertical=YouTubeNewFormat.SelectedIndex==1;
        bool kids=YouTubeAudience.SelectedIndex==1;
        if(MessageBox.Show(this,$"Prepare a {privacy} YouTube broadcast called '{title}'? It will publish only when you start the stream.","Prepare broadcast",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        bool included=false;
        preparingYouTube=true;Config.IsEnabled=false;
        try
        {
            await BroadcastOperation(async (client,ct)=>{
                YouTubePrepareStatus.Text="Creating secure ingest…";
                var stream=await client.CreateStream(title,ct);
                YouTubePrepareStatus.Text="Creating and binding broadcast…";
                var broadcast=await client.CreateBroadcast(title,privacy,stream.Id,kids,ct,description);
                AddRow("YouTube — "+title,stream.Server);
                var row=rows[^1];row.Key.Password=stream.Key;row.Format.SelectedIndex=vertical?1:0;
                row.Enabled.IsChecked=true;youtubeRows.Add(row);MarkAccountDestination(row);
                managedYouTube.Add(new(row,stream,broadcast,privacy));
                var items=(YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)?.ToList()??new();
                items.Add(stream);YouTubeStreams.ItemsSource=items;YouTubeStreams.SelectedItem=stream;
                var broadcasts=(YouTubeBroadcastList.ItemsSource as IEnumerable<YouTubeBroadcast>)?.ToList()??new();
                broadcasts.Add(broadcast);YouTubeBroadcastList.ItemsSource=broadcasts;YouTubeBroadcastList.SelectedItem=broadcast;
                YouTubePrepareStatus.Text="Prepared and included. Start streaming after reviewing setup; publication follows confirmed ingest.";
                YouTubeDestinationStatus.Text="Included: "+broadcast.Title;
                included=true;
            });
        }
        finally{preparingYouTube=false;Config.IsEnabled=true;if(included&&Config.SelectedIndex==17&&workflowParents.Count>0)Config.SelectedIndex=workflowParents.Pop();RefreshWorkflow();}
    }
    private ManagedYouTube[] SelectedManagedYouTube()=>managedYouTube.Where(m=>rows.Contains(m.Row)&&m.Row.Enabled.IsChecked==true&&m.Row.Key.Password==m.Stream.Key&&m.Row.Server.Text==m.Stream.Server).ToArray();
    private string ManagedYouTubeConsent(ManagedYouTube[] selected)=>selected.Length==0?"":"\n\nPublish prepared YouTube broadcasts after ingest is confirmed: "+string.Join(", ",selected.Select(m=>m.Broadcast.Title+" ("+m.Privacy+")"))+". Stop stream ends these broadcasts permanently.";
    private void StartManagedYouTube(ManagedYouTube[] selected,StreamingSession active)
    {
        currentYouTube=active.IsRelayTest?Array.Empty<ManagedYouTube>():selected;attemptedYouTubeLive.Clear();
        if(active.IsRelayTest||selected.Length==0||youtube?.IsConnected!=true)return;
        var stop=new CancellationTokenSource();autoYouTubeStop=stop;
        autoYouTubeTask=PublishManagedYouTube(youtube,selected,active,stop.Token);
    }
    private async Task PublishManagedYouTube(YouTubeOAuth client,ManagedYouTube[] selected,StreamingSession active,CancellationToken ct)
    {
        var testingRequested=new HashSet<string>(StringComparer.Ordinal);
        var pending=selected.ToList();var states=selected.ToDictionary(m=>m.Broadcast.Id,_=>"Waiting for ingest");
        void Show()=>YouTubeBroadcastStatus.Text=string.Join("\n",selected.Select(m=>m.Broadcast.Title+": "+states[m.Broadcast.Id]));
        Show();
        try
        {
            for(int i=0;i<20&&pending.Count>0;i++)
            {
                ct.ThrowIfCancellationRequested();
                if(session!=active||active.Completion.IsCompleted||captureStopRequested)return;
                try
                {
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(15));
                    var health=await client.ReadIngestHealth(pending.Select(m=>m.Stream.Id),deadline.Token);
                    foreach(var item in pending.ToArray())
                    {
                        if(!health.GetValueOrDefault(item.Stream.Id,"").StartsWith("YouTube ingest receiving data ·",StringComparison.Ordinal))continue;
                        ct.ThrowIfCancellationRequested();
                        if(session!=active||active.Completion.IsCompleted||captureStopRequested)return;
                        var actual=await client.ReadBroadcast(item.Broadcast.Id,deadline.Token);
                        if(actual.StreamId!=item.Stream.Id){states[item.Broadcast.Id]="Binding changed; not published";pending.Remove(item);continue;}
                        if(actual.Status=="live"){attemptedYouTubeLive.Add(actual.Id);states[actual.Id]="Live";pending.Remove(item);continue;}
                        if(actual.Status=="liveStarting"){attemptedYouTubeLive.Add(actual.Id);states[actual.Id]="Starting on YouTube";continue;}
                        if(actual.Status=="ready"&&actual.MonitorStream)
                        {
                            if(testingRequested.Add(actual.Id))await client.Transition(actual.Id,"testing",deadline.Token);
                            states[actual.Id]="Waiting for YouTube test monitor";continue;
                        }
                        if(actual.Status!="ready"&&actual.Status!="testing"){states[actual.Id]="Not ready ("+actual.Status+")";continue;}
                        if(attemptedYouTubeLive.Contains(actual.Id)){states[actual.Id]="Transition requested; check status";continue;}
                        ct.ThrowIfCancellationRequested();
                        if(session!=active||active.Completion.IsCompleted||captureStopRequested)return;
                        attemptedYouTubeLive.Add(actual.Id);
                        states[actual.Id]="Publishing…";Show();
                        var result=await client.Transition(actual.Id,"live",deadline.Token);
                        states[actual.Id]="YouTube "+result.Status;
                        if(result.Status=="live")pending.Remove(item);
                    }
                }
                catch when(!ct.IsCancellationRequested){foreach(var item in pending)states[item.Broadcast.Id]="Waiting for YouTube / checking transition";}
                Show();
                if(pending.Count>0)await Task.Delay(TimeSpan.FromSeconds(5),ct);
            }
            foreach(var item in pending)states[item.Broadcast.Id]="Not confirmed live. Check recovery; use Go live on YouTube to retry.";
            Show();
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch{Log("YouTube auto-publication could not be confirmed. Use live controls to retry.");}
    }
    private async Task FinishManagedYouTube(bool userStop)
    {
        var stop=autoYouTubeStop;autoYouTubeStop=null;stop?.Cancel();
        var task=autoYouTubeTask;autoYouTubeTask=null;
        if(task!=null)try{await task;}catch{}
        stop?.Dispose();
        var selected=currentYouTube;currentYouTube=Array.Empty<ManagedYouTube>();
        if(!userStop||youtube?.IsConnected!=true||selected.Length==0)return;
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        foreach(var item in selected.Where(m=>attemptedYouTubeLive.Contains(m.Broadcast.Id)))
        {
            try
            {
                var actual=await youtube.ReadBroadcast(item.Broadcast.Id,deadline.Token);
                if(actual.Status=="live")
                {
                    await youtube.Transition(actual.Id,"complete",deadline.Token);
                    Log("YouTube broadcast ended: "+item.Broadcast.Title);
                    item.Row.Enabled.IsChecked=false;
                }
                else if(actual.Status=="liveStarting")Log("YouTube is still transitioning. Check live controls to end this broadcast.");
            }
            catch{Log("Could not confirm end of YouTube broadcast: "+item.Broadcast.Title+". Use End broadcast in live controls.");}
        }
        attemptedYouTubeLive.Clear();
    }
}

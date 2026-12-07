using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;
public partial class MainWindow
{
    private async void RefreshExistingYouTube(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null)return;
        await BroadcastOperation(async (_,ct)=>{await LoadYouTubeStreams(ct);await LoadBroadcasts(ct);});
    }
    private void ExistingYouTubeSelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(YouTubeExistingStatus==null||YouTubeBindingStreams==null||YouTubeExistingBroadcast==null||YouTubeAttachButton==null)return;
        var b=YouTubeExistingBroadcast.SelectedItem as YouTubeBroadcast;
        YouTubeAttachButton.IsEnabled=b!=null&&(b.Status is "created" or "ready" or "testing" or "testStarting" or "live" or "liveStarting");
        if(b==null){YouTubeExistingStatus.Text="Choose an upcoming or active broadcast.";return;}
        YouTubeBindingStreams.IsEnabled=b.Status is "created" or "ready";
        YouTubeBindingStreams.SelectedItem=(YouTubeBindingStreams.ItemsSource as IEnumerable<YouTubeStream>)?.FirstOrDefault(s=>s.Id==b.StreamId);
        YouTubeExistingStatus.Text=b.Status is "complete" or "revoked"?"Completed / unavailable — history only. Create a new broadcast to stream again.":
            b.StreamId.Length==0?"Unbound — a new secure stream will be created, or select an existing stream below.":"Bound — use its current stream, or choose another only while upcoming.";
    }
    private async void AttachExistingYouTube(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null||youtube?.IsConnected!=true||YouTubeExistingBroadcast.SelectedItem is not YouTubeBroadcast selected)return;
        var chosen=YouTubeBindingStreams.SelectedItem as YouTubeStream;
        bool vertical=YouTubeExistingFormat.SelectedIndex==1;
        if(selected.Status is "complete" or "revoked")return;
        if(MessageBox.Show(this,$"Include existing broadcast '{selected.Title}' ({selected.Privacy})? Starting will publish it when ingest is ready; stopping may end this broadcast permanently. Ensure no other encoder is sending to its key.","Use existing YouTube broadcast",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        bool included=false;
        Config.IsEnabled=false;preparingYouTube=true;
        try
        {
            await BroadcastOperation(async (client,ct)=>{
                var b=await client.ReadBroadcast(selected.Id,ct);
                if(b.Status is not ("created" or "ready" or "testing" or "testStarting" or "live" or "liveStarting"))throw new InvalidOperationException("Broadcast is no longer usable.");
                if(managedYouTube.Any(m=>m.Broadcast.Id==b.Id&&rows.Contains(m.Row)))throw new InvalidOperationException("Broadcast already included.");
                bool editable=b.Status is "created" or "ready";
                YouTubeStream stream;
                if(chosen!=null&&chosen.Id!=b.StreamId)
                {
                    if(!editable)throw new InvalidOperationException("Cannot change binding of an active or testing broadcast.");
                    if(rows.Any(r=>r.Key.Password==chosen.Key&&r.Server.Text==chosen.Server))throw new InvalidOperationException("This ingest stream is already used by a destination.");
                    stream=await client.ReadStream(chosen.Id,ct);
                    if(stream.Status=="active")throw new InvalidOperationException("The selected ingest is already receiving data. Stop the other encoder first.");
                    b=await client.BindBroadcast(b.Id,stream.Id,ct);
                }
                else if(b.StreamId.Length>0)stream=await client.ReadStream(b.StreamId,ct);
                else
                {
                    if(!editable)throw new InvalidOperationException("This broadcast has no usable binding.");
                    stream=await client.CreateStream(b.Title,ct);
                    b=await client.BindBroadcast(b.Id,stream.Id,ct);
                }
                if(stream.Status=="active")throw new InvalidOperationException("This ingest is already receiving data. Stop its current encoder first.");
                if(b.StreamId!=stream.Id)throw new InvalidOperationException("YouTube did not confirm the selected binding.");
                if(rows.Any(r=>r.Key.Password==stream.Key&&r.Server.Text==stream.Server))throw new InvalidOperationException("This ingest is already included in another destination; remove that row first.");
                if(rows.Count>=16)throw new InvalidOperationException("Remove an unused destination first.");
                AddRow("YouTube — "+b.Title,stream.Server);
                var row=rows[^1];row.Key.Password=stream.Key;row.Format.SelectedIndex=vertical?1:0;row.Enabled.IsChecked=true;
                youtubeRows.Add(row);MarkAccountDestination(row);managedYouTube.Add(new(row,stream,b,b.Privacy));
                var streams=(YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)?.ToList()??new();
                if(!streams.Any(s=>s.Id==stream.Id))streams.Add(stream);
                YouTubeStreams.ItemsSource=streams;YouTubeBindingStreams.ItemsSource=streams;
                await LoadBroadcasts(ct);
                YouTubeExistingStatus.Text="Bound and included: "+b.Title+". Start streaming from the review page.";
                YouTubeDestinationStatus.Text="Included: "+b.Title;
                included=true;
            });
            if(YouTubePrepareStatus.Text.StartsWith("YouTube request failed")||YouTubePrepareStatus.Text.StartsWith("Operation canceled"))YouTubeExistingStatus.Text=YouTubePrepareStatus.Text;
        }
        finally{preparingYouTube=false;Config.IsEnabled=true;if(included&&Config.SelectedIndex==41&&workflowParents.Count>0)Config.SelectedIndex=workflowParents.Pop();RefreshWorkflow();}
    }
}

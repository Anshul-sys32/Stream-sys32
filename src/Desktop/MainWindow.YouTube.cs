using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private YouTubeOAuth? youtube;
    private CancellationTokenSource? youtubeOperation;
    private string youtubeChannel="";
    private readonly HashSet<DestinationRow> youtubeRows=new();

    private void RenderYouTube()
    {
        bool busy=youtubeOperation!=null;
        bool connected=youtube?.IsConnected==true;
        YouTubeSignIn.IsEnabled=!busy&&!connected;
        YouTubeDisconnect.IsEnabled=!busy&&youtube!=null;
        YouTubeCancel.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        YouTubeConnectedPanel.Visibility=connected?Visibility.Visible:Visibility.Collapsed;
        YouTubeBroadcastControls.IsEnabled=connected&&!busy;
        YouTubeExistingPanel.IsEnabled=connected&&!busy&&session==null;
        OpenExistingYouTubeCard.IsEnabled=connected&&!busy;
        OpenPrepareYouTubeCard.IsEnabled=connected&&!busy;
        YouTubeManualCard.Visibility=connected?Visibility.Visible:Visibility.Collapsed;
        YouTubeManualPanel.IsEnabled=connected&&!busy&&session==null;
        YouTubeLivePanel.Visibility=connected?Visibility.Visible:Visibility.Collapsed;
        YouTubeLivePanel.IsEnabled=connected&&!busy;
        YouTubeRefresh.IsEnabled=connected&&!busy;
        YouTubeStreams.IsEnabled=connected&&!busy;
        YouTubeUseStream.IsEnabled=connected&&!busy&&YouTubeStreams.SelectedItem is YouTubeStream;
    }
    private async void ConnectYouTube(object sender,RoutedEventArgs e) => await ConnectYouTubeAsync(false);
    private async void ConnectCustomYouTube(object sender,RoutedEventArgs e) => await ConnectYouTubeAsync(true);

    private async Task ConnectYouTubeAsync(bool custom)
    {
        if(session!=null||pairingBusy||captureProbeBusy||youtubeOperation!=null)return;
        if(youtube?.IsConnected==true)return;
        YouTubeClientConfig? config=null;
        if(!custom)
        {
            try
            {
                using var resource=typeof(MainWindow).Assembly.GetManifestResourceStream("StreamSys32.GoogleDesktopOAuth.json");
                if(resource!=null)
                {
                    if(resource.Length>65536)throw new ArgumentException();
                    using var reader=new StreamReader(resource);
                    config=YouTubeClientConfig.Parse(reader.ReadToEnd());
                }
            }
            catch
            {
                YouTubeAccountStatus.Text="Google sign-in is unavailable in this build. Install a configured official release or contact the maintainer.";
                return;
            }
        }
        if(config==null)
        {
            var picker=new OpenFileDialog {Title="Select Google Desktop OAuth client JSON",Filter="OAuth client JSON (*.json)|*.json"};
            if(picker.ShowDialog(this)!=true)return;
            try
            {
                if(new FileInfo(picker.FileName).Length>65536)throw new ArgumentException();
                config=YouTubeClientConfig.Parse(File.ReadAllText(picker.FileName));
            }
            catch
            {
                YouTubeAccountStatus.Text="Choose the Desktop app OAuth client JSON downloaded from Google Cloud.";
                return;
            }
        }
        ClearYouTubeSession();
        using var cancel=new CancellationTokenSource();
        youtubeOperation=cancel; StartButton.IsEnabled=false; RenderYouTube();
        try
        {
            YouTubeAccountStatus.Text="Finish authorization in your default browser. No password is entered here.";
            youtube=await YouTubeOAuth.Connect(config,url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true}),cancel.Token);
            youtubeChannel=await youtube.ChannelTitle(cancel.Token);
            YouTubeAccountStatus.Text="Connected · "+youtubeChannel;
            await LoadYouTubeStreams(cancel.Token);
            await LoadBroadcasts(cancel.Token);
        }
        catch(OperationCanceledException)
        { ClearYouTubeSession(); YouTubeAccountStatus.Text="Sign-in canceled or expired. Try again."; }
        catch(UnauthorizedAccessException)
        { ClearYouTubeSession(); YouTubeAccountStatus.Text="Google authorization declined."; }
        catch(Exception)
        { ClearYouTubeSession(); YouTubeAccountStatus.Text="Could not connect. Check your Desktop OAuth client, consent test users, YouTube Data API v3 and channel access."; }
        finally {youtubeOperation=null;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy;RenderYouTube();}
    }
    private async Task LoadYouTubeStreams(CancellationToken ct)
    {
        if(youtube==null) return;
        YouTubeStreams.ItemsSource=null;
        var streams=await youtube.Streams(ct);
        YouTubeStreams.ItemsSource=streams;
        YouTubeBindingStreams.ItemsSource=streams;
        YouTubeStreams.SelectedIndex=-1;
        if(YouTubeExistingBroadcast.SelectedItem is YouTubeBroadcast existing)YouTubeBindingStreams.SelectedItem=streams.FirstOrDefault(s=>s.Id==existing.StreamId);
        YouTubeStreamStatus.Text=streams.Count==0?"No existing streams. Prepare a new broadcast; we create its secure ingest automatically.":"Existing streams are optional for advanced workflows.";
    }
    private async void RefreshYouTubeStreams(object sender,RoutedEventArgs e)
    {
        if(session!=null||pairingBusy||captureProbeBusy||youtubeOperation!=null||youtube==null)return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        youtubeOperation=cancel;StartButton.IsEnabled=false;RenderYouTube();
        try
        {
            if(!youtube.IsConnected) {ClearYouTubeSession();YouTubeAccountStatus.Text="Authorization expired. Sign in again.";return;}
            await LoadYouTubeStreams(cancel.Token);
        }
        catch {YouTubeStreamStatus.Text="Could not refresh streams. Check channel live eligibility and API access, or sign in again.";}
        finally {youtubeOperation=null;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy;RenderYouTube();}
    }
    private void YouTubeSelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(YouTubeUseStream==null||YouTubeStreamStatus==null||YouTubeStreams==null)return;
        YouTubeUseStream.IsEnabled=youtube?.IsConnected==true&&youtubeOperation==null&&YouTubeStreams.SelectedItem is YouTubeStream;
        if(YouTubeStreams.SelectedItem is YouTubeStream stream)
            YouTubeStreamStatus.Text="Ingest status: "+stream.Status+". Manual import only; use Destinations for managed broadcasts.";
    }
    private void UseYouTubeStream(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null||youtube?.IsConnected!=true||YouTubeStreams.SelectedItem is not YouTubeStream stream)return;
        if(rows.Any(r=>r.Server.Text.Trim()==stream.Server&&r.Key.Password==stream.Key))
        {YouTubeStreamStatus.Text="This stream key is already in a destination.";return;}
        if(rows.Count>=16){YouTubeStreamStatus.Text="Remove an unused destination first (maximum 16).";return;}
        var label="YouTube — "+stream.Title;
        // Reuse only the untouched default empty placeholder, otherwise append.
        DestinationRow? row=rows.FirstOrDefault(r=>r.Label.Text=="YouTube — Main"&&
            r.Server.Text=="rtmps://a.rtmps.youtube.com/live2"&&r.Key.Password.Length==0);
        if(row==null){AddRow(label,stream.Server);row=rows[^1];}
        row.Label.Text=label;row.Server.Text=stream.Server;row.Key.Password=stream.Key;
        row.Enabled.IsChecked=false;youtubeRows.Add(row);MarkAccountDestination(row);
        YouTubeStreamStatus.Text="Destination filled, disabled until reviewed. Select layout and enable it when ready.";
    }
    private void ClearYouTubeSession()
    {
        CloseYouTubeChatRooms(); youtube?.Dispose();youtube=null;youtubeChannel="";
        foreach(var row in youtubeRows){row.Key.Clear();row.Enabled.IsChecked=false;}
        youtubeRows.Clear();managedYouTube.Clear();YouTubeStreams.ItemsSource=null;YouTubeBroadcastList.ItemsSource=null;YouTubeExistingBroadcast.ItemsSource=null;YouTubeBindingStreams.ItemsSource=null;YouTubeDestinationStatus.Text="";
    }
    private void DisconnectYouTube(object sender,RoutedEventArgs e)
    {
        if(youtubeOperation!=null||session!=null)return;
        ClearYouTubeSession();YouTubeAccountStatus.Text="Disconnected. Imported keys cleared from destination rows. Revoke access in Google account settings if desired.";RenderYouTube();
    }
    private async Task LoadBroadcasts(CancellationToken ct)
    {
        if(youtube==null)return;
        var selected=(YouTubeBroadcastList.SelectedItem as YouTubeBroadcast)?.Id;
        var broadcasts=await youtube.Broadcasts(ct);
        YouTubeBroadcastList.ItemsSource=broadcasts.Where(b=>b.Status!="complete"&&b.Status!="revoked").ToArray();
        YouTubeBroadcastList.SelectedItem=broadcasts.FirstOrDefault(b=>b.Id==selected&&b.Status!="complete"&&b.Status!="revoked");
        var existing=(YouTubeExistingBroadcast.SelectedItem as YouTubeBroadcast)?.Id;
        YouTubeExistingBroadcast.ItemsSource=broadcasts;
        YouTubeExistingBroadcast.SelectedItem=broadcasts.FirstOrDefault(b=>b.Id==existing);
        YouTubeExistingStatus.Text=broadcasts.Count==0?"No broadcasts returned for "+youtubeChannel+". Check the connected channel.":$"{broadcasts.Count} broadcasts found on {youtubeChannel}, including completed history.";
    }
    private async Task BroadcastOperation(Func<YouTubeOAuth,CancellationToken,Task> action)
    {
        if(youtube?.IsConnected!=true||youtubeOperation!=null)return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        youtubeOperation=cancel;RenderYouTube();StartButton.IsEnabled=false;
        try {await action(youtube,cancel.Token);}
        catch(OperationCanceledException){YouTubeBroadcastStatus.Text="Operation canceled or timed out. Refresh before retrying.";if(preparingYouTube)YouTubeExistingStatus.Text=YouTubePrepareStatus.Text=YouTubeBroadcastStatus.Text;}
        catch(ArgumentException ex){YouTubeBroadcastStatus.Text=ex.Message;if(preparingYouTube)YouTubeExistingStatus.Text=YouTubePrepareStatus.Text=ex.Message;}
        catch(InvalidOperationException ex){YouTubeBroadcastStatus.Text=ex.Message;if(preparingYouTube)YouTubeExistingStatus.Text=YouTubePrepareStatus.Text=ex.Message;}
        catch(Exception){YouTubeBroadcastStatus.Text="YouTube request failed. Refresh before retrying.";if(preparingYouTube)YouTubeExistingStatus.Text=YouTubePrepareStatus.Text=YouTubeBroadcastStatus.Text;}
        finally {youtubeOperation=null;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy;RenderYouTube();}
    }
    private async void RefreshBroadcasts(object sender,RoutedEventArgs e)
        =>await BroadcastOperation(async (_,ct)=>{await LoadBroadcasts(ct);YouTubeBroadcastStatus.Text="Broadcasts refreshed.";});
    private async void UploadYouTubeThumbnail(object sender,RoutedEventArgs e)
    {
        if(session?.IsRelayTest==true)return;
        if(youtube?.IsConnected!=true||youtubeOperation!=null||YouTubeBroadcastList.SelectedItem is not YouTubeBroadcast b)
        {YouTubeBroadcastStatus.Text="Select a broadcast before uploading its thumbnail.";return;}
        var picker=new OpenFileDialog{Title="Choose YouTube thumbnail",Filter="JPEG or PNG (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png"};
        if(picker.ShowDialog(this)!=true)return;
        if(MessageBox.Show(this,"Upload this image as the thumbnail for "+b.Title+"?","YouTube thumbnail",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        await BroadcastOperation(async (api,ct)=>{
            using var file=new FileStream(picker.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(file.Length is <8 or >2_000_000){YouTubeBroadcastStatus.Text="Choose a JPEG or PNG smaller than 2 MB.";return;}
            var data=new byte[(int)file.Length];
            await file.ReadExactlyAsync(data,ct);
            await api.SetThumbnail(b.Id,data,ct);
            YouTubeBroadcastStatus.Text="Thumbnail uploaded to "+b.Title+".";
        });
    }
    private async void GoLiveYouTube(object sender,RoutedEventArgs e)=>await TransitionYouTube("live");
    private async void EndYouTubeBroadcast(object sender,RoutedEventArgs e)=>await TransitionYouTube("complete");
    private async Task TransitionYouTube(string state)
    {
        if(session?.IsRelayTest==true){YouTubeBroadcastStatus.Text="Platform control is disabled during a local stress test.";return;}
        if(YouTubeBroadcastList.SelectedItem is not YouTubeBroadcast b)return;
        if(autoYouTubeTask is {IsCompleted:false}){YouTubeBroadcastStatus.Text="Automatic publication is checking ingest. Wait for its result or stop streaming.";return;}
        var active=session;
        if(state=="live"&&(active==null||active.Completion.IsCompleted)){YouTubeBroadcastStatus.Text="Start streaming from the setup review first. Then return here to publish the YouTube broadcast.";return;}
        if(MessageBox.Show(this,(state=="live"?"Go live with ":"End permanently: ")+b.Title+"?","YouTube broadcast",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        await BroadcastOperation(async (api,ct)=>{
            if(state=="live")
            {
                var bound=(YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)?.FirstOrDefault(stream=>stream.Id==b.StreamId);
                if(bound==null||active==null||!active.HasYouTubeTarget(bound))
                    throw new InvalidOperationException("This broadcast is not bound to an enabled YouTube destination in the current session. Stop, select the matching ingest stream, enable it, then start streaming.");
                // Provider metadata is read only on the user's explicit Go live request.
                // Do not transition based on socket writes or an unrelated active stream.
                bool ready=false;
                for(int i=0;i<15;i++)
                {
                    if(session!=active||active.Completion.IsCompleted)throw new InvalidOperationException("Local streaming stopped. Start it again before publishing.");
                    YouTubeBroadcastStatus.Text=$"Waiting for YouTube to receive the selected stream ({i+1}/15)…";
                    var health=await api.ReadIngestHealth(new[]{bound.Id},ct);
                    if(health.GetValueOrDefault(bound.Id,"").StartsWith("YouTube ingest receiving data ·",StringComparison.Ordinal)){ready=true;break;}
                    await Task.Delay(TimeSpan.FromSeconds(4),ct);
                }
                if(!ready)throw new InvalidOperationException("YouTube is not receiving this stream yet. Check relay connection, destination status and stream key; retry without restarting capture.");
                if(session!=active||active.Completion.IsCompleted)throw new InvalidOperationException("Local streaming stopped before publication.");
            }
            if(state=="live")
            {
                var fresh=await api.ReadBroadcast(b.Id,ct);
                if(fresh.Status=="ready"&&fresh.MonitorStream){await api.Transition(b.Id,"testing",ct);YouTubeBroadcastStatus.Text="YouTube monitor started. Wait until testing is ready, then press Go live again.";return;}
            }
            if(state=="live"&&currentYouTube.Any(m=>m.Broadcast.Id==b.Id))attemptedYouTubeLive.Add(b.Id);
            var result=await api.Transition(b.Id,state,ct);
            YouTubeBroadcastStatus.Text="YouTube status: "+result.Status+".";
            await LoadBroadcasts(ct);
        });
    }
    private void CancelYouTube(object sender,RoutedEventArgs e)=>youtubeOperation?.Cancel();
    private void OpenYouTubeVerticalStream(object sender,RoutedEventArgs e)
    {
        // Only open a trusted Studio URL. No credentials, cookies, API mutation or capture restart.
        // An explicitly selected broadcast takes precedence; otherwise use a unique session event.
        var selected=YouTubeBroadcastList.SelectedItem as YouTubeBroadcast;
        var activeIds=currentYouTube.Select(m=>m.Broadcast.Id).Distinct(StringComparer.Ordinal).ToArray();
        // A previous selection may be stale; do not silently open an unrelated event during a managed session.
        string? id=selected?.Id;
        if(activeIds.Length>0 && (id==null || !activeIds.Contains(id,StringComparer.Ordinal)))
            id=activeIds.Length==1?activeIds[0]:null;
        if(session!=null && activeIds.Length==0)
        {
            var bound=(YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)?.FirstOrDefault(s=>s.Id==selected?.StreamId);
            if(bound==null||!session.HasYouTubeTarget(bound))id=null;
        }
        OpenFixedUrl(YouTubeStudioLinks.LiveControlRoom(id));
    }
    private void OpenGoogleCloud(object sender,RoutedEventArgs e)=>OpenFixedUrl("https://console.cloud.google.com/apis/credentials");
    private void OpenGoogleAccess(object sender,RoutedEventArgs e)=>OpenFixedUrl("https://myaccount.google.com/connections");
    private void OpenFixedUrl(string url)
    {
        try {Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch {MessageBox.Show(this,"Could not open the system browser.","Browser");}
    }
}

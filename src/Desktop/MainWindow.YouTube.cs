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
                YouTubeAccountStatus.Text="The packaged Google client configuration is invalid. Use a custom client or reinstall an official release.";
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
        YouTubeStreams.SelectedIndex=-1;
        YouTubeStreamStatus.Text=streams.Count==0?"No compatible existing RTMPS streams. Create a stream in YouTube Studio.":"Select a stream. Only existing YouTube RTMPS endpoints are listed.";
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
            YouTubeStreamStatus.Text="Ingest status: "+stream.Status+". Review the intended broadcast in YouTube Studio.";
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
        row.Enabled.IsChecked=false;youtubeRows.Add(row);
        YouTubeStreamStatus.Text="Destination filled, disabled until reviewed. Select layout and enable it when ready.";
    }
    private void ClearYouTubeSession()
    {
        youtube?.Dispose();youtube=null;youtubeChannel="";
        foreach(var row in youtubeRows){row.Key.Clear();row.Enabled.IsChecked=false;}
        youtubeRows.Clear();YouTubeStreams.ItemsSource=null;
    }
    private void DisconnectYouTube(object sender,RoutedEventArgs e)
    {
        if(youtubeOperation!=null||session!=null)return;
        ClearYouTubeSession();YouTubeAccountStatus.Text="Disconnected. Imported keys cleared from destination rows. Revoke access in Google account settings if desired.";RenderYouTube();
    }
    private void CancelYouTube(object sender,RoutedEventArgs e)=>youtubeOperation?.Cancel();
    private void OpenGoogleCloud(object sender,RoutedEventArgs e)=>OpenFixedUrl("https://console.cloud.google.com/apis/credentials");
    private void OpenGoogleAccess(object sender,RoutedEventArgs e)=>OpenFixedUrl("https://myaccount.google.com/connections");
    private void OpenFixedUrl(string url)
    {
        try {Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch {MessageBox.Show(this,"Could not open the system browser.","Browser");}
    }
}

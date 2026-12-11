using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private sealed record RateRequest(int Index,int Kbps,int Game,int Mic,bool Muted,bool PttArmed,bool Break,bool Camera,bool Ending);
    private RateRequest? pendingBitrate;
    private bool bitrateRestarting;
    private StreamingSession? rateSession;
    private bool RateAvailable(StreamingSession? active)=>active!=null&&(active.CanRestartBitrate||active.CanChangeNativeBitrate)&&active.DestinationRates().Count>0&&active.CaptureFresh&&!bitrateRestarting&&!captureStopRequested&&!sceneBusy&&!microphoneBusy&&!gainBusy&&youtubeOperation==null&&autoYouTubeTask is not {IsCompleted:false};
    private void RenderLiveRate(StreamingSession? active)
    {
        if(LiveRateInput==null)return;
        if(!ReferenceEquals(rateSession,active))
        {
            int previous=LiveRateDestination.SelectedIndex;
            rateSession=active;
            LiveRateDestination.ItemsSource=active==null?new[]{"All destinations (shared rate)"}:new[]{"All destinations (shared rate)"}.Concat(active.DestinationRates().Select(x=>x.Label)).ToArray();
            LiveRateDestination.SelectedIndex=Math.Clamp(previous,0,LiveRateDestination.Items.Count-1);
            UpdateRateInput();
        }
        LiveRateCurrent.Text=active==null?"No active stream":$"Current: {active.BitrateSummary}";
        LiveRateSuggestion.Text=active==null?"":active.HasIndependentRates?"Shared-rate recovery recommendation unavailable with independent rates.":$"{(active.IsRelayTest?"Local LAN":"Recovery")} recommendation: {active.RecommendedKbps:N0} kbps";
        UseLiveSuggestedRate.IsEnabled=active!=null&&!active.HasIndependentRates;
        ApplyLiveRate.IsEnabled=RateAvailable(active);
        LiveRateStatus.Text=bitrateRestarting?"Reconnecting capture…":active==null?"Start a stream first.":active.CanChangeNativeBitrate?"Native: change the selected encoder group in place.":active.HasRecording?"Unavailable while recording.":!active.CanRestartBitrate?"Unavailable for this capture configuration or unconfirmed audio gain.":autoYouTubeTask is {IsCompleted:false}?"Wait for broadcast publication to finish.":"Apply a new bitrate when capture is active and controls are idle.";
    }
    private void LiveRateDestinationChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)=>UpdateRateInput();
    private void UpdateRateInput()
    {
        if(LiveRateInput==null||LiveRateDestination==null||rateSession is not {} active)return;
        int index=LiveRateDestination.SelectedIndex-1;
        var rates=active.DestinationRates();
        LiveRateInput.Text=(index>=0&&index<rates.Count?rates[index].Kbps:active.ConfiguredKbps).ToString();
    }
    private void UseLiveRateSuggestion(object sender,RoutedEventArgs e){if(session is {} active&&!active.HasIndependentRates){LiveRateDestination.SelectedIndex=0;LiveRateInput.Text=active.RecommendedKbps.ToString();}}
    private void ApplyLiveRateClick(object sender,RoutedEventArgs e)
    {
        var active=session;if(!RateAvailable(active)||active==null)return;
        if(!int.TryParse(LiveRateInput.Text,out int kbps)||kbps is <500 or >25000){MessageBox.Show(this,"Choose 500–25000 kbps.","Live bitrate");return;}
        int index=LiveRateDestination.SelectedIndex-1;
        var rates=active.DestinationRates();
        if(index>=rates.Count||rates.Count==0)return;
        if(active.CanChangeNativeBitrate)
        {
            string nativeScope=index<0?"all active encoder groups":"the encoder group shared by "+rates[index].Label;
            if(MessageBox.Show(this,$"Request {kbps} kbps for {nativeScope}? The native hardware encoder reconfigures without restarting; experimental failure may stop the session.","Native live bitrate",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            if(session==active&&active.RequestNativeBitrate(index,kbps))Log("Native live bitrate requested; wait for encoder confirmation in log.");
            return;
        }
        if(index<0?!active.HasIndependentRates&&kbps==active.ConfiguredKbps:kbps==rates[index].Kbps)return;
        int groups;
        try{groups=active.GroupCountAfterRate(index,kbps);}
        catch(ArgumentException ex){MessageBox.Show(this,ex.Message,"Live bitrate");return;}
        string scope=index<0?"all destinations (clears individual overrides)":rates[index].Label;
        if(MessageBox.Show(this,$"Set {scope} to {kbps} kbps ({groups} encoder group(s))? All output links reconnect, and playback or local test receipt may be interrupted. More encoder groups increase processing load. If the new configuration fails preflight the session stops.","Apply live bitrate",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        if(session!=active||!RateAvailable(active))return;
        pendingBitrate=new(index,kbps,active.GameGainDb,active.MicGainDb,active.MicrophoneMuted,active.PushToTalkArmed,breakActive,cameraActive,endingActive);
        bitrateRestarting=true;Log("Manual bitrate change requested; preserving scene and audio settings.");
        active.Stop(StopInitiator.User,StopReason.AdaptiveRestart);RefreshLivePreview();
    }

    private byte[]? sceneThumbnail;
    private void RefreshThumbnailTargets()
    {
        var previous=(SceneThumbnailTarget.SelectedItem as YouTubeBroadcast)?.Id;
        var items=SelectedManagedYouTube().Select(x=>x.Broadcast).DistinctBy(x=>x.Id).ToArray();
        SceneThumbnailTarget.ItemsSource=items;
        SceneThumbnailTarget.SelectedItem=items.FirstOrDefault(x=>x.Id==previous)??(items.Length==1?items[0]:null);
        SceneThumbnailStatus.Text=items.Length==0?"Prepare or attach an enabled YouTube broadcast in Destinations.":"Choose a broadcast and an image, then upload.";
    }
    private void RefreshSceneThumbnailTargets(object sender,RoutedEventArgs e)=>RefreshThumbnailTargets();
    private void ChooseSceneThumbnail(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null)return;
        var picker=new OpenFileDialog{Title="Choose stream thumbnail",Filter="JPEG or PNG (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            using var input=File.OpenRead(picker.FileName);
            if(input.Length is <8 or >2000000)throw new IOException();
            var bytes=new byte[(int)input.Length];input.ReadExactly(bytes);
            if(!bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})&&!(bytes[0]==255&&bytes[1]==216&&bytes[2]==255))throw new IOException();
            using var stream=new MemoryStream(bytes);
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=480;image.StreamSource=stream;image.EndInit();image.Freeze();
            sceneThumbnail=bytes;SceneThumbnailPreview.Source=image;SceneThumbnailStatus.Text=Path.GetFileName(picker.FileName)+" · ready to upload";
        }
        catch{sceneThumbnail=null;SceneThumbnailPreview.Source=null;SceneThumbnailStatus.Text="Choose a valid JPEG or PNG under 2 MB.";}
    }
    private async void UploadSceneThumbnail(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null||youtube?.IsConnected!=true||sceneThumbnail==null||SceneThumbnailTarget.SelectedItem is not YouTubeBroadcast b||!SelectedManagedYouTube().Any(x=>x.Broadcast.Id==b.Id))
        {SceneThumbnailStatus.Text="Select an enabled prepared YouTube broadcast and an image.";return;}
        if(MessageBox.Show(this,"Upload the selected thumbnail to "+b.Title+"?","YouTube thumbnail",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        if(session!=null||youtubeOperation!=null||sceneThumbnail==null||!SelectedManagedYouTube().Any(x=>x.Broadcast.Id==b.Id))return;
        var bytes=sceneThumbnail;bool success=false;Config.IsEnabled=false;
        try{await BroadcastOperation(async (api,ct)=>{await api.SetThumbnail(b.Id,bytes,ct);success=true;});SceneThumbnailStatus.Text=success?"Thumbnail uploaded to "+b.Title+".":YouTubeBroadcastStatus.Text;}
        finally{Config.IsEnabled=true;RefreshWorkflow();}
    }
}

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private readonly Dictionary<string,string> kickRoomIds=new();
    private string officialKickId="";

    private Uri? officialKickBackend;
    private void LoadOfficialPlatformOAuth()
    {
        try
        {
            using var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("StreamSys32.PlatformOAuth.json");
            if(stream==null||stream.Length>4096){TwitchOfficialStatus.Text="Twitch sign-in is unavailable in this build.";return;}
            using var doc=JsonDocument.Parse(stream);
            var root=doc.RootElement;
            string Read(string key)=>root.TryGetProperty(key,out var v)?v.GetString()??"":"";
            bool Valid(string id)=>System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{1,512}\z");
            var twitch=Read("twitchClientId");
            if(Valid(twitch)){TwitchClientId.Text=twitch;TwitchOfficialStatus.Text="Ready for browser sign-in.";}
            else TwitchOfficialStatus.Text="Twitch sign-in is unavailable in this build." ;
            var kick=Read("kickClientId");
            var backend=Read("kickBackendUrl");
            if(Valid(kick)&&Uri.TryCreate(backend,UriKind.Absolute,out var url)&&url.Scheme=="https"&&url.UserInfo.Length==0&&url.AbsolutePath=="/"&&url.Query.Length==0&&url.Fragment.Length==0)
            {
                officialKickId=kick;officialKickBackend=url;KickClientId.Text=kick;
                KickClientSecret.IsEnabled=false;
                KickOfficialStatus.Text="Official Kick login configured. No client secret needed on this device.";
            }
            else if(Valid(kick))KickOfficialStatus.Text="Kick sign-in is not available in this build. The service needs its secure authorization server.";
        }
        catch {KickOfficialStatus.Text="Sign-in configuration unavailable in this build.";TwitchOfficialStatus.Text="Sign-in configuration unavailable in this build.";}
    }
    private void KickClientIdChanged(object sender,TextChangedEventArgs e)
    {
        if(KickClientSecret==null)return;
        bool useOfficial=officialKickBackend!=null&&KickClientId.Text.Trim()==officialKickId;
        KickClientSecret.IsEnabled=!useOfficial;
        if(useOfficial)KickClientSecret.Clear();
    }
    private readonly Dictionary<(string Platform,string Id),DestinationRow> importedPlatforms=new();
    private readonly Dictionary<(string Platform,string Id),PlatformAccount> platformChatAccounts=new();
    private async void ConnectTwitch(object sender,RoutedEventArgs e)=>await ConnectPlatform(false);
    private async void ConnectKick(object sender,RoutedEventArgs e)=>await ConnectPlatform(true);
    private void CancelPlatformLogin(object sender,RoutedEventArgs e)=>youtubeOperation?.Cancel();
    private async Task ConnectPlatform(bool kick)
    {
        if(session!=null||pairingBusy||captureProbeBusy||youtubeOperation!=null)return;
        string clientId=(kick?KickClientId.Text:TwitchClientId.Text).Trim();
        Uri? backend=kick&&clientId==officialKickId?officialKickBackend:null;
        if(string.IsNullOrWhiteSpace(clientId)||(kick&&backend==null&&string.IsNullOrWhiteSpace(KickClientSecret.Password)))
        {
            PlatformStatus.Text=(kick?"Kick":"Twitch")+" sign-in is unavailable in this build. Install an official configured release or contact the maintainer.";
            return;
        }
        string? secret=kick&&backend==null?KickClientSecret.Password:null;
        using var cancel=new CancellationTokenSource();
        youtubeOperation=cancel;Config.IsEnabled=false;StartButton.IsEnabled=false;RenderYouTube();
        PlatformCancel.IsEnabled=true;PlatformCancel.Visibility=Visibility.Visible;
        PlatformStatus.Text="Complete authorization in your browser.";
        try
        {
            var account=await PlatformOAuth.Connect(kick,clientId,secret,url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true}),cancel.Token,backend,kick&&KickWebhooksEnabled.IsChecked==true);
            var identity=(account.Platform,account.Id);
            if(importedPlatforms.TryGetValue(identity,out var existing)&&rows.Contains(existing))
            {
                existing.Server.Text=account.Server;existing.Key.Password=account.Key;existing.Enabled.IsChecked=false;
                PlatformStatus.Text=account+" refreshed. Review and enable its destination.";
            }
            else
            {
                if(rows.Count>=16){PlatformStatus.Text="Maximum 16 destination rows. Remove an unused destination first.";return;}
                AddRow(account.ToString(),account.Server);var row=rows[^1];
                row.Key.Password=account.Key;row.Enabled.IsChecked=false;
                importedPlatforms[identity]=row;
                PlatformStatus.Text=account+" authorized and imported. Review and enable its destination.";
            }
            MarkAccountDestination(importedPlatforms[identity]);
            if(platformChatAccounts.Remove(identity,out var previous)){previous.Disconnect();RemoveChatRoom(account.Platform.ToLowerInvariant()+":"+account.Id);}
            platformChatAccounts[identity]=account;
            RefreshPlatformAccounts();
            PlatformStatus.Text+=" Phone relay: allow "+new Uri(account.Server).IdnHost+" on Android before starting.";
        }
        catch(OperationCanceledException){PlatformStatus.Text="Authorization canceled or expired.";}
        catch(UnauthorizedAccessException){PlatformStatus.Text="Authorization declined.";}
        catch(ArgumentException ex){PlatformStatus.Text=ex.Message;}
        catch(InvalidOperationException ex){PlatformStatus.Text=ex.Message;}
        catch{PlatformStatus.Text="Account import failed. Check the registered redirect URI, developer credentials and channel permissions.";}
        finally
        {
            KickClientSecret.Clear();youtubeOperation=null;Config.IsEnabled=true;StartButton.IsEnabled=true;PlatformCancel.IsEnabled=false;PlatformCancel.Visibility=Visibility.Collapsed;RenderYouTube();
        }
    }
    private void RefreshPlatformAccounts()
    {
        foreach(var identity in importedPlatforms.Keys.ToArray())
            if(!rows.Contains(importedPlatforms[identity])){importedPlatforms.Remove(identity);if(platformChatAccounts.Remove(identity,out var previous))previous.Disconnect();RemoveChatRoom(identity.Platform.ToLowerInvariant()+":"+identity.Id);}
        PlatformAccounts.ItemsSource=importedPlatforms.Select(p=>new PlatformRow(p.Key.Platform,p.Key.Id,p.Value.Label.Text)).ToArray();
    }
    private sealed record PlatformRow(string Platform,string Id,string Label)
    {
        public override string ToString()=>Label;
    }
    private void DisconnectPlatform(object sender,RoutedEventArgs e)
    {
        if(session!=null||youtubeOperation!=null||PlatformAccounts.SelectedItem is not PlatformRow selected)return;
        if(importedPlatforms.Remove((selected.Platform,selected.Id),out var row))
        {row.Key.Clear();row.Enabled.IsChecked=false;}
        if(platformChatAccounts.Remove((selected.Platform,selected.Id),out var account))account.Disconnect();
        if(selected.Platform=="Kick")kickRoomIds.Remove(selected.Id);
        RemoveChatRoom(selected.Platform.ToLowerInvariant()+":"+selected.Id);
        RefreshPlatformAccounts();
        PlatformStatus.Text="Imported key cleared from memory. Revoke application access in your platform settings if desired; separately saved vault keys are not deleted.";
    }
    private void KickChatTransportChanged(object sender,RoutedEventArgs e)
    {
        if(KickWebhooksEnabled==null||KickDirectAllowed==null||KickWebhookOptions==null||KickDirectOptions==null)return;
        bool webhook=KickWebhooksEnabled.IsChecked==true;
        KickWebhookOptions.Visibility=webhook?Visibility.Visible:Visibility.Collapsed;
        KickDirectOptions.Visibility=webhook?Visibility.Collapsed:Visibility.Visible;
        foreach(var id in chatRooms.Keys.Where(x=>x.StartsWith("kick:",StringComparison.Ordinal)).ToArray())RemoveChatRoom(id);
    }
    private void SetKickChatroom(object sender,RoutedEventArgs e)
    {
        if(PlatformAccounts.SelectedItem is not PlatformRow selected||selected.Platform!="Kick"){PlatformStatus.Text="Select an imported Kick account first.";return;}
        var value=KickChatroomId.Text.Trim();
        if(value.Length==0){kickRoomIds.Remove(selected.Id);PlatformStatus.Text="Automatic chatroom discovery restored.";}
        else if(KickDirectChat.ValidRoom(value)){kickRoomIds[selected.Id]=value;PlatformStatus.Text="Chatroom ID saved for this session. Only use your own authorized channel.";}
        else{PlatformStatus.Text="Enter a positive numeric Kick chatroom ID.";return;}
        RemoveChatRoom("kick:"+selected.Id);
    }
    private (Uri? Url,string? Token) GetKickReaderSettings()
    {
        if(KickWebhooksEnabled.IsChecked!=true)return (null,null);
        string raw=KickReaderUrl.Text.Trim(),token=KickReaderToken.Password;
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var url)||url.Scheme!="https"||url.UserInfo.Length!=0||url.AbsolutePath!="/"||url.Query.Length!=0||url.Fragment.Length!=0||
           token.Length is <32 or >256||token.Any(c=>c<=32||c>126))return (null,null);
        return (url,token);
    }
    private async void SubscribeKickChat(object sender,RoutedEventArgs e)
    {
        if(KickWebhooksEnabled.IsChecked!=true){PlatformStatus.Text="Official webhooks are disabled.";return;}
        if(session!=null||youtubeOperation!=null||PlatformAccounts.SelectedItem is not PlatformRow selected||selected.Platform!="Kick"||
           !platformChatAccounts.TryGetValue((selected.Platform,selected.Id),out var account))
        {PlatformStatus.Text="Select an imported Kick account first.";return;}
        var settings=GetKickReaderSettings();
        if(settings.Url==null){PlatformStatus.Text="Enter your deployed HTTPS reader origin and reader token.";return;}
        if(MessageBox.Show(this,"Enable Kick chat webhooks for "+account.Name+"? The webhook URL must already be configured in your Kick developer application. Messages will be delivered to that configured server.","Kick chat subscription",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(30));youtubeOperation=cancel;Config.IsEnabled=false;StartButton.IsEnabled=false;
        try
        {
            using var http=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
            using var request=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post,"https://api.kick.com/public/v1/events/subscriptions");
            request.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",account.RequireChatToken());
            request.Content=new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(new {broadcaster_user_id=long.Parse(account.Id,System.Globalization.CultureInfo.InvariantCulture),events=new[]{new {name="chat.message.sent",version=1}},method="webhook"}),System.Text.Encoding.UTF8,"application/json");
            using var response=await http.SendAsync(request,cancel.Token);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Kick subscription rejected (HTTP "+(int)response.StatusCode+"). Check webhook setup, scope or existing subscription.");
            using var doc=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel.Token));
            if(!doc.RootElement.TryGetProperty("data",out var items)||items.ValueKind!=System.Text.Json.JsonValueKind.Array||!items.EnumerateArray().Any(x=>x.TryGetProperty("subscription_id",out var id)&&!string.IsNullOrWhiteSpace(id.GetString())))
                throw new InvalidOperationException("Kick did not confirm a new subscription. Check existing subscriptions.");
            PlatformStatus.Text="Kick confirmed subscription. Open comments to read from your configured webhook receiver.";
        }
        catch(InvalidOperationException ex){PlatformStatus.Text=ex.Message;}
        catch{PlatformStatus.Text="Subscription not confirmed. Check Kick developer settings before retrying.";}
        finally{youtubeOperation=null;Config.IsEnabled=true;StartButton.IsEnabled=session==null;RenderYouTube();}
    }
    private void OpenTwitchDeveloper(object sender,RoutedEventArgs e)=>OpenPlatformPage("https://dev.twitch.tv/console/apps");
    private void OpenKickDeveloper(object sender,RoutedEventArgs e)=>OpenPlatformPage("https://kick.com/settings/developer");
    private void OpenPlatformPage(string url)
    {
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{PlatformStatus.Text="Open "+url+" in your browser.";}
    }
}

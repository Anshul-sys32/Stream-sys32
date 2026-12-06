using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private readonly Dictionary<(string Platform,string Id),DestinationRow> importedPlatforms=new();
    private readonly Dictionary<(string Platform,string Id),PlatformAccount> platformChatAccounts=new();
    private async void ConnectTwitch(object sender,RoutedEventArgs e)=>await ConnectPlatform(false);
    private async void ConnectKick(object sender,RoutedEventArgs e)=>await ConnectPlatform(true);
    private void CancelPlatformLogin(object sender,RoutedEventArgs e)=>youtubeOperation?.Cancel();
    private async Task ConnectPlatform(bool kick)
    {
        if(session!=null||pairingBusy||captureProbeBusy||youtubeOperation!=null)return;
        string clientId=(kick?KickClientId.Text:TwitchClientId.Text).Trim();
        string? secret=kick?KickClientSecret.Password:null;
        using var cancel=new CancellationTokenSource();
        youtubeOperation=cancel;Config.IsEnabled=false;StartButton.IsEnabled=false;RenderYouTube();
        PlatformCancel.IsEnabled=true;PlatformCancel.Visibility=Visibility.Visible;
        PlatformStatus.Text="Complete authorization in your browser.";
        try
        {
            var account=await PlatformOAuth.Connect(kick,clientId,secret,url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true}),cancel.Token);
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
        RemoveChatRoom(selected.Platform.ToLowerInvariant()+":"+selected.Id);
        RefreshPlatformAccounts();
        PlatformStatus.Text="Imported key cleared from memory. Revoke application access in your platform settings if desired; separately saved vault keys are not deleted.";
    }
    private void OpenTwitchDeveloper(object sender,RoutedEventArgs e)=>OpenPlatformPage("https://dev.twitch.tv/console/apps");
    private void OpenKickDeveloper(object sender,RoutedEventArgs e)=>OpenPlatformPage("https://kick.com/settings/developer");
    private void OpenPlatformPage(string url)
    {
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{PlatformStatus.Text="Open "+url+" in your browser.";}
    }
}

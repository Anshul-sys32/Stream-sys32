using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class RepositoryExtensionPackages
{
    internal const string AudioId="sys32.audio-mixer",TrackerId="sys32.valorant-tracker",BrowserId="sys32.browser-source";
    private const string Root="https://raw.githubusercontent.com/Anshul-sys32/SYS32-Extensions/main/packages/";
    private static (string File,string Hash) Entry(string id)=>id switch
    {
        AudioId=>("audio-mixer-1.0.0.json","78d013994560d94eea8714a0ffa3554fe727fcb7eb968ab63412ef516866ce2a"),
        TrackerId=>("valorant-tracker-1.1.0.json","5549c20fcc53e5a6aba82219fa835e0d9f6c4fc282ca1dd823b897de84e20bd3"),
        BrowserId=>("browser-source-1.0.0.json","6f62f460127d308256f456794e3fc040a70065f1d504e7dc97de85bf44e09086"),
        _=>throw new InvalidDataException("Unsupported extension.")
    };
    internal static byte[] Read(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <2 or >8192)throw new InvalidDataException("Invalid package size.");
        var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);return bytes;
    }
    internal static string Id(byte[] bytes)
    {
        if(bytes.Length is <2 or >8192)throw new InvalidDataException("Invalid package size.");
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=3});
        return doc.RootElement.GetProperty("id").GetString()??throw new InvalidDataException("Missing extension ID.");
    }
    internal static void Verify(string id,byte[] bytes)
    {
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        bool supported=string.Equals(hash,Entry(id).Hash,StringComparison.OrdinalIgnoreCase)
            ||id==TrackerId&&string.Equals(hash,"e0b6596bbe017485781cd4965a0721373d5d81663a6c7a177da6da98032855d8",StringComparison.OrdinalIgnoreCase);
        if(Id(bytes)!=id||!supported)throw new InvalidDataException("Unsupported package version or checksum mismatch.");
    }
    internal static AudioMixerExtensionState Audio(byte[] bytes)
    {
        Verify(AudioId,bytes);using var doc=JsonDocument.Parse(bytes);var p=doc.RootElement;
        return AudioMixerExtensionState.Defaults with {GameGainDb=p.GetProperty("gameGainDb").GetInt32(),MicGainDb=p.GetProperty("micGainDb").GetInt32(),ShowInLiveControls=p.GetProperty("showInLiveControls").GetBoolean()};
    }
    internal static ValorantTrackerSettings Tracker(byte[] bytes)
    {
        Verify(TrackerId,bytes);using var doc=JsonDocument.Parse(bytes);var p=doc.RootElement;
        var stats=new ValorantTrackerStats(p.GetProperty("rank").GetString()!,null,p.GetProperty("wins").GetInt32(),p.GetProperty("losses").GetInt32(),p.GetProperty("kills").GetInt32(),p.GetProperty("deaths").GetInt32(),p.GetProperty("assists").GetInt32());
        stats.Validate();
        var widget=p.TryGetProperty("widget",out var config)?TrackerWidgetConfiguration.Read(config):null;
        return new ValorantTrackerSettings(Installed:true,ShowInLiveControls:p.GetProperty("showInLiveControls").GetBoolean(),Stats:stats,Widget:widget);
    }
    internal static async Task<byte[]> Download(string id,CancellationToken ct)
    {
        using var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false};
        using var client=new HttpClient(handler);
        using var response=await client.GetAsync(Root+Entry(id).File,HttpCompletionOption.ResponseHeadersRead,ct);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is >8192)throw new InvalidDataException("Package too large.");
        await using var input=await response.Content.ReadAsStreamAsync(ct);using var output=new MemoryStream();
        var buffer=new byte[1024];int n;
        while((n=await input.ReadAsync(buffer,ct))>0){if(output.Length+n>8192)throw new InvalidDataException("Package too large.");output.Write(buffer,0,n);}
        var bytes=output.ToArray();Verify(id,bytes);return bytes;
    }
}

public partial class MainWindow
{
    private void InstallRepositoryPackage(byte[] bytes)
    {
        switch(RepositoryExtensionPackages.Id(bytes))
        {
            case RepositoryExtensionPackages.AudioId:
                var audio=RepositoryExtensionPackages.Audio(bytes);
                if(!mixerState.Installed){AudioMixerExtensionStore.Save(audio);mixerState=audio;mixerStateInvalid=false;LoadMixerControls();}
                break;
            case RepositoryExtensionPackages.TrackerId:
                var tracker=RepositoryExtensionPackages.Tracker(bytes);
                // Upgrades change the package configuration only, never the user's stats, provider or shortcut.
                if(!trackerState.Installed||tracker.Widget!=null)
                {
                    var next=trackerState.Installed?trackerState with {Widget=tracker.Widget}:tracker;
                    ValorantTrackerStore.Save(next);trackerState=next;LoadTrackerControls();
                }
                break;
            case RepositoryExtensionPackages.BrowserId:
                RepositoryExtensionPackages.Verify(RepositoryExtensionPackages.BrowserId,bytes);
                if(!BrowserSourceInstalled)SaveBrowserExtension(new BrowserSourcePreferences(Installed:true));
                break;
            case "sys32.video-enhancement":VideoEnhancementStore.Install(bytes,false);break;
            default:throw new InvalidDataException("Unsupported extension.");
        }
    }
    private async Task InstallFromRepository(string id)
    {
        if(!ExtensionIdle||gainBusy)return;
        enhancementStoreBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        try
        {
            using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var bytes=await RepositoryExtensionPackages.Download(id,ct.Token);
            InstallRepositoryPackage(bytes);
            ExtensionCatalogStatus.Text="Verified package installed. Open Installed extensions.";
            RefreshEnhancement();
        }
        catch{ExtensionCatalogStatus.Text="Store package unavailable or verification failed. Download the official JSON from the private SYS32-Extensions repository, then use Manual integration.";}
        finally{enhancementStoreBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy&&youtubeOperation==null;RefreshWorkflow();}
    }
}

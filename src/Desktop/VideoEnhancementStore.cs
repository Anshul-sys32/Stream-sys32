using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

internal sealed record VideoEnhancement(int Scale,float Sharpen,float Brightness,float Contrast,float Saturation)
{
    internal static VideoEnhancement Defaults=>new(1,.25f,0,1,1);
}
internal static class VideoEnhancementStore
{
    internal const string Url="https://raw.githubusercontent.com/Anshul-sys32/SYS32-Extensions/main/packages/video-enhancement-1.0.0.json";
    private const string Hash="96b7c807c7af44ee4352e671d4eb7a57342125a548ac9821693608458d5dc754";
    private static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","video-enhancement");
    private static string Package=>Path.Combine(Root,"package.json");
    private static string Preferences=>Path.Combine(Root,"settings.json");
    private static byte[] Read(string path){using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);if(s.Length is <2 or >8192)throw new InvalidDataException("Invalid package size.");var b=new byte[(int)s.Length];s.ReadExactly(b);return b;}
    private static VideoEnhancement Parse(byte[] bytes)
    {
        if(bytes.Length is <2 or >8192)throw new InvalidDataException("Invalid package size.");
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=3});var p=doc.RootElement;
        if(p.ValueKind!=JsonValueKind.Object||p.EnumerateObject().Count()!=8||p.GetProperty("id").GetString()!="sys32.video-enhancement"||p.GetProperty("version").GetString()!="1.0.0"||p.GetProperty("schema").GetInt32()!=1)throw new InvalidDataException("Unsupported extension schema or version.");
        var result=new VideoEnhancement(p.GetProperty("scale").GetInt32(),p.GetProperty("sharpen").GetSingle(),p.GetProperty("brightness").GetSingle(),p.GetProperty("contrast").GetSingle(),p.GetProperty("saturation").GetSingle());
        Validate(result);return result;
    }
    private static void Validate(VideoEnhancement p)
    {
        if(p.Scale is <0 or >1||!float.IsFinite(p.Sharpen+p.Brightness+p.Contrast+p.Saturation)||p.Sharpen is <0 or >1||p.Brightness is < -.5f or > .5f||p.Contrast is < .5f or >1.5f||p.Saturation is < .5f or >1.5f)throw new InvalidDataException("Filter values out of range.");
    }
    private static void WriteAtomic(string path,byte[] data)
    {
        Directory.CreateDirectory(Root);var tmp=Path.Combine(Root,Guid.NewGuid().ToString("N")+".tmp");
        try{File.WriteAllBytes(tmp,data);File.Move(tmp,path,true);}finally{try{File.Delete(tmp);}catch{}}
    }
    internal static VideoEnhancement Install(byte[] bytes,bool official)
    {
        if(official&&!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Store checksum mismatch.");
        var p=Parse(bytes);WriteAtomic(Package,bytes);Save(p,false);return p;
    }
    internal static VideoEnhancement Import(string path)=>Install(Read(path),false);
    internal static async Task<byte[]> Download(CancellationToken ct)
    {
        using var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false};
        using var client=new HttpClient(handler);using var response=await client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!response.IsSuccessStatusCode)throw new IOException("Store package unavailable. Private repository testing requires manual integration.");
        if(response.Content.Headers.ContentLength is >8192)throw new InvalidDataException("Package too large.");
        await using var input=await response.Content.ReadAsStreamAsync(ct);using var output=new MemoryStream();var buffer=new byte[1024];
        int n;while((n=await input.ReadAsync(buffer,ct))>0){if(output.Length+n>8192)throw new InvalidDataException("Package too large.");output.Write(buffer,0,n);}
        return output.ToArray();
    }
    private sealed record PreferencesFile(VideoEnhancement Filter,bool Enabled);
    internal static (VideoEnhancement Filter,bool Enabled)? Installed()
    {
        if(!File.Exists(Package))return null;var initial=Parse(Read(Package));
        if(!File.Exists(Preferences))return(initial,false);
        var p=JsonSerializer.Deserialize<PreferencesFile>(Read(Preferences))??throw new InvalidDataException("Invalid extension preferences.");Validate(p.Filter);return(p.Filter,p.Enabled);
    }
    internal static VideoEnhancement? Active(){var p=Installed();return p.HasValue&&p.Value.Enabled?p.Value.Filter:null;}
    internal static void Save(VideoEnhancement p,bool enabled){Validate(p);WriteAtomic(Preferences,JsonSerializer.SerializeToUtf8Bytes(new PreferencesFile(p,enabled)));}
    internal static void Remove(){File.Delete(Package);File.Delete(Preferences);}
}

public partial class MainWindow
{
    private bool enhancementStoreBusy;
    private bool ExtensionIdle=>session==null&&Config.IsEnabled&&!captureProbeBusy&&!pairingBusy&&!enhancementStoreBusy;
    private void OpenExtensionStore(object sender,RoutedEventArgs e){if(!ExtensionIdle)return;RefreshEnhancement();NavigateCard(Config.Items.IndexOf(ExtensionStorePage));}
    private void OpenStoreCatalog(object sender,RoutedEventArgs e){if(!ExtensionIdle)return;NavigateCard(Config.Items.IndexOf(ExtensionCatalogPage));}
    private void OpenInstalledEnhancement(object sender,RoutedEventArgs e){if(!ExtensionIdle)return;RefreshEnhancement();NavigateCard(Config.Items.IndexOf(InstalledEnhancementPage));}
    private void OpenExtensionRepository(object sender,RoutedEventArgs e)=>OpenFixedUrl("https://github.com/Anshul-sys32/SYS32-Extensions");
    private void RefreshEnhancement()
    {
        try{
            var p=VideoEnhancementStore.Installed();EnhancementControls.IsEnabled=p.HasValue;
            ExtensionHomeStatus.Text=EnhancementStatus.Text=p.HasValue?"Installed · Video Enhancement 1.0.0":"No optional extension installed.";
            if(p.HasValue){LoadEnhancement(p.Value.Filter);EnhancementEnabled.IsChecked=p.Value.Enabled;}
        }catch{EnhancementControls.IsEnabled=true;EnhancementEnabled.IsChecked=false;EnhancementStatus.Text=ExtensionHomeStatus.Text="Invalid package or settings. Reimport or uninstall.";}
    }
    private void LoadEnhancement(VideoEnhancement p){EnhancementScaling.SelectedIndex=p.Scale;EnhancementSharp.Value=p.Sharpen*100;EnhancementBrightness.Value=p.Brightness*100;EnhancementContrast.Value=p.Contrast*100;EnhancementSaturation.Value=p.Saturation*100;}
    private void ResetEnhancement(object sender,RoutedEventArgs e){if(ExtensionIdle)LoadEnhancement(VideoEnhancement.Defaults);}
    private void SaveEnhancement(object sender,RoutedEventArgs e)
    {
        if(!ExtensionIdle)return;
        try{if(VideoEnhancementStore.Installed()==null)throw new InvalidDataException("Install a package first.");
            VideoEnhancementStore.Save(new(EnhancementScaling.SelectedIndex,(float)EnhancementSharp.Value/100,(float)EnhancementBrightness.Value/100,(float)EnhancementContrast.Value/100,(float)EnhancementSaturation.Value/100),EnhancementEnabled.IsChecked==true);
            EnhancementStatus.Text="Saved for next native session.";
        }catch{EnhancementStatus.Text="Could not save extension settings. Reimport the package.";}
    }
    private void RemoveEnhancement(object sender,RoutedEventArgs e){if(!ExtensionIdle)return;try{VideoEnhancementStore.Remove();RefreshEnhancement();}catch{EnhancementStatus.Text="Could not remove extension.";}}
    private void ImportVideoEnhancement(object sender,RoutedEventArgs e)
    {
        if(!ExtensionIdle)return;
        var picker=new OpenFileDialog{Title="Import Video Enhancement package",Filter="SYS32 extension JSON (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true)return;
        try{VideoEnhancementStore.Import(picker.FileName);RefreshEnhancement();NavigateCard(Config.Items.IndexOf(InstalledEnhancementPage));}
        catch{ExtensionHomeStatus.Text="Import rejected: invalid or unsupported extension package.";}
    }
    private async void DownloadVideoEnhancement(object sender,RoutedEventArgs e)
    {
        if(!ExtensionIdle)return;
        enhancementStoreBusy=true;DownloadEnhancementButton.IsEnabled=false;Config.IsEnabled=false;StartButton.IsEnabled=false;
        try{using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(20));var bytes=await VideoEnhancementStore.Download(ct.Token);
            VideoEnhancementStore.Install(bytes,true);ExtensionCatalogStatus.Text="Installed. Enable and adjust under Installed extensions.";RefreshEnhancement();}
        catch{ExtensionCatalogStatus.Text="Store download unavailable or verification failed. For private testing, download the official JSON in your browser and use Manual integration.";}
        finally{enhancementStoreBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy&&youtubeOperation==null;DownloadEnhancementButton.IsEnabled=true;RefreshWorkflow();}
    }
}

internal sealed partial class NativeEngineModule
{
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate int VideoFilterCall(IntPtr capture,int scale,float sharpen,float brightness,float contrast,float saturation);
}

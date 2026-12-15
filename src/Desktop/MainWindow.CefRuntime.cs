using System.IO;
using System.Windows;

namespace StreamSys32.Desktop;
public partial class MainWindow
{
    private async void InstallCefRuntime(object sender,RoutedEventArgs e)
    {
        if(!BrowserExtensionIdle||monitoring||CefBrowserRuntime.Installed)return;
        if(MessageBox.Show(this,"Download the optional sandboxed CEF runtime (approximately 195 MB)? It is stored separately from the main app and shared across updates.","Install CEF",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        enhancementStoreBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        string work=Path.Combine(CefBrowserRuntime.Root,"install-"+Guid.NewGuid().ToString("N"));
        try
        {
            CefBrowserRuntime.AssertNoLinks(CefBrowserRuntime.Root);Directory.CreateDirectory(work);
            using var ct=new CancellationTokenSource(TimeSpan.FromMinutes(15));
            using var sums=await UpdateGet(CefBrowserRuntime.BaseUrl+CefBrowserRuntime.Checksums,ct.Token);
            string text=await ReadUpdateText(sums,65536,ct.Token);
            var lines=text.Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>x.Length>66&&x[66..]==CefBrowserRuntime.Archive&&x[..64].All(Uri.IsHexDigit)&&x[64]==' '&&x[65] is ' ' or '*').ToArray();
            if(lines.Length!=1)throw new IOException("Missing runtime checksum.");
            string archive=Path.Combine(work,CefBrowserRuntime.Archive);
            using var response=await UpdateGet(CefBrowserRuntime.BaseUrl+CefBrowserRuntime.Archive,ct.Token);
            response.EnsureSuccessStatusCode();
            const long maximum=512L*1024*1024;
            if(response.Content.Headers.ContentLength is >maximum)throw new IOException();
            await using(var input=await response.Content.ReadAsStreamAsync(ct.Token))
            await using(var output=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            {
                byte[] buffer=new byte[65536];int n;long count=0;
                while((n=await input.ReadAsync(buffer,ct.Token))>0){count+=n;if(count>maximum)throw new IOException();await output.WriteAsync(buffer.AsMemory(0,n),ct.Token);BrowserExtensionStatus.Text=$"Downloading CEF: {count/(1024d*1024):0} MB";}
                if(response.Content.Headers.ContentLength is long size&&size!=count)throw new IOException();
            }
            BrowserExtensionStatus.Text="Verifying and installing CEF runtime…";
            string stage=Path.Combine(work,"stage");
            await Task.Run(()=>CefBrowserRuntime.Extract(archive,stage,lines[0][..64],ct.Token),ct.Token);
            if(Directory.Exists(CefBrowserRuntime.Runtime))throw new IOException("Remove incomplete runtime first.");
            Directory.Move(stage,CefBrowserRuntime.Runtime);
            // Remove only the superseded owned CEF runtime after successful replacement.
            try{var old=Path.Combine(CefBrowserRuntime.Root,"cef-runtime-v0.2.0");CefBrowserRuntime.AssertNoLinks(old);if(Directory.Exists(old)&&File.Exists(Path.Combine(old,"verified-install")))Directory.Delete(old,true);}catch{}
            SaveBrowserExtension(browserExtension with {BrowserMode="Automatic"});
            BrowserExtensionStatus.Text="CEF installed. Tracker.gg uses CEF in Automatic mode.";
        }
        catch{BrowserExtensionStatus.Text="CEF download or verification failed. No unverified runtime was installed.";}
        finally{try{Directory.Delete(work,true);}catch{} enhancementStoreBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&!pairingBusy&&!captureProbeBusy&&youtubeOperation==null;RefreshBrowserAvailability();RefreshWorkflow();}
    }
    private void RemoveCefRuntime(object sender,RoutedEventArgs e)
    {
        if(!BrowserExtensionIdle||monitoring)return;
        if(MessageBox.Show(this,"Remove the optional CEF runtime? Your saved scenes and extension settings remain.","Remove CEF",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        try{CefBrowserRuntime.AssertNoLinks(CefBrowserRuntime.Runtime);if(Directory.Exists(CefBrowserRuntime.Runtime))Directory.Delete(CefBrowserRuntime.Runtime,true);BrowserExtensionStatus.Text="CEF removed.";}
        catch{BrowserExtensionStatus.Text="CEF runtime is busy or could not be removed.";}
        RefreshBrowserAvailability();
    }
}

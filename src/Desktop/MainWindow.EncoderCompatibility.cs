using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private string? resolvedEngine;
    private string? resolvedEncoder;
    private bool resolvedInputQueue;
    private sealed record CompatibilityPackage(string Version,string Sha256);
    // Pinned Windows x64 static full builds and archive hashes from Microsoft's
    // winget-pkgs Gyan.FFmpeg installer manifests, not mutable latest URLs.
    private static readonly CompatibilityPackage[] CompatibilityPackages={
        new("8.0.1","467CDE100A47ED4B03A897988AEB4A296890C1E2B2D2864204657D002BC5FB90"),
        new("7.1.1","D760E1B3574402ED18B4865851F87D87E73965A982E6453212DF8621FED1C508")
    };
    private static string CompatibilityRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","engines");
    private static string InstalledCompatibility(CompatibilityPackage package)=>Path.Combine(CompatibilityRoot,package.Version,"ffmpeg.exe");
    private string[] EngineCandidates()
    {
        var configured=Ffmpeg.Text.Trim();
        bool automatic=configured.Length==0||configured.Equals("ffmpeg",StringComparison.OrdinalIgnoreCase)||configured.Equals("ffmpeg.exe",StringComparison.OrdinalIgnoreCase);
        var candidates=new List<string>();
        void Add(string? path)
        {
            if(string.IsNullOrWhiteSpace(path))return;
            try
            {
                if(!Path.IsPathFullyQualified(path))return;
                var full=Path.GetFullPath(path);
                if(File.Exists(full)&&!candidates.Contains(full,StringComparer.OrdinalIgnoreCase))candidates.Add(full);
            }
            catch{}
        }
        if(!automatic){try{Add(Path.GetFullPath(configured));}catch{}return candidates.ToArray();}
        Add(Path.Combine(AppContext.BaseDirectory,"ffmpeg.exe"));
        Add(Path.Combine(AppContext.BaseDirectory,"ffmpeg","bin","ffmpeg.exe"));
        foreach(var folder in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries))
        {
            try{var f=folder.Trim().Trim('"');if(Path.IsPathFullyQualified(f))Add(Path.Combine(f,"ffmpeg.exe"));}catch{}
        }
        foreach(var package in CompatibilityPackages)Add(InstalledCompatibility(package));
        return candidates.Take(8).ToArray();
    }
    private string ActualEncoder()=>resolvedEncoder??ComboText(Encoder);
    private void ResetEngineSelection(){resolvedEngine=null;resolvedEncoder=null;resolvedInputQueue=false;}
    private async void InstallCompatibilityEngine(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        if(sender is not Button button)return;
        var package=CompatibilityPackages.FirstOrDefault(p=>p.Version==button.Tag?.ToString());
        if(package==null)return;
        await InstallCompatibilityPackageAsync(package);
    }
    internal async Task PrepareInstallerMediaAsync()
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null||EnableNativeFull.IsChecked==true||EngineCandidates().Length!=0)return;
        var configured=Ffmpeg.Text.Trim();
        if(configured.Length!=0&&!configured.Equals("ffmpeg",StringComparison.OrdinalIgnoreCase)&&!configured.Equals("ffmpeg.exe",StringComparison.OrdinalIgnoreCase))return; // Keep an explicitly selected engine path.
        await InstallCompatibilityPackageAsync(CompatibilityPackages[0]);
    }
    private async Task InstallCompatibilityPackageAsync(CompatibilityPackage package)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null||!Config.IsEnabled)return;
        if(MessageBox.Show(this,$"Download FFmpeg {package.Version} from Gyan's pinned GitHub release (large download, SHA-256 checked)? It is an older compatibility build and may lack recent security fixes. Prefer a current compatible engine; no drivers or system PATH will be changed. Only use trusted media.","Install compatibility engine",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        string stage=Path.Combine(CompatibilityRoot,"download-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stage);
            string zip=Path.Combine(stage,"archive.zip");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
            using var http=new HttpClient{Timeout=Timeout.InfiniteTimeSpan};
            string url=$"https://github.com/GyanD/codexffmpeg/releases/download/{package.Version}/ffmpeg-{package.Version}-full_build.zip";
            using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            response.EnsureSuccessStatusCode();
            const long max=400L*1024*1024;
            if(response.Content.Headers.ContentLength>max)throw new IOException("Archive too large.");
            await using(var source=await response.Content.ReadAsStreamAsync(timeout.Token))
            await using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            {
                byte[] buffer=new byte[65536];long total=0,last=0;
                while(true)
                {
                    int n=await source.ReadAsync(buffer.AsMemory(),timeout.Token);if(n==0)break;
                    total+=n;if(total>max)throw new IOException("Archive too large.");
                    await output.WriteAsync(buffer.AsMemory(0,n),timeout.Token);
                    if(total-last>=4*1024*1024){last=total;EngineStatus.Text=$"Downloading compatibility engine… {total/1048576} MiB";}
                }
            }
            EngineStatus.Text="Verifying archive SHA-256…";
            await using(var input=File.OpenRead(zip))
            {
                string hash=Convert.ToHexString(await SHA256.HashDataAsync(input,timeout.Token));
                if(!hash.Equals(package.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Archive checksum mismatch.");
            }
            string temporary=Path.Combine(stage,"ffmpeg.exe");
            using(var archive=ZipFile.OpenRead(zip))
            {
                string expected=$"ffmpeg-{package.Version}-full_build/bin/ffmpeg.exe";
                var entry=archive.GetEntry(expected)??throw new IOException("Expected executable missing.");
                if(entry.Length<=0||entry.Length>max)throw new IOException("Invalid executable size.");
                entry.ExtractToFile(temporary);
            }
            string destination=InstalledCompatibility(package);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(temporary,destination,true);
            Ffmpeg.Text="ffmpeg";ResetEngineSelection();
            EngineStatus.Text=$"Installed FFmpeg {package.Version}. Testing available encoders…";
            await CheckEncoderAsync();
        }
        catch(Exception){EngineStatus.Text="Compatibility engine install failed or was canceled. Existing engines were not replaced unless the verified install completed.";}
        finally{try{Directory.Delete(stage,true);}catch{}captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&!pairingBusy&&youtubeOperation==null;}
    }
}

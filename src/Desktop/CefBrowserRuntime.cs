using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

// Optional, versioned runtime. No CEF binaries are duplicated in the core installer.
internal static class CefBrowserRuntime
{
    internal const string Tag="cef-runtime-v0.2.1", Archive="SYS32-CEF-Runtime-windows-x64.zip", Checksums="CEF-RUNTIME-SHA256SUMS.txt";
    internal const string BaseUrl="https://github.com/Anshul-sys32/Stream-sys32/releases/download/"+Tag+"/";
    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","browser-source","cef-runtime");
    internal static string Runtime=>Path.Combine(Root,Tag);
    internal static string Exe=>Path.Combine(Runtime,"Sys32CefProbe.exe");
    internal static bool Installed=>File.Exists(Exe)&&File.Exists(Path.Combine(Runtime,"Sys32CefProbe.dll"))&&File.Exists(Path.Combine(Runtime,"libcef.dll"))&&File.Exists(Path.Combine(Runtime,"verified-install"));
    internal static bool IsTracker(BrowserSceneSource source)=>Uri.TryCreate(source.Url,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.IsDefaultPort&&string.IsNullOrEmpty(uri.UserInfo)&&uri.Host is ("tracker.gg" or "www.tracker.gg")&&uri.AbsolutePath.StartsWith("/overlays/overlay/",StringComparison.Ordinal)&&uri.AbsolutePath.Length>18;
    internal static bool Select(BrowserSceneSource source,string mode)=>IsTracker(source)&&(mode=="Automatic"||mode=="CEF (Tracker.gg)");
    internal static void AssertNoLinks(string path)
    {
        for(string? p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p))
            if((File.Exists(p)||Directory.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked runtime path.");
    }
    internal static void Extract(string archive,string stage,string hash,CancellationToken ct)
    {
        using(var input=File.OpenRead(archive))
            if(!Convert.ToHexString(SHA256.HashData(input)).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("CEF checksum mismatch.");
        Directory.CreateDirectory(stage);AssertNoLinks(stage);
        using var zip=ZipFile.OpenRead(archive);
        if(zip.Entries.Count is <5 or >4096)throw new InvalidDataException("CEF archive file count.");
        long total=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name=entry.FullName;
            if(name.EndsWith('/'))continue;
            if(name.Length>220||name.Split('/').Any(p=>p.Length==0||p is "." or ".."||p.EndsWith('.')||!p.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.')||p.Split('.')[0].ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"||System.Text.RegularExpressions.Regex.IsMatch(p,@"^(COM|LPT)[0-9](\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))||!seen.Add(name))throw new InvalidDataException("Invalid runtime entry.");
            if((entry.ExternalAttributes>>16&0xF000)==0xA000||entry.Length<0||entry.Length>1024L*1024*1024-total)throw new InvalidDataException("Runtime archive exceeds budget.");
            total+=entry.Length;
            var dest=Path.GetFullPath(Path.Combine(stage,name.Replace('/',Path.DirectorySeparatorChar)));
            if(!dest.StartsWith(Path.GetFullPath(stage)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Invalid runtime path.");
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);AssertNoLinks(dest);
            using var src=entry.Open();using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            byte[] buffer=new byte[65536];long count=0;int n;
            while((n=src.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();count+=n;if(count>entry.Length)throw new InvalidDataException();output.Write(buffer,0,n);}
            if(count!=entry.Length)throw new InvalidDataException();
        }
        foreach(var required in new[]{"Sys32CefProbe.exe","Sys32CefProbe.dll","libcef.dll","chrome_elf.dll","CEF-LICENSE.txt","FIXTURE-RESULT.txt"})
            if(!File.Exists(Path.Combine(stage,required)))throw new InvalidDataException("Incomplete CEF runtime.");
        if(!File.ReadAllLines(Path.Combine(stage,"FIXTURE-RESULT.txt")).Contains("result=rendered"))throw new InvalidDataException("CEF fixture not verified.");
        using var acl=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"icacls.exe")){UseShellExecute=false,CreateNoWindow=true,ArgumentList={stage,"/grant","*S-1-15-2-2:(OI)(CI)(RX)"}})??throw new IOException();
        if(!acl.WaitForExit(30000)){acl.Kill();throw new IOException("CEF sandbox ACL timed out.");}
        if(acl.ExitCode!=0)throw new IOException("CEF sandbox ACL failed.");
        File.WriteAllText(Path.Combine(stage,"verified-install"),Tag+"\n"+hash);
    }
    internal static async Task Capture(BrowserSceneSource source,Action<BitmapSource?> publish,Action<string> status,Func<bool> reload,CancellationToken ct)
    {
        if(!Installed){status("CEF runtime not installed. Install it in Browser Source settings; Tracker layer is transparent.");return;}
        string work=Path.Combine(Path.GetTempPath(),"SYS32-CEF-live-"+Guid.NewGuid().ToString("N"));
        Process? proc=null;
        try
        {
            AssertNoLinks(Runtime);Directory.CreateDirectory(work);
            File.WriteAllText(Path.Combine(work,"url.txt"),source.Url,new System.Text.UTF8Encoding(false));
            var info=new ProcessStartInfo(Exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Runtime};
            info.ArgumentList.Add("--tracker-probe");info.ArgumentList.Add("--live");
            info.Environment["SYS32_CEF_PROBE_WORKSPACE"]=work;
            info.Environment["SYS32_CEF_PARENT"]=Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment["SYS32_CEF_WIDTH"]=source.ViewportWidth.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment["SYS32_CEF_HEIGHT"]=source.ViewportHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment["SYS32_CEF_FPS"]=source.RefreshFps.ToString(System.Globalization.CultureInfo.InvariantCulture);
            proc=Process.Start(info)??throw new IOException();
            status("CEF Tracker overlay loading (isolated sandbox).");
            var statePath=Path.Combine(work,"live-state.txt");var framePath=Path.Combine(work,"live-frame.bgra");
            var start=Stopwatch.StartNew();DateTime last=DateTime.MinValue;byte[]? previous=null;bool ready=false;bool diagnosticReported=false;
            void ReportDiagnostics(){
                try{
                    using var f=new FileStream(Path.Combine(work,"live-diagnostics.txt"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(f.Length>16384)return;
                    using var reader=new StreamReader(f);
                    foreach(var line in reader.ReadToEnd().Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>x.Length is >0 and <300).Take(60))
                        if(System.Text.RegularExpressions.Regex.IsMatch(line,@"^(allowed_host|blocked_host)=[a-z0-9.-]+ count=[0-9]+$|^blocked_method=(POST|OPTIONS|OTHER) [a-z0-9.-]+ count=[0-9]+$|^(resource_failures|resource_http_errors|console_errors)=[0-9]+$"))
                            status("CEF diagnostic: "+line);
                }catch(IOException){}
            }
            while(!ct.IsCancellationRequested&&!reload()&&!proc.HasExited)
            {
                string state="";
                try{using var f=new FileStream(statePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);if(f.Length<=256){using var reader=new StreamReader(f);state=reader.ReadToEnd();}}catch(IOException){}
                if(state.StartsWith("http=",StringComparison.Ordinal)||state=="no-visible-content"){status("CEF overlay unavailable ("+state+"); reload explicitly.");ReportDiagnostics();break;}
                if(state=="ready"&&DateTime.UtcNow-File.GetLastWriteTimeUtc(statePath)<TimeSpan.FromSeconds(8))
                {
                    try
                    {
                        var stamp=File.GetLastWriteTimeUtc(framePath);
                        if(stamp!=last||!ready)
                        {
                            using var f=new FileStream(framePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                            int length=checked(source.ViewportWidth*source.ViewportHeight*4);
                            if(f.Length!=length)throw new IOException();
                            var data=new byte[length];f.ReadExactly(data);
                            if(previous==null||!data.AsSpan().SequenceEqual(previous)||!ready)
                            {
                                var bitmap=BitmapSource.Create(source.ViewportWidth,source.ViewportHeight,96,96,PixelFormats.Pbgra32,null,data,source.ViewportWidth*4);
                                bitmap.Freeze();publish(bitmap);previous=data;
                            }
                            last=stamp;if(!ready)status("CEF Tracker overlay ready.");ready=true;
                        }
                    }catch(IOException){publish(null);ready=false;}
                }
                else{
                    if(ready){publish(null);ready=false;status("CEF Tracker waiting for visible widget; overlay hidden.");}
                    if(start.Elapsed>TimeSpan.FromSeconds(20)&&!diagnosticReported){ReportDiagnostics();diagnosticReported=true;}
                    if(start.Elapsed>TimeSpan.FromSeconds(60)&&state!="loading"){status("CEF frame heartbeat unavailable; reload explicitly.");ReportDiagnostics();break;}
                }
                await Task.Delay(1000/source.RefreshFps,ct);
            }
            if(!ct.IsCancellationRequested&&!reload()&&proc.HasExited)
            {
                string end="";try{end=File.ReadAllText(statePath);}catch(IOException){}
                status(end.StartsWith("http=",StringComparison.Ordinal)?"CEF provider navigation failed; layer transparent. Reload explicitly.":"CEF renderer stopped; layer transparent. Reload explicitly.");ReportDiagnostics();
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception){if(!ct.IsCancellationRequested)status("CEF renderer unavailable; layer transparent. Check runtime installation and reload.");}
        finally
        {
            publish(null);
            bool stopped=true;
            if(proc!=null)
            {
                try{File.WriteAllText(Path.Combine(work,"stop"),"stop");if(!proc.HasExited&&!await Task.Run(()=>proc.WaitForExit(10000))){proc.Kill(true);await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}}catch{}
                try{stopped=proc.HasExited;}catch{stopped=false;}
                proc.Dispose();
            }
            if(stopped)try{Directory.Delete(work,true);}catch{}
        }
    }
}

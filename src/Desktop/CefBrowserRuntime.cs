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
    // The SDK and renderer versions are independent. Keep this base until an
    // actual CEF SDK upgrade; ship only a small client DLL in desktop releases.
    internal const string Tag="cef-runtime-v0.3.1", BaseTag="cef-sdk-158.0.6-windows-x64", SdkFolder="cef-sdk-158.0.6";
    internal const string Archive="SYS32-CEF-SDK-windows-x64.zip", Checksums="CEF-SDK-SHA256SUMS.txt";
    internal const string BaseHash="4cb629f9709856fba5e4f290f17196ea3aa57bffa751c213a51f5a4e2e08845c";
    private const string SdkHash="1DA0B9FE0E915BD41448939F944003D848F8D9E4D15C7D85D7A17CCE656B1A9A";
    private const string OldHash="f64e22f60084a73381699cdbfb4a16f353cfb8bd8144812ebeea627e10bd59ac";
    internal const string BaseUrl="https://github.com/Anshul-sys32/Stream-sys32/releases/download/"+BaseTag+"/";
    private static readonly object ReuseGate=new();
    private static string Client=>Path.Combine(AppContext.BaseDirectory,"cef-client");
    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","browser-source","cef-runtime");
    internal static string Runtime=>Path.Combine(Root,SdkFolder);
    internal static string Exe=>Path.Combine(Runtime,"Sys32CefProbe.exe");
    internal static bool Installed=>IsInstalled(Runtime);
    private static bool IsInstalled(string path)
    {
        try{
            AssertNoLinks(path);
            return File.Exists(Path.Combine(path,"Sys32CefProbe.exe"))&&File.Exists(Path.Combine(path,"Sys32CefProbe.dll"))&&File.Exists(Path.Combine(path,"libcef.dll"))&&
                Owned(path)&&File.ReadAllLines(Path.Combine(path,"verified-install")).FirstOrDefault()==Tag;
        }catch{return false;}
    }
    private static IEnumerable<string> Candidates(string root)=>new[]{SdkFolder,"cef-runtime-v0.2.1","cef-runtime-v0.2.0"}.Distinct(StringComparer.OrdinalIgnoreCase).Select(name=>Path.Combine(root,name));
    internal static bool HasSavedRuntime=>Candidates(Root).Any(Directory.Exists);
    private static bool Owned(string path)
    {
        try{
            AssertNoLinks(path);
            var marker=File.ReadAllLines(Path.Combine(path,"verified-install"));
            return marker.Length==2&&(marker[0].StartsWith("cef-runtime-v",StringComparison.Ordinal)&&ReleaseVersion.TryParse(marker[0]["cef-runtime-v".Length..],out _)&&(marker[1].Equals(BaseHash,StringComparison.OrdinalIgnoreCase)||marker[1].Equals(SdkHash,StringComparison.OrdinalIgnoreCase))||
                marker[0]=="cef-runtime-v0.2.0"&&marker[1].Equals(OldHash,StringComparison.OrdinalIgnoreCase));
        }catch{return false;}
    }
    private static string HashFile(string path)
    {
        AssertNoLinks(path);using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input));
    }
    private static void AtomicCopy(string source,string target)
    {
        AssertNoLinks(target);var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.Copy(source,temp,false);File.Move(temp,target,true);}finally{try{File.Delete(temp);}catch{}}
    }
    private static void ApplyClient(string runtime,string client)
    {
        AssertNoLinks(runtime);AssertNoLinks(client);
        var manifest=Path.Combine(client,"base-sha256.txt");
        if(new FileInfo(manifest).Length>1024*1024)throw new InvalidDataException("Invalid CEF manifest.");
        var entries=File.ReadAllLines(manifest);
        if(entries.Length is <5 or >4096)throw new InvalidDataException("Invalid CEF manifest.");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string line in entries)
        {
            if(line.Length<67||line[64]!=' '||line[65]!=' '||!line[..64].All(Uri.IsHexDigit))throw new InvalidDataException("Invalid CEF checksum.");
            string relative=line[66..];
            if(!seen.Add(relative)||relative.Equals("Sys32CefProbe.dll",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            var file=WindowsUpdatePackage.Resolve(runtime,relative);
            if(!HashFile(file).Equals(line[..64],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Saved CEF SDK differs from the required version.");
        }
        if(!seen.Contains("libcef.dll")||!seen.Contains("Sys32CefProbe.exe")||!seen.Contains("CEF-LICENSE.txt"))throw new InvalidDataException("Incomplete CEF SDK manifest.");
        var dll=Path.Combine(client,"Sys32CefProbe.dll");
        var expected=File.ReadAllText(Path.Combine(client,"client-sha256.txt")).Trim();
        if(!HashFile(dll).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("CEF client checksum mismatch.");
        var target=Path.Combine(runtime,"Sys32CefProbe.dll");
        if(!File.Exists(target)||!HashFile(target).Equals(expected,StringComparison.OrdinalIgnoreCase))AtomicCopy(dll,target);
        var marker=Path.Combine(runtime,"verified-install");
        var temp=marker+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,Tag+"\n"+SdkHash);File.Move(temp,marker,true);}finally{try{File.Delete(temp);}catch{}}
    }
    // Offline migration/update. No downloads, no second SDK copy. A failed
    // validation leaves the cached files in place for explicit repair.
    internal static bool ReuseSaved(string root,string client)
    {
        lock(ReuseGate)
        {
            string target=Path.Combine(root,SdkFolder);
            if(IsInstalled(target))return true;
            foreach(var old in Candidates(root))
            {
                if(!Owned(old))continue;
                try
                {
                    if(old!=target&&Directory.Exists(target))continue;
                    ApplyClient(old,client);
                    if(old!=target)Directory.Move(old,target);
                    return IsInstalled(target);
                }
                catch(IOException){}
                catch(UnauthorizedAccessException){}
                catch(InvalidDataException){}
            }
            return false;
        }
    }
    internal static bool ReuseSaved()=>ReuseSaved(Root,Client);
    internal static void RemoveSaved()
    {
        lock(ReuseGate)
            foreach(var path in Candidates(Root))
                if(Owned(path)){AssertNoLinks(path);Directory.Delete(path,true);}
        if(HasSavedRuntime)throw new IOException("Unverified runtime directory retained.");
    }
    internal static readonly string[] Modes={"Compatibility","Restricted"};
    internal static string NormalizeMode(string? mode)=>mode=="Restricted"?"Restricted":"Compatibility";
    internal static string CooldownsRoot=>Path.Combine(Path.GetDirectoryName(Root)!,"cef-cooldowns");
    internal static string ProfilesRoot=>Path.Combine(Path.GetDirectoryName(Root)!,"cef-profiles");
    private static FileStream ProfileGate(bool exclusive)
    {
        string root=ProfilesRoot;AssertNoLinks(root);Directory.CreateDirectory(root);
        string gate=Path.Combine(root,"storage.lock");AssertNoLinks(gate);
        return new FileStream(gate,FileMode.OpenOrCreate,FileAccess.ReadWrite,exclusive?FileShare.None:FileShare.ReadWrite);
    }
    private static string ProfileKey(BrowserSceneSource source,string mode)
        =>Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            source.Url+"\n"+source.ViewportWidth+"\n"+source.ViewportHeight+"\n"+source.RefreshFps+"\n"+NormalizeMode(mode))));
    private static void CheckTree(string directory)
    {
        AssertNoLinks(directory);
        foreach(var entry in Directory.EnumerateFileSystemEntries(directory)){
            if((File.GetAttributes(entry)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked browser profile.");
            if(Directory.Exists(entry))CheckTree(entry);
        }
    }
    internal static void ClearProfiles()
    {
        using var gate=ProfileGate(true);
        // A crashed desktop may leave its CEF subprocess briefly alive.
        foreach(var process in Process.GetProcessesByName("Sys32CefProbe"))
            using(process){if(!process.HasExited)throw new IOException("Close browser sessions before clearing storage.");}
        var profiles=Directory.EnumerateDirectories(ProfilesRoot).Where(d=>Path.GetFileName(d).Length==64&&Path.GetFileName(d).All(Uri.IsHexDigit)).ToArray();
        foreach(var profile in profiles)CheckTree(profile);
        foreach(var profile in profiles)Directory.Delete(profile,true);
    }
    internal static void AssertNoLinks(string path)
    {
        for(string? p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p))
            if((File.Exists(p)||Directory.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked runtime path.");
    }
    internal static void Extract(string archive,string stage,string hash,CancellationToken ct)
    {
        using(var input=File.OpenRead(archive))
            if(hash.Length!=64||!hash.All(Uri.IsHexDigit)||!Convert.ToHexString(SHA256.HashData(input)).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("CEF checksum mismatch.");
        Directory.CreateDirectory(stage);AssertNoLinks(stage);
        using var zip=ZipFile.OpenRead(archive);
        if(zip.Entries.Count is <5 or >4096)throw new InvalidDataException("CEF archive file count.");
        long total=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expectedNames=File.ReadAllLines(Path.Combine(Client,"base-sha256.txt")).Select(line=>line[66..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name=entry.FullName;
            if(name.EndsWith('/'))continue;
            if(name.Length>220||name.Split('/').Any(p=>p.Length==0||p is "." or ".."||p.EndsWith('.')||!p.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.')||p.Split('.')[0].ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"||System.Text.RegularExpressions.Regex.IsMatch(p,@"^(COM|LPT)[0-9](\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))||!seen.Add(name)||!expectedNames.Contains(name))throw new InvalidDataException("Invalid runtime entry.");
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
        if(!seen.SetEquals(expectedNames))throw new InvalidDataException("Incomplete SDK archive.");
        foreach(var required in new[]{"Sys32CefProbe.exe","libcef.dll","chrome_elf.dll","CEF-LICENSE.txt"})
            if(!File.Exists(Path.Combine(stage,required)))throw new InvalidDataException("Incomplete CEF runtime.");
        // Validate every base file and install the desktop-owned renderer before
        // setting the sandbox's inherited read/execute ACL on the complete tree.
        ApplyClient(stage,Client);
        using var acl=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"icacls.exe")){UseShellExecute=false,CreateNoWindow=true,ArgumentList={stage,"/grant","*S-1-15-2-2:(OI)(CI)(RX)"}})??throw new IOException();
        if(!acl.WaitForExit(30000)){acl.Kill();throw new IOException("CEF sandbox ACL timed out.");}
        if(acl.ExitCode!=0)throw new IOException("CEF sandbox ACL failed.");

    }
    internal static async Task Capture(BrowserSceneSource source,string mode,Action<BitmapSource?> publish,Action<string> status,Func<bool> reload,CancellationToken ct)
    {
        if(!Installed&&!await Task.Run(ReuseSaved,ct)){status("CEF runtime not installed or cached SDK needs repair. Open Browser Source settings; Browser layer is transparent.");return;}
        string work=Path.Combine(Path.GetTempPath(),"SYS32-CEF-live-"+Guid.NewGuid().ToString("N"));
        Process? proc=null;FileStream? storageGate=null,profileLock=null;
        try
        {
            source.Validate();mode=NormalizeMode(mode);
            AssertNoLinks(Runtime);Directory.CreateDirectory(work);
            storageGate=ProfileGate(false);
            string key=ProfileKey(source,mode),lockPath=Path.Combine(ProfilesRoot,key+".lock");
            AssertNoLinks(lockPath);
            profileLock=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            string profile=Path.Combine(ProfilesRoot,key);AssertNoLinks(profile);Directory.CreateDirectory(profile);CheckTree(profile);
            File.WriteAllText(Path.Combine(work,"url.txt"),source.Url,new System.Text.UTF8Encoding(false));
            var info=new ProcessStartInfo(Exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Runtime};
            info.ArgumentList.Add("--overlay-probe");info.ArgumentList.Add("--live");
            info.Environment["SYS32_CEF_MODE"]=mode=="Restricted"?"restricted":"compatibility";
            info.Environment["SYS32_CEF_PROFILE"]=profile;
            AssertNoLinks(CooldownsRoot);Directory.CreateDirectory(CooldownsRoot);
            info.Environment["SYS32_CEF_COOLDOWNS"]=CooldownsRoot;
            info.Environment["SYS32_CEF_PROBE_WORKSPACE"]=work;
            info.Environment["SYS32_CEF_PARENT"]=Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment["SYS32_CEF_WIDTH"]=source.ViewportWidth.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment["SYS32_CEF_HEIGHT"]=source.ViewportHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment["SYS32_CEF_FPS"]=source.RefreshFps.ToString(System.Globalization.CultureInfo.InvariantCulture);
            proc=Process.Start(info)??throw new IOException();
            status("CEF overlay loading ("+mode+" mode, isolated disk-backed storage).");
            var statePath=Path.Combine(work,"live-state.txt");var framePath=Path.Combine(work,"live-frame.bgra");
            var start=Stopwatch.StartNew();DateTime last=DateTime.MinValue;byte[]? previous=null;bool ready=false;bool diagnosticReported=false;bool terminalReported=false;
            bool ReportCooldown(string state){
                const string prefix="rate-limited;until=";
                if(state.StartsWith(prefix,StringComparison.Ordinal)&&long.TryParse(state[prefix.Length..],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out long until)&&until is >0 and <=253402300799L){
                    string when=DateTimeOffset.FromUnixTimeSeconds(until).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz");
                    status("CEF provider HTTP 429. Overlay paused until "+when+". Reload manually after cooldown; saved browser storage retained.");return true;
                }
                if(state=="cooldown-storage-error"){status("CEF cooldown storage unavailable; overlay blocked to avoid repeated provider requests.");return true;}
                return false;
            }
            void ReportDiagnostics(){
                try{
                    using var f=new FileStream(Path.Combine(work,"live-diagnostics.txt"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(f.Length>16384)return;
                    using var reader=new StreamReader(f);
                    foreach(var line in reader.ReadToEnd().Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>x.Length is >0 and <300).Take(60))
                        if(System.Text.RegularExpressions.Regex.IsMatch(line,@"^(allowed_host|blocked_host)=[a-z0-9.-]+ count=[0-9]+$|^blocked_method=(POST|OPTIONS|OTHER) [a-z0-9.-]+ count=[0-9]+$|^http_error_host=[a-z0-9.-]+ status=[0-9]{3} count=[0-9]+$|^(resource_failures|resource_http_errors|console_errors|text_ready)=[0-9]+$"))
                            status("CEF diagnostic: "+line);
                }catch(IOException){}
            }
            while(!ct.IsCancellationRequested&&!reload()&&!proc.HasExited)
            {
                string state="";
                try{using var f=new FileStream(statePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);if(f.Length<=256){using var reader=new StreamReader(f);state=reader.ReadToEnd();}}catch(IOException){}
                if(ReportCooldown(state)){terminalReported=true;ReportDiagnostics();break;}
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
                            last=stamp;if(!ready)status("CEF overlay ready.");ready=true;
                        }
                    }catch(IOException){publish(null);ready=false;}
                }
                else{
                    if(ready){publish(null);ready=false;status("CEF waiting for visible widget; overlay hidden.");}
                    if(start.Elapsed>TimeSpan.FromSeconds(20)&&!diagnosticReported){ReportDiagnostics();diagnosticReported=true;}
                    if(start.Elapsed>TimeSpan.FromSeconds(60)&&(state!="loading"||DateTime.UtcNow-File.GetLastWriteTimeUtc(statePath)>TimeSpan.FromSeconds(8))){status("CEF frame heartbeat unavailable; reload explicitly.");ReportDiagnostics();break;}
                }
                await Task.Delay(1000/source.RefreshFps,ct);
            }
            if(!terminalReported&&!ct.IsCancellationRequested&&!reload()&&proc.HasExited)
            {
                string end="";try{end=File.ReadAllText(statePath);}catch(IOException){}
                if(!ReportCooldown(end))status(end.StartsWith("http=",StringComparison.Ordinal)?"CEF provider navigation failed; layer transparent. Reload explicitly.":"CEF renderer stopped; layer transparent. Reload explicitly.");ReportDiagnostics();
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
            profileLock?.Dispose();storageGate?.Dispose();
        }
    }
}

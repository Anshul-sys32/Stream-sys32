using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class WindowsUpdater
{
    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","updates");
    internal sealed record Plan(string InstallRoot,int ParentPid,long ParentStartTicks,string Version,string Token,string Hash);
    internal sealed record Journal(string[] Replaced,string[] Added,string[] Removed);
    internal static string CurrentVersion=>Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
    internal static string Work(string token)
    {
        if(token.Length!=32||!Guid.TryParseExact(token,"N",out _))throw new InvalidDataException("Invalid update ID.");
        return Path.Combine(Root,token);
    }
    private static string Package(string work)=>Path.Combine(work,WindowsUpdatePackage.ArchiveName);
    private static string Stage(string work)=>Path.Combine(work,"stage");
    private static string Backup(string work)=>Path.Combine(work,"backup");
    private static string Marker(string work)=>Path.Combine(work,"ready");
    private static string JournalPath(string work)=>Path.Combine(work,"journal.json");
    private static string Success(string work)=>Path.Combine(work,"success");
    private static void AssertNoLinks(string path)
    {
        for(string? p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p))
            if((File.Exists(p)||Directory.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Reparse points are not supported by the updater.");
    }
    internal static void ValidateStage(string stage,string version)
    {
        _=WindowsUpdatePackage.ReadManifest(stage);
        var actual=AssemblyName.GetAssemblyName(Path.Combine(stage,"Desktop.dll")).Version?.ToString(3);
        if(actual!=version)throw new InvalidDataException("Package version does not match release tag.");
    }
    internal static void Launch(string token,string version,string hash)
    {
        var work=Work(token);var stage=Stage(work);
        var exe=Environment.ProcessPath??throw new IOException("Missing executable.");
        if(!Path.GetFileName(exe).Equals("Desktop.exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Run the extracted Windows release to update.");
        string install=Path.GetDirectoryName(exe)!;
        AssertNoLinks(install);AssertNoLinks(work);
        if(install.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Cannot update from a staging directory.");
        using var parent=Process.GetCurrentProcess();
        var plan=new Plan(install,parent.Id,parent.StartTime.ToUniversalTime().Ticks,version,token,hash);
        File.WriteAllText(Path.Combine(work,"plan.json"),JsonSerializer.Serialize(plan));
        Start(Path.Combine(stage,"Desktop.exe"),stage,"--apply-update",token).Dispose();
    }
    private static Process Start(string exe,string directory,params string[] args)
    {
        var info=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=directory};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException("Could not start the application.");
    }
    private static void WaitForParent(Plan p)
    {
        Process? parent=null;
        try{parent=Process.GetProcessById(p.ParentPid);}catch(ArgumentException){return;}
        using(parent)
        {
            if(parent.StartTime.ToUniversalTime().Ticks!=p.ParentStartTicks)return;
            var expected=Path.Combine(p.InstallRoot,"Desktop.exe");
            if(!string.Equals(parent.MainModule?.FileName,expected,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Original application identity mismatch.");
            if(!parent.WaitForExit(45000))throw new IOException("The previous application is still running.");
        }
    }
    private static void EnsureNoOtherInstance(string install)
    {
        foreach(var p in Process.GetProcessesByName("Desktop"))
        using(p)
        {
            if(p.Id==Environment.ProcessId)continue;
            try
            {
                if(string.Equals(p.MainModule?.FileName,Path.Combine(install,"Desktop.exe"),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Close other Stream-sys32 instances before installing.");
            }
            catch(System.ComponentModel.Win32Exception){}
            catch(InvalidOperationException){}
        }
    }
    private static void CopyAtomic(string source,string target,string token)
    {
        AssertNoLinks(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temp=target+".ss32-"+token+".tmp";
        try
        {
            File.Copy(source,temp,false);
            File.Move(temp,target,true);
        }
        finally{try{File.Delete(temp);}catch{}}
    }
    private static void Rollback(string work,string install,Journal j,string token)
    {
        foreach(string relative in j.Replaced.Concat(j.Removed))
            CopyAtomic(WindowsUpdatePackage.Resolve(Backup(work),relative),WindowsUpdatePackage.Resolve(install,relative),token);
        foreach(string relative in j.Added)
        {
            string target=WindowsUpdatePackage.Resolve(install,relative);AssertNoLinks(target);
            File.Delete(target);
        }
    }
    internal static int Apply(string token,Action<string>? progress=null)
    {
        string? work=null,install=null;Journal? journal=null;bool modifying=false,parentExited=false;
        Process? next=null;
        try
        {
            work=Work(token);AssertNoLinks(work);
            var planFile=Path.Combine(work,"plan.json");
            if(new FileInfo(planFile).Length>16384)throw new InvalidDataException("Invalid update plan.");
            var p=JsonSerializer.Deserialize<Plan>(File.ReadAllText(planFile))??throw new InvalidDataException("Missing update plan.");
            install=Path.GetFullPath(p.InstallRoot);AssertNoLinks(install);
            if(p.Token!=token||p.Version!=CurrentVersion||!string.Equals(Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar),Stage(work),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update identity mismatch.");
            if(install.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(install,"Desktop.exe")))
                throw new IOException("Invalid installation location.");
            progress?.Invoke("Waiting for Stream-sys32 to close…");
            WaitForParent(p);EnsureNoOtherInstance(install);parentExited=true;
            using var mutex=new System.Threading.Mutex(false,"Local\\Stream-sys32-Update-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(install.ToUpperInvariant()))));
            bool locked=false;
            try{locked=mutex.WaitOne(0);}catch(AbandonedMutexException){locked=true;}
            if(!locked)throw new IOException("Another update is already installing.");
            try
            {
                progress?.Invoke("Verifying package before installation…");
                // Re-verify and extract independently of the running helper's files.
                WindowsUpdatePackage.VerifyHash(Package(work),p.Hash);
                string verified=Path.Combine(work,"verified");
                WindowsUpdatePackage.Extract(Package(work),verified,CancellationToken.None);
                ValidateStage(verified,p.Version);
                var incoming=WindowsUpdatePackage.ReadManifest(verified);
                string[] old=File.Exists(Path.Combine(install,WindowsUpdatePackage.ManifestName))?WindowsUpdatePackage.ReadManifest(install):Array.Empty<string>();
                var obsolete=old.Except(incoming,StringComparer.OrdinalIgnoreCase).Where(f=>File.Exists(WindowsUpdatePackage.Resolve(install,f))).ToArray();
                var replaced=incoming.Where(f=>File.Exists(WindowsUpdatePackage.Resolve(install,f))).ToArray();
                var added=incoming.Except(replaced,StringComparer.OrdinalIgnoreCase).ToArray();
                journal=new Journal(replaced,added,obsolete);
                foreach(var f in incoming.Concat(obsolete))
                {
                    string path=WindowsUpdatePackage.Resolve(install,f);AssertNoLinks(path);
                    if(Directory.Exists(path))throw new IOException("A package path conflicts with a directory.");
                }
                progress?.Invoke("Backing up the current application…");
                foreach(var f in replaced.Concat(obsolete))
                {
                    string source=WindowsUpdatePackage.Resolve(install,f),target=WindowsUpdatePackage.Resolve(Backup(work),f);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,false);
                }
                using(var recovery=new FileStream(JournalPath(work),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    JsonSerializer.Serialize(recovery,journal);
                    recovery.Flush(true);
                }
                modifying=true;
                progress?.Invoke("Installing the verified update…");
                foreach(var f in incoming)CopyAtomic(WindowsUpdatePackage.Resolve(verified,f),WindowsUpdatePackage.Resolve(install,f),token);
                foreach(var f in obsolete)File.Delete(WindowsUpdatePackage.Resolve(install,f));
                ValidateStage(install,p.Version);
                progress?.Invoke("Restarting and checking application startup…");
                next=Start(Path.Combine(install,"Desktop.exe"),install,"--update-ready",token,Environment.ProcessId.ToString());
                var deadline=DateTime.UtcNow.AddSeconds(90);
                while(DateTime.UtcNow<deadline&&!next.HasExited&&!File.Exists(Marker(work)))Thread.Sleep(200);
                if(next.HasExited||!File.Exists(Marker(work)))throw new IOException("Updated application did not start successfully.");
                File.WriteAllText(Success(work),"ok");
                return 0;
            }
            finally{mutex.ReleaseMutex();}
        }
        catch(Exception)
        {
            progress?.Invoke("Update failed. Restoring the previous installation…");
            try
            {
                if(next!=null&&!next.HasExited){next.Kill();next.WaitForExit(10000);if(!next.HasExited)throw new IOException();}
                if(modifying&&work!=null&&install!=null&&journal!=null)Rollback(work,install,journal,token);
                if(parentExited&&install!=null)Start(Path.Combine(install,"Desktop.exe"),install).Dispose();
                Application.Current.Dispatcher.Invoke(()=>MessageBox.Show("Update failed. The previous installation was kept or restored. No AppData settings were removed. Update recovery files remain in the updates folder.","Stream-sys32 update",MessageBoxButton.OK,MessageBoxImage.Warning));
            }
            catch
            {
                Application.Current.Dispatcher.Invoke(()=>MessageBox.Show("Update could not complete or roll back automatically. Do not delete the AppData updates folder; it contains the backup and recovery journal. Re-extract the previous official release if necessary.","Stream-sys32 update recovery",MessageBoxButton.OK,MessageBoxImage.Error));
            }
            return 1;
        }
        finally{next?.Dispose();}
    }
    internal static void Acknowledge(string token,int helperPid)
    {
        string work=Work(token);AssertNoLinks(work);
        var p=JsonSerializer.Deserialize<Plan>(File.ReadAllText(Path.Combine(work,"plan.json")))??throw new InvalidDataException();
        if(p.Token!=token||p.Version!=CurrentVersion||!string.Equals(Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar),p.InstallRoot,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        File.WriteAllText(Marker(work),"ready");
        _=Task.Run(()=>
        {
            try
            {
                try{using var helper=Process.GetProcessById(helperPid);if(!helper.WaitForExit(120000))return;}catch(ArgumentException){}
                if(File.Exists(Success(work))){AssertNoLinks(work);Directory.Delete(work,true);}
            }
            catch{} // A failed cleanup is retried on a later startup.
        });
    }
    internal static void CleanupCompleted()
    {
        try
        {
            if(!Directory.Exists(Root))return;AssertNoLinks(Root);
            foreach(var dir in Directory.EnumerateDirectories(Root))
            {
                var token=Path.GetFileName(dir);
                if(!Guid.TryParseExact(token,"N",out _)||!File.Exists(Success(dir)))continue;
                try{AssertNoLinks(dir);Directory.Delete(dir,true);}catch{}
            }
        }
        catch{}
    }
}

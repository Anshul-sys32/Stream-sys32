using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

internal static class InstalledAppCatalog
{
    internal static AppWindowChoice? FromExecutable(string? value,string? title=null)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        try
        {
            var path=Environment.ExpandEnvironmentVariables(value.Trim());
            if(path.StartsWith('"')){int end=path.IndexOf('"',1);if(end<0)return null;path=path[1..end];}
            else {int end=path.LastIndexOf(".exe",StringComparison.OrdinalIgnoreCase);if(end<0)return null;path=path[..(end+4)];}
            if(!Path.IsPathFullyQualified(path)||!File.Exists(path)||!Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))return null;
            path=Path.GetFullPath(path);
            if(string.Equals(path,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return null;
            var name=string.IsNullOrWhiteSpace(title)?Path.GetFileNameWithoutExtension(path):title;
            return new(null,name!,Path.GetFileName(path),path);
        }
        catch{return null;}
    }
    internal static IReadOnlyList<AppWindowChoice> Discover()
    {
        var result=new Dictionary<string,AppWindowChoice>(StringComparer.OrdinalIgnoreCase);
        void Add(string? value,string? title=null){if(FromExecutable(value,title) is {} item)result.TryAdd(item.Key,item);}
        foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
        {
            try
            {
                using var root=RegistryKey.OpenBaseKey(hive,view);
                using var paths=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if(paths!=null)foreach(var key in paths.GetSubKeyNames().Take(1000)){using var entry=paths.OpenSubKey(key);Add(entry?.GetValue(null) as string);}
                using var uninstall=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if(uninstall!=null)foreach(var key in uninstall.GetSubKeyNames().Take(2000))
                {
                    using var entry=uninstall.OpenSubKey(key);
                    Add(entry?.GetValue("DisplayIcon") as string,entry?.GetValue("DisplayName") as string);
                }
            }
            catch{}
        }
        // Resolve ordinary Start menu shortcuts without launching them. No broad
        // recursive drive scan and no guessing by filename/process title.
        object? shell=null;
        try
        {
            var type=Type.GetTypeFromProgID("WScript.Shell");
            if(type!=null)shell=Activator.CreateInstance(type);
            if(shell!=null)foreach(var folder in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory})
            {
                string path=Environment.GetFolderPath(folder);
                if(!Directory.Exists(path))continue;
                foreach(var link in Directory.EnumerateFiles(path,"*.lnk",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint,MaxRecursionDepth=8}).Take(1500))
                {
                    object? shortcut=null;
                    try{shortcut=((dynamic)shell).CreateShortcut(link);Add((string)((dynamic)shortcut).TargetPath,Path.GetFileNameWithoutExtension(link));}
                    catch{}
                    finally{if(shortcut!=null&&Marshal.IsComObject(shortcut))Marshal.FinalReleaseComObject(shortcut);}
                }
            }
        }
        catch{}
        finally{if(shell!=null&&Marshal.IsComObject(shell))Marshal.FinalReleaseComObject(shell);}
        return result.Values.OrderBy(x=>x.Title,StringComparer.OrdinalIgnoreCase).Take(1500).ToArray();
    }
}

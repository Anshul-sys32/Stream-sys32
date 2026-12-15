using System.IO;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class DefaultBrowserCompatibility
{
    internal sealed record Selection(BrowserFamily Family,string? Executable,string Reason);
    internal static readonly string[] Modes={"Automatic","CEF (Tracker.gg)","Bundled Chromium","Brave","Chrome","Edge","Vivaldi","Opera","OperaGx"};
    internal static Selection Detect(string mode="Automatic")
    {
        if(mode=="Bundled Chromium")return new(BrowserFamily.Unknown,null,"explicit bundled preference");
        if(mode!="Automatic"&&Modes.Contains(mode)&&Enum.TryParse<BrowserFamily>(mode,out var preferred))
        {
            string? path=Resolve(preferred);
            return new(preferred,path,path==null?"selected browser not installed":"saved browser preference");
        }
        var associations=new List<BrowserFamily>();
        foreach(string scheme in new[]{"https","http"})
        {
            try
            {
                using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\"+scheme+@"\UserChoice");
                associations.Add(BrowserCompatibility.Classify(key?.GetValue("ProgId") as string));
            }
            catch{ }
        }
        var installed=new Dictionary<BrowserFamily,string>();
        foreach(var family in new[]{BrowserFamily.Brave,BrowserFamily.Chrome,BrowserFamily.Edge,BrowserFamily.Vivaldi,BrowserFamily.Opera,BrowserFamily.OperaGx})
        {
            string? path=Resolve(family);
            if(path!=null)installed.Add(family,path);
        }
        var selected=BrowserCompatibility.Select(associations,installed.Keys);
        if(installed.TryGetValue(selected,out var executable))
            return new(selected,executable,associations.Contains(selected)?"registered Windows default":"sole installed compatible browser; default association unresolved");
        return new(BrowserFamily.Unknown,null,"no unambiguous supported default; select a browser in Browser Source settings");
    }

    private static string? Resolve(BrowserFamily family)
    {
        // Do not execute arbitrary registry command lines, URL handlers or launchers.
        // Only resolve known Chromium executable names in their conventional install
        // locations or their explicitly registered App Paths (never profile paths).
        (string exe,string[] relative)=family switch
        {
            BrowserFamily.Brave=>("brave.exe",new[]{@"BraveSoftware\Brave-Browser\Application\brave.exe"}),
            BrowserFamily.Chrome=>("chrome.exe",new[]{@"Google\Chrome\Application\chrome.exe"}),
            BrowserFamily.Edge=>("msedge.exe",new[]{@"Microsoft\Edge\Application\msedge.exe"}),
            BrowserFamily.Vivaldi=>("vivaldi.exe",new[]{@"Vivaldi\Application\vivaldi.exe"}),
            BrowserFamily.Opera=>("opera.exe",new[]{@"Programs\Opera\opera.exe",@"Opera\opera.exe"}),
            BrowserFamily.OperaGx=>("opera.exe",new[]{@"Programs\Opera GX\opera.exe",@"Opera GX\opera.exe"}),
            _=>("",Array.Empty<string>())
        };
        if(exe.Length==0)return null;
        bool Valid(string? p)=>!string.IsNullOrWhiteSpace(p)&&Path.IsPathFullyQualified(p)&&
            Path.GetFileName(p).Equals(exe,StringComparison.OrdinalIgnoreCase)&&File.Exists(p);
        foreach(string root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)})
        {
            if(string.IsNullOrWhiteSpace(root))continue;
            foreach(string path in relative)
            {
                string full=Path.Combine(root,path);
                if(Valid(full))return full;
            }
        }
        // Opera and GX share an executable name; avoid accidentally selecting the other.
        if(family is BrowserFamily.Opera or BrowserFamily.OperaGx)return null;
        foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
            foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
                try
                {
                    using var root=RegistryKey.OpenBaseKey(hive,view);
                    using var key=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\"+exe);
                    string? candidate=(key?.GetValue("") as string)?.Trim().Trim('"');
                    if(Valid(candidate))return candidate;
                }
                catch{ }
        return null;
    }
}

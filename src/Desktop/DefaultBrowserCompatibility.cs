using System.IO;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal static class DefaultBrowserCompatibility
{
    internal sealed record Selection(BrowserFamily Family,string? Executable);
    internal static Selection Detect()
    {
        string? association=null;
        try
        {
            foreach(string scheme in new[]{"https","http"})
            {
                using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\"+scheme+@"\UserChoice");
                association=key?.GetValue("ProgId") as string;
                if(!string.IsNullOrWhiteSpace(association))break;
            }
        }
        catch{ }
        var family=BrowserCompatibility.Classify(association);
        return new Selection(family,Resolve(family));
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

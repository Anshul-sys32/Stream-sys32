using System.IO;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

internal static class InstallerRegistration
{
    internal static void RefreshVersion()
    {
        // Portable copies and temporary updater helpers must never alter the installer registration.
        try
        {
            string install=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Stream-sys32");
            string payload=Path.Combine(install,"payload");
            if(!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)),payload,StringComparison.OrdinalIgnoreCase))return;
            using var root=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64);
            using var entry=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Stream-sys32.Windows_is1",true);
            if(entry?.GetValue("InstallLocation") is not string location||!string.Equals(Path.TrimEndingDirectorySeparator(location),install,StringComparison.OrdinalIgnoreCase))return;
            entry.SetValue("DisplayVersion",WindowsUpdater.CurrentVersion,RegistryValueKind.String);
        }
        catch{} // Registry display metadata is best effort, never a condition of application startup.
    }
}

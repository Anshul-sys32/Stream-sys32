using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private static string PreferencePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","preferences.json");
    private sealed record SavedDestination(string Label,string Server,int Format,string Rate,string RemoteIp,bool Enabled);
    private sealed record StudioPreferences(int Version,Dictionary<string,bool> Checks,Dictionary<string,int> Choices,
        Dictionary<string,string> Text,Dictionary<string,double> Sliders,bool Apps,string[] Executables,string? Display,
        string? AdapterLabel,string? GameAdapterLabel,SavedDestination[] Destinations,string? LiveDataPath,string? NativeHash);
    private readonly DispatcherTimer preferenceTimer=new(){Interval=TimeSpan.FromMilliseconds(500)};
    private bool preferencesReady,preferencesDirty,preferencesReadOnly;
    private string? missingDisplay;
    // Explicit allowlist: never enumerate arbitrary UI controls (passwords, OAuth and pairing material are excluded).
    private CheckBox[] PreferenceChecks()=>new[]{UseGpuAppCapture,RequestBorderlessCapture,AppAudioEnabled,PreferGpuPipeline,
        ProviderHealthEnabled,Record,StartMicMuted,PushToTalkEnabled,EnableCamera,AdaptiveRestartEnabled,
        ExperimentalGpuEngine,ExperimentalGamePriority,ExperimentalCameraOffload,
        EnableLiveData,EnableNativeExtension,EnableNativeGpuAudio,EnableNativeFull,EnableNativeAsync,EnableNativeRtmp,EnableNativeWasapi};
    private ComboBox[] PreferenceChoices()=>new[]{NetworkMode,OutputResolution,Encoder,CameraBackground,NativeAudioBackend,NativeAudioAdapter};
    private TextBox[] PreferenceTexts()=>new[]{Bitrate,FpsValue,AudioDevice,MicrophoneDevice,CameraDevice,Ffmpeg,
        AppFpsValue,RecordPath};
    private Slider[] PreferenceSliders()=>new[]{CameraBlurStrength};
    private static bool NativePreference(CheckBox c)=>c.Name.StartsWith("EnableNative",StringComparison.Ordinal);
    private void InitPreferences()
    {
        preferenceTimer.Tick+=(_,_)=>{preferenceTimer.Stop();SavePreferences();};
        LoadPreferences();
        foreach(var c in PreferenceChecks()){c.Checked+=(_,_)=>QueuePreferenceSave();c.Unchecked+=(_,_)=>QueuePreferenceSave();}
        foreach(var c in PreferenceChoices())c.SelectionChanged+=(_,_)=>QueuePreferenceSave();
        foreach(var c in PreferenceTexts())c.TextChanged+=(_,_)=>QueuePreferenceSave();
        foreach(var c in PreferenceSliders())c.ValueChanged+=(_,_)=>QueuePreferenceSave();
        CaptureDisplay.SelectionChanged+=(_,_)=>{if(CaptureDisplay.SelectedItem!=null)missingDisplay=null;QueuePreferenceSave();};
        Adapter.SelectionChanged+=(_,_)=>QueuePreferenceSave();
        GameAdapter.SelectionChanged+=(_,_)=>QueuePreferenceSave();
        preferencesReady=true;
        LoadStudioDockPreferences();
        Closing+=(_,_)=>SaveStudioDockPreferences();
        if(!File.Exists(PreferencePath))QueuePreferenceSave();
        Closing+=(_,_)=>{preferenceTimer.Stop();SavePreferences();};
    }
    private static string StudioDockPath=>Path.Combine(Path.GetDirectoryName(PreferencePath)!,"studio-docks.json");
    private sealed record SavedStudioDocks(double Left,double Right,double LiveLeft,double LiveRight,bool Safe,bool Shorts,bool RightHidden);
    private void LoadStudioDockPreferences()
    {
        try{
            if(!File.Exists(StudioDockPath)||new FileInfo(StudioDockPath).Length>4096)return;
            var d=JsonSerializer.Deserialize<SavedStudioDocks>(File.ReadAllText(StudioDockPath));if(d==null)return;
            static GridLength Width(double value,double fallback)=>new(double.IsFinite(value)&&value>=165&&value<=1200?value:fallback);
            StudioLeftWidth.Width=Width(d.Left,270);StudioRightWidth.Width=Width(d.Right,300);StudioLiveLeftWidth.Width=Width(d.LiveLeft,270);StudioLiveRightWidth.Width=Width(d.LiveRight,300);
            studioSafe=d.Safe;studioShorts=d.Shorts;
            SetStudioRightHidden(d.RightHidden);
            FitStudioDocks();
        }catch{Log("Studio dock preferences unavailable; using default layout.");}
    }
    private void SaveStudioDockPreferences()
    {
        string? temp=null;try{
            Directory.CreateDirectory(Path.GetDirectoryName(StudioDockPath)!);
            temp=StudioDockPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(new SavedStudioDocks(StudioLeftWidth.Width.Value,
                studioRightHidden?studioRightSize:StudioRightWidth.Width.Value,StudioLiveLeftWidth.Width.Value,
                studioRightHidden?studioLiveRightSize:StudioLiveRightWidth.Width.Value,studioSafe,studioShorts,studioRightHidden)));
            File.Move(temp,StudioDockPath,true);temp=null;
        }catch{}finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
    private void QueuePreferenceSave()
    {
        if(!preferencesReady||preferencesReadOnly||session!=null)return;
        preferencesDirty=true;preferenceTimer.Stop();preferenceTimer.Start();
    }
    private void WireDestinationPreferences(DestinationRow row)
    {
        row.Label.TextChanged+=(_,_)=>QueuePreferenceSave();
        row.Server.TextChanged+=(_,_)=>QueuePreferenceSave();
        row.Rate.TextChanged+=(_,_)=>QueuePreferenceSave();
        row.RemoteIp.TextChanged+=(_,_)=>QueuePreferenceSave();
        row.Format.SelectionChanged+=(_,_)=>QueuePreferenceSave();
        row.Enabled.Checked+=(_,_)=>QueuePreferenceSave();
        row.Enabled.Unchecked+=(_,_)=>QueuePreferenceSave();
        QueuePreferenceSave();
    }
    private static bool SafeDestination(string label,string server)
    {
        try
        {
            _=StreamKeyVault.Target(label,server);
            // Store only an application path, never a URL containing a key, query or userinfo.
            var uri=new Uri(server);
            var app=uri.AbsolutePath.Trim('/');
            return app.Length is >0 and <=128&&app.Split('/').Length==1&&app.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.');
        }
        catch{return false;}
    }
    private static string? InstalledNativeHash()
    {
        try{return NativeEngineExtension.Installed()?.Hash;}catch{return null;}
    }
    private void SavePreferences()
    {
        if(!preferencesReady||!preferencesDirty||preferencesReadOnly||session!=null)return;
        string? temp=null;
        try
        {
            var destinations=rows.Where(r=>r.Manage.Visibility!=Visibility.Collapsed&&SafeDestination(r.Label.Text,r.Server.Text))
                .Take(16).Select(r=>new SavedDestination(r.Label.Text.Trim(),r.Server.Text.Trim(),r.Format.SelectedIndex,
                    r.Rate.Text,r.RemoteIp.Text,r.Enabled.IsChecked==true)).ToArray();
            var state=new StudioPreferences(1,PreferenceChecks().ToDictionary(c=>c.Name,c=>c.IsChecked==true),
                PreferenceChoices().ToDictionary(c=>c.Name,c=>c.SelectedIndex),PreferenceTexts().ToDictionary(c=>c.Name,c=>c.Text),
                PreferenceSliders().ToDictionary(c=>c.Name,c=>c.Value),appCaptureSelected,
                SelectedAppWindows().Select(w=>w.Executable).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(128).ToArray(),
                (CaptureDisplay.SelectedItem as DisplayCapture)?.Device??(CaptureDisplay.SelectedItem is string?"*":missingDisplay),
                (Adapter.SelectedItem as AdapterChoice)?.Label,(GameAdapter.SelectedItem as AdapterChoice)?.Label,
                destinations,liveDataPath,PreferenceChecks().Any(c=>NativePreference(c)&&c.IsChecked==true)?InstalledNativeHash():null);
            Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
            temp=PreferencePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(state,new JsonSerializerOptions{WriteIndented=true}));
            if(File.Exists(PreferencePath))File.Replace(temp,PreferencePath,PreferencePath+".bak",true);
            else File.Move(temp,PreferencePath);
            temp=null;preferencesDirty=false;
        }
        catch{Log("Could not save local preferences. Previous settings were kept.");}
        finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
    private void LoadPreferences()
    {
        if(!File.Exists(PreferencePath))return;
        try
        {
            if(new FileInfo(PreferencePath).Length>512*1024)throw new IOException();
            var saved=JsonSerializer.Deserialize<StudioPreferences>(File.ReadAllText(PreferencePath))??throw new IOException();
            if(saved.Version!=1||saved.Checks==null||saved.Choices==null||saved.Text==null||saved.Sliders==null||
                saved.Executables==null||saved.Destinations==null||saved.Executables.Length>128||saved.Destinations.Length>16)
                throw new IOException();
            var nativeHash=InstalledNativeHash();
            bool sameNative=nativeHash!=null&&string.Equals(nativeHash,saved.NativeHash,StringComparison.OrdinalIgnoreCase);
            foreach(var c in PreferenceChoices())
                if(saved.Choices.TryGetValue(c.Name,out int i)&&i>=0&&i<c.Items.Count)c.SelectedIndex=i;
            foreach(var c in PreferenceTexts())
                if(saved.Text.TryGetValue(c.Name,out var value)&&value!=null&&value.Length<=1024&&!value.Any(char.IsControl))
                    c.Text=c==RecordPath&&File.Exists(value)?"":value;
            foreach(var c in PreferenceSliders())
                if(saved.Sliders.TryGetValue(c.Name,out double v)&&double.IsFinite(v))c.Value=Math.Clamp(v,c.Minimum,c.Maximum);
            foreach(var c in PreferenceChecks())
                if(saved.Checks.TryGetValue(c.Name,out bool value))
                    c.IsChecked=value&&(!NativePreference(c)||sameNative&&c.IsEnabled);
            if(saved.Display=="*")CaptureDisplay.SelectedIndex=0;
            else if(!string.IsNullOrEmpty(saved.Display))
            {
                CaptureDisplay.SelectedItem=CaptureDisplay.Items.OfType<DisplayCapture>().FirstOrDefault(d=>d.Device==saved.Display);
                if(CaptureDisplay.SelectedItem==null){missingDisplay=saved.Display;Log("Saved display is unavailable; select a display before streaming.");}
            }
            Adapter.SelectedItem=Adapter.Items.OfType<AdapterChoice>().FirstOrDefault(a=>a.Label==saved.AdapterLabel);
            GameAdapter.SelectedItem=GameAdapter.Items.OfType<AdapterChoice>().FirstOrDefault(a=>a.Label==saved.GameAdapterLabel);
            foreach(var exe in saved.Executables.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                if(InstalledAppCatalog.FromExecutable(exe) is {} app)AddAppChoice(app,true);
            SetAppCaptureMode(saved.Apps);
            foreach(var d in saved.Destinations)
            {
                if(d==null||!SafeDestination(d.Label,d.Server)||d.Format is <0 or >1)continue;
                AddRow(d.Label,d.Server);var row=rows[^1];
                row.Format.SelectedIndex=d.Format;row.Rate.Text=d.Rate is {Length:<=5}?d.Rate:"";
                row.RemoteIp.Text=d.RemoteIp is {Length:<=64}?d.RemoteIp:"";
                // Only restore a key explicitly saved to Windows Credential Manager previously.
                try{row.Key.Password=StreamKeyVault.Load(StreamKeyVault.Target(d.Label,d.Server))??"";}catch{}
                row.Enabled.IsChecked=d.Enabled;
            }
            if(saved.LiveDataPath is {Length:>0 and <=1024} data&&Path.IsPathFullyQualified(data)&&File.Exists(data))
            {liveDataPath=data;LiveDataLabel.Text=Path.GetFileName(data);}
            else if(EnableLiveData.IsChecked==true){EnableLiveData.IsChecked=false;Log("Saved live data file is unavailable; reselect it before use.");}
            Log("Restored local studio preferences.");
        }
        catch
        {
            preferencesReadOnly=true;
            Log("Saved preferences could not be read or use a newer format. File retained; move it aside to reset.");
            MessageBox.Show(this,"Local preferences could not be read or use a newer format. The file and any backup are preserved. Restore a valid backup or move preferences.json aside before reopening to reset.","Stream-sys32 preferences",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private const int StopHotkeyId=0x5353, BreakHotkeyId=0x5354, CameraHotkeyId=0x5355, MicrophoneHotkeyId=0x5356;
    private const uint NoRepeat=0x4000;
    private HwndSource? hotkeySource;
    private readonly HashSet<int> registeredHotkeys=new();
    public sealed record Shortcut(uint Modifiers,int VirtualKey);
    public sealed record ShortcutSettings(Shortcut? Break,Shortcut? Camera,Shortcut? Microphone=null,bool HasMicrophoneSetting=false,int PushToTalkKey=PushToTalkGate.DefaultKey);
    private static readonly Shortcut Emergency=new(7,0x7A);
    private static readonly Shortcut DefaultBreak=new(3,0x78);
    private static readonly Shortcut DefaultCamera=new(3,0x79);
    private static readonly Shortcut DefaultMicrophone=new(3,0x4D);
    private Shortcut? breakShortcut=DefaultBreak,cameraShortcut=DefaultCamera,microphoneShortcut=DefaultMicrophone;
    private int pushToTalkKey=PushToTalkGate.DefaultKey;
    private bool capturingPushToTalkBinding;
    [DllImport("user32.dll")]private static extern int GetSystemMetrics(int index);
    private static string ShortcutPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","shortcuts.json");

    [DllImport("user32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd,int id);

    private static bool ValidShortcut(Shortcut? shortcut)=>shortcut is null||
        (shortcut.Modifiers is >=1 and <=7 && (shortcut.Modifiers&3)!=0 &&
        (shortcut.VirtualKey is >=0x30 and <=0x39 or >=0x41 and <=0x5A or >=0x70 and <=0x7B));
    private static string ShortcutText(Shortcut? shortcut)
    {
        if(shortcut==null)return "Not assigned";
        var parts=new List<string>();
        if((shortcut.Modifiers&2)!=0)parts.Add("Ctrl");
        if((shortcut.Modifiers&1)!=0)parts.Add("Alt");
        if((shortcut.Modifiers&4)!=0)parts.Add("Shift");
        parts.Add(shortcut.VirtualKey>=0x70?"F"+(shortcut.VirtualKey-0x6F):( (char)shortcut.VirtualKey).ToString());
        return string.Join("+",parts);
    }
    private void LoadShortcutSettings()
    {
        try
        {
            if(File.Exists(ShortcutPath)&&new FileInfo(ShortcutPath).Length<8192)
            {
                var saved=JsonSerializer.Deserialize<ShortcutSettings>(File.ReadAllText(ShortcutPath));
                if(saved!=null&&ValidShortcut(saved.Break)&&ValidShortcut(saved.Camera)&&
                    saved.Break!=Emergency&&saved.Camera!=Emergency&&(saved.Break==null||saved.Break!=saved.Camera))
                {breakShortcut=saved.Break;cameraShortcut=saved.Camera;
                 var mic=saved.HasMicrophoneSetting?saved.Microphone:DefaultMicrophone;
                 microphoneShortcut=ValidShortcut(mic)&&mic!=Emergency&&(mic==null||mic!=breakShortcut&&mic!=cameraShortcut)?mic:null;
                 pushToTalkKey=PushToTalkGate.ValidKey(saved.PushToTalkKey)?saved.PushToTalkKey:PushToTalkGate.DefaultKey;}
            }
        }
        catch {ShortcutStatus.Text="Could not load shortcuts; defaults are available.";}
        RenderShortcutSettings();
    }
    private void RenderShortcutSettings()
    {
        BreakBinding.Text=ShortcutText(breakShortcut);
        CameraBinding.Text=ShortcutText(cameraShortcut);
        MicrophoneBinding.Text=ShortcutText(microphoneShortcut);
        PushToTalkBinding.Text=PushToTalkKeyText();
        RefreshPushToTalkSetup();
    }
    private void SaveShortcutSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath)!);
            File.WriteAllText(ShortcutPath,JsonSerializer.Serialize(new ShortcutSettings(breakShortcut,cameraShortcut,microphoneShortcut,true,pushToTalkKey)));
            ShortcutStatus.Text="Saved. Shortcuts register when a session starts.";
        }
        catch {ShortcutStatus.Text="Shortcuts applied for this run, but could not be saved.";}
        RenderShortcutSettings();
    }
    private void CaptureSceneShortcut(object sender,KeyEventArgs e)
    {
        if(session!=null||sender is not TextBox box)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.Tab||key==Key.Escape)return;
        e.Handled=true;
        if(key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)return;
        var mods=Keyboard.Modifiers;
        uint flags=(mods.HasFlag(ModifierKeys.Alt)?1u:0u)|(mods.HasFlag(ModifierKeys.Control)?2u:0u)|(mods.HasFlag(ModifierKeys.Shift)?4u:0u);
        var candidate=new Shortcut(flags,KeyInterop.VirtualKeyFromKey(key));
        if(mods.HasFlag(ModifierKeys.Windows)||!ValidShortcut(candidate))
        {ShortcutStatus.Text="Use Ctrl or Alt plus a letter, number or F1–F12 (Shift optional).";return;}
        bool isBreak=box==BreakBinding,isMic=box==MicrophoneBinding;
        if(candidate==Emergency||candidate.VirtualKey==pushToTalkKey||(!isBreak&&candidate==breakShortcut)||(box!=CameraBinding&&candidate==cameraShortcut)||(!isMic&&candidate==microphoneShortcut))
        {ShortcutStatus.Text="That shortcut is already assigned. Choose another combination.";return;}
        if(isBreak)breakShortcut=candidate;else if(isMic)microphoneShortcut=candidate;else cameraShortcut=candidate;
        SaveShortcutSettings();
    }
    private void ClearSceneShortcut(object sender,RoutedEventArgs e)
    {
        if(session!=null||sender is not Button button)return;
        if(button.Tag?.ToString()=="break")breakShortcut=null;else if(button.Tag?.ToString()=="mic")microphoneShortcut=null;else cameraShortcut=null;
        SaveShortcutSettings();
    }
    private void ResetSceneShortcuts(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        CancelPushToTalkBinding();breakShortcut=DefaultBreak;cameraShortcut=DefaultCamera;microphoneShortcut=DefaultMicrophone;pushToTalkKey=PushToTalkGate.DefaultKey;SaveShortcutSettings();
    }
    private bool PushToTalkKeyConflict(int key)=>new[]{breakShortcut,cameraShortcut,microphoneShortcut,Emergency}.Any(binding=>binding?.VirtualKey==key);
    private string PushToTalkKeyText()=>PushToTalkGate.KeyLabel(pushToTalkKey);
    private void BeginPushToTalkBinding(object sender,RoutedEventArgs e)
    {
        if(session!=null)return;
        capturingPushToTalkBinding=true;
        PushToTalkBinding.Focus();
        if(!PushToTalkBinding.IsKeyboardFocusWithin){CancelPushToTalkBinding();return;}
        PushToTalkBinding.Text="Press a key or click a mouse button…";
        ShortcutStatus.Text="Press a keyboard key, or click a mouse button inside the binding field. Esc cancels.";
    }
    private void CancelPushToTalkBinding()
    {
        if(!capturingPushToTalkBinding)return;
        capturingPushToTalkBinding=false;
        PushToTalkBinding.Text=PushToTalkKeyText();
        ShortcutStatus.Text="Binding unchanged.";
    }
    private void PushToTalkBindingLostFocus(object sender,KeyboardFocusChangedEventArgs e)=>CancelPushToTalkBinding();
    private void CapturePushToTalkKey(object sender,KeyEventArgs e)
    {
        if(session!=null||!capturingPushToTalkBinding)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.Tab){CancelPushToTalkBinding();return;}
        e.Handled=true;
        if(key==Key.Escape){CancelPushToTalkBinding();return;}
        if(Keyboard.Modifiers!=ModifierKeys.None){ShortcutStatus.Text="Choose a single key without modifiers.";return;}
        AssignPushToTalkBinding(KeyInterop.VirtualKeyFromKey(key));
    }
    private void CapturePushToTalkMouse(object sender,MouseButtonEventArgs e)
    {
        if(session!=null||!capturingPushToTalkBinding)return;
        e.Handled=true;
        int logical=e.ChangedButton switch
        {
            MouseButton.Left=>0x01,MouseButton.Right=>0x02,MouseButton.Middle=>0x04,
            MouseButton.XButton1=>0x05,MouseButton.XButton2=>0x06,_=>0
        };
        if(logical!=0)AssignPushToTalkBinding(PushToTalkGate.PhysicalMouseKey(logical,GetSystemMetrics(23)!=0)); // SM_SWAPBUTTON
    }
    private void AssignPushToTalkBinding(int vk)
    {
        if(!PushToTalkGate.ValidKey(vk)){ShortcutStatus.Text="Choose a letter, number, F1–F12, or Mouse 1–5.";return;}
        if(PushToTalkKeyConflict(vk)){ShortcutStatus.Text="That key conflicts with another studio shortcut.";return;}
        capturingPushToTalkBinding=false;
        pushToTalkKey=vk;
        SaveShortcutSettings();
        if(vk is 0x01 or 0x02)ShortcutStatus.Text+=" Note: this mouse button also performs its normal game action.";
    }
    private void RefreshPushToTalkSetup()
    {
        if(PushToTalkEnabled==null||StartMicMuted==null||PushToTalkSetupHint==null)return;
        bool enabled=PushToTalkEnabled.IsChecked==true;
        StartMicMuted.IsEnabled=!enabled;
        PushToTalkSetupHint.Text=enabled?(PushToTalkKeyConflict(pushToTalkKey)?"Resolve the shortcut conflict in Settings → Shortcuts before streaming.":"Hold "+PushToTalkKeyText()+" to speak. Release to mute. Starts silent; change the key in Settings → Shortcuts."):"Toggle microphone with "+ShortcutText(microphoneShortcut)+" during the session.";
    }
    private void PushToTalkModeChanged(object sender,RoutedEventArgs e)=>RefreshPushToTalkSetup();
    private void RegisterSessionHotkey()
    {
        ReleaseSessionHotkey();
        hotkeySource=PresentationSource.FromVisual(this) as HwndSource;
        if(hotkeySource==null){Log("Global shortcuts unavailable; use the studio controls.");return;}
        hotkeySource.AddHook(HandleSessionHotkey);
        void Register(int id,Shortcut? binding,string name)
        {
            if(binding==null)return;
            if(RegisterHotKey(hotkeySource.Handle,id,binding.Modifiers|NoRepeat,(uint)binding.VirtualKey))
            {registeredHotkeys.Add(id);Log(name+": "+ShortcutText(binding));}
            else Log(name+" unavailable ("+ShortcutText(binding)+"); another app may own it. Use the studio button.");
        }
        if(StopHotkeyEnabled.IsChecked==true)Register(StopHotkeyId,Emergency,"Emergency stop");
        if(session?.HasBreakScene==true)Register(BreakHotkeyId,breakShortcut,"Break screen toggle");
        if(session?.HasCameraScene==true)Register(CameraHotkeyId,cameraShortcut,"Full-screen camera toggle");
        if(MicrophoneDevice.Text.Trim().Length>0)Register(MicrophoneHotkeyId,microphoneShortcut,session?.PushToTalkEnabled==true?"Push-to-talk arm / disable":"Microphone mute toggle");
        if(session?.PushToTalkEnabled==true)Log("Push to talk: hold "+PushToTalkKeyText()+"; release to mute.");
    }
    private void ReleaseSessionHotkey()
    {
        if(hotkeySource!=null)
        {
            foreach(int id in registeredHotkeys)UnregisterHotKey(hotkeySource.Handle,id);
            hotkeySource.RemoveHook(HandleSessionHotkey);
        }
        registeredHotkeys.Clear();hotkeySource=null;
    }
    private IntPtr HandleSessionHotkey(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        int id=(int)wParam.ToInt64();
        if(message!=0x0312||!registeredHotkeys.Contains(id)||session==null)return IntPtr.Zero;
        handled=true;
        switch(id)
        {
            case StopHotkeyId:SessionStatus.Text="Stopping…";RequestCaptureStop(StopInitiator.Hotkey,StopReason.EmergencyHotkey);break;
            case BreakHotkeyId:_=SwitchSceneAsync(false);break;
            case CameraHotkeyId:_=SwitchSceneAsync(true);break;
            case MicrophoneHotkeyId:_=ToggleMicrophoneAsync();break;
        }
        return IntPtr.Zero;
    }
}

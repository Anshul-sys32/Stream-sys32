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
    private const int EndingHotkeyId=0x5357, LayoutHotkeyId=0x5358, CustomHotkeyBase=0x5360;
    private readonly Dictionary<int,Action> sessionShortcutActions=new();
    private readonly List<(int Id,Shortcut Binding,ShortcutPressGate Gate)> observedShortcuts=new();
    private System.Windows.Threading.DispatcherTimer? shortcutTimer;
    private HwndSource? hotkeySource;
    private readonly HashSet<int> registeredHotkeys=new();
    private readonly Dictionary<string,int> liveShortcutIds=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(string Name,Action Run)> liveShortcutTargets=new(StringComparer.Ordinal);
    private readonly Dictionary<int,Shortcut> activeShortcutBindings=new();
    private readonly HashSet<int> blockedShortcutIds=new();
    private int nextLiveShortcutId=0x6000;
    private bool shortcutCapture,restoringEmergency;
    public sealed record Shortcut(uint Modifiers,int VirtualKey);
    public sealed record ShortcutSettings(Shortcut? Break,Shortcut? Camera,Shortcut? Microphone=null,bool HasMicrophoneSetting=false,int PushToTalkKey=PushToTalkGate.DefaultKey,Shortcut? Ending=null,Shortcut? Layout=null,Dictionary<string,Shortcut>? Scenes=null,bool EmergencyEnabled=false);
    private static readonly Shortcut Emergency=new(7,0x7A);
    private static readonly Shortcut DefaultBreak=new(3,0x78);
    private static readonly Shortcut DefaultCamera=new(3,0x79);
    private static readonly Shortcut DefaultMicrophone=new(3,0x4D);
    private Shortcut? breakShortcut=DefaultBreak,cameraShortcut=DefaultCamera,microphoneShortcut=DefaultMicrophone;
    private Shortcut? endingShortcut,layoutShortcut;
    private readonly Dictionary<string,Shortcut> sceneShortcuts=new(StringComparer.Ordinal);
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

    private static bool ValidShortcut(Shortcut? shortcut)=>shortcut is null||ShortcutRules.Valid(shortcut.Modifiers,shortcut.VirtualKey);
    private static string ShortcutText(Shortcut? shortcut)
    {
        if(shortcut==null)return "Not assigned";
        var parts=new List<string>();
        if((shortcut.Modifiers&2)!=0)parts.Add("Ctrl");
        if((shortcut.Modifiers&1)!=0)parts.Add("Alt");
        if((shortcut.Modifiers&4)!=0)parts.Add("Shift");
        if((shortcut.Modifiers&8)!=0)parts.Add("Win");
        var key=KeyInterop.KeyFromVirtualKey(shortcut.VirtualKey);
        parts.Add(PushToTalkGate.IsMouseButton(shortcut.VirtualKey)?PushToTalkGate.KeyLabel(shortcut.VirtualKey):key==Key.None?$"VK 0x{shortcut.VirtualKey:X2}":key.ToString());
        return string.Join("+",parts);
    }
    private IEnumerable<(string Target,Shortcut Binding)> Bindings()
    {
        if(breakShortcut!=null)yield return ("break",breakShortcut);
        if(cameraShortcut!=null)yield return ("camera",cameraShortcut);
        if(microphoneShortcut!=null)yield return ("mic",microphoneShortcut);
        if(endingShortcut!=null)yield return ("ending",endingShortcut);
        if(layoutShortcut!=null)yield return ("layout",layoutShortcut);
        foreach(var kv in sceneShortcuts)yield return (kv.Key,kv.Value);
    }
    private bool Conflict(string target,Shortcut candidate)
        =>candidate.VirtualKey==pushToTalkKey||candidate==Emergency||
          Bindings().Any(b=>b.Target!=target&&ShortcutRules.Conflict(candidate.Modifiers,candidate.VirtualKey,b.Binding.Modifiers,b.Binding.VirtualKey));
    private void AssignShortcut(string target,Shortcut? binding)
    {
        switch(target)
        {
            case "break":breakShortcut=binding;break;
            case "camera":cameraShortcut=binding;break;
            case "mic":microphoneShortcut=binding;break;
            case "ending":endingShortcut=binding;break;
            case "layout":layoutShortcut=binding;break;
            default:
                if(!Guid.TryParseExact(target,"N",out _))return;
                if(binding==null)sceneShortcuts.Remove(target);else sceneShortcuts[target]=binding;
                break;
        }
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
                 pushToTalkKey=PushToTalkGate.ValidKey(saved.PushToTalkKey)?saved.PushToTalkKey:PushToTalkGate.DefaultKey;
                 StopHotkeyEnabled.IsChecked=saved.EmergencyEnabled;
                 foreach(var pair in new[]{("ending",saved.Ending),("layout",saved.Layout)})if(pair.Item2 is {} b&&ValidShortcut(b)&&!Conflict(pair.Item1,b))AssignShortcut(pair.Item1,b);
                 if(saved.Scenes!=null)foreach(var kv in saved.Scenes.Take(4))if(Guid.TryParseExact(kv.Key,"N",out _)&&kv.Value!=null&&ValidShortcut(kv.Value)&&!Conflict(kv.Key,kv.Value))sceneShortcuts[kv.Key]=kv.Value;}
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
        EndingBinding.Text=ShortcutText(endingShortcut);LayoutBinding.Text=ShortcutText(layoutShortcut);
        RefreshSceneShortcutRows();RefreshPushToTalkSetup();
    }
    private void SaveShortcutSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath)!);
            var temp=ShortcutPath+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(new ShortcutSettings(breakShortcut,cameraShortcut,microphoneShortcut,true,pushToTalkKey,endingShortcut,layoutShortcut,sceneShortcuts,StopHotkeyEnabled.IsChecked==true)));File.Move(temp,ShortcutPath,true);
            ShortcutStatus.Text=session==null?"Saved. Shortcuts register when a session starts.":"Saved. Available shortcuts are active; unavailable actions apply when enabled.";
        }
        catch {ShortcutStatus.Text="Shortcuts applied for this run, but could not be saved.";}
        RenderShortcutSettings();
    }
    private void RefreshSceneShortcutRows()
    {
        if(SceneShortcutRows==null)return;
        SceneShortcutRows.Children.Clear();
        foreach(var scene in customScenes)
        {
            var row=new DockPanel{Margin=new Thickness(0,3,0,5)};
            var clear=new Button{Content="Clear",Tag=scene.Id};clear.Click+=ClearSceneShortcut;DockPanel.SetDock(clear,Dock.Right);row.Children.Add(clear);
            var change=new Button{Content=ShortcutText(sceneShortcuts.GetValueOrDefault(scene.Id)),Tag=scene.Id,MinWidth=120};change.Click+=BeginSceneShortcut;DockPanel.SetDock(change,Dock.Right);row.Children.Add(change);
            row.Children.Add(new TextBlock{Text=scene.Name,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});SceneShortcutRows.Children.Add(row);
        }
        if(customScenes.Count==0)SceneShortcutRows.Children.Add(new TextBlock{Text="Create a saved scene to assign its shortcut.",TextWrapping=TextWrapping.Wrap});
    }
    private static uint WpfModifiers()
    {
        var m=Keyboard.Modifiers;
        return (m.HasFlag(ModifierKeys.Alt)?1u:0u)|(m.HasFlag(ModifierKeys.Control)?2u:0u)|(m.HasFlag(ModifierKeys.Shift)?4u:0u)|(m.HasFlag(ModifierKeys.Windows)?8u:0u);
    }
    private void BeginSceneShortcut(object sender,RoutedEventArgs e)
    {
        if(!CanEditSceneShortcuts||sender is not Button {Tag:string target})return;
        CancelPushToTalkBinding();
        var dialog=new Window{Owner=this,Title="Choose shortcut",Width=470,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
        ApplySecondaryTheme(dialog,this);
        var panel=new StackPanel{Margin=new Thickness(16)};
        var hint=new TextBlock{Text="Press a key or combination. To bind a mouse button, click the capture area below. Single modifier keys are assigned on release.",TextWrapping=TextWrapping.Wrap};panel.Children.Add(hint);
        var area=new Border{BorderThickness=new Thickness(1),BorderBrush=System.Windows.Media.Brushes.Gray,Background=System.Windows.Media.Brushes.Transparent,Padding=new Thickness(16),Margin=new Thickness(0,12,0,12),Child=new TextBlock{Text="Mouse 1–5 capture area",HorizontalAlignment=HorizontalAlignment.Center}};
        panel.Children.Add(area);
        var cancel=new Button{Content="Cancel (click)",HorizontalAlignment=HorizontalAlignment.Right};cancel.Click+=(_,_)=>dialog.Close();panel.Children.Add(cancel);
        Shortcut? captured=null;int pendingModifier=0;bool modifierChord=false;
        void Accept(int vk,uint mods)
        {
            var candidate=new Shortcut(mods&~ShortcutRules.ModifierBit(vk),vk);
            if(!ValidShortcut(candidate)){hint.Text="That key is not supported by Windows virtual-key input.";return;}
            if(Conflict(target,candidate)){hint.Text="Conflicts with a studio shortcut or push-to-talk key. Clear that binding first.";return;}
            captured=candidate;dialog.DialogResult=true;
        }
        dialog.PreviewKeyDown+=(_,args)=>{
            args.Handled=true;if(args.IsRepeat)return;
            var key=args.Key==Key.System?args.SystemKey:args.Key;
            int vk=KeyInterop.VirtualKeyFromKey(key);uint bit=ShortcutRules.ModifierBit(vk);
            if(bit!=0){if(pendingModifier!=0&&pendingModifier!=vk)modifierChord=true;else pendingModifier=vk;return;}
            modifierChord=true;Accept(vk,WpfModifiers());
        };
        dialog.PreviewKeyUp+=(_,args)=>{
            args.Handled=true;
            var key=args.Key==Key.System?args.SystemKey:args.Key;int vk=KeyInterop.VirtualKeyFromKey(key);
            if(vk==pendingModifier){if(!modifierChord)Accept(vk,0);pendingModifier=0;modifierChord=false;}
        };
        area.PreviewMouseDown+=(_,args)=>{
            args.Handled=true;modifierChord=true;
            int logical=args.ChangedButton switch{MouseButton.Left=>1,MouseButton.Right=>2,MouseButton.Middle=>4,MouseButton.XButton1=>5,MouseButton.XButton2=>6,_=>0};
            if(logical!=0)Accept(PushToTalkGate.PhysicalMouseKey(logical,GetSystemMetrics(23)!=0),WpfModifiers());
        };
        dialog.Content=panel;dialog.Loaded+=(_,_)=>cancel.Focus();
        shortcutCapture=true;
        try
        {
            if(dialog.ShowDialog()==true&&captured!=null&&CanEditSceneShortcuts)
            {
                if(Conflict(target,captured))ShortcutStatus.Text="Conflicts with another studio shortcut.";
                else if(TryUpdateLiveShortcut(target,captured)){AssignShortcut(target,captured);SaveShortcutSettings();}
            }
        }
        finally
        {
            shortcutCapture=false;
            // A key used in the editor must be released before it can trigger a live action.
            foreach(var pair in activeShortcutBindings)if(ShortcutHeld(pair.Value.VirtualKey))blockedShortcutIds.Add(pair.Key);
            for(int i=0;i<observedShortcuts.Count;i++)
            {
                var item=observedShortcuts[i];
                observedShortcuts[i]=(item.Id,item.Binding,new ShortcutPressGate(ShortcutRules.ModifierBit(item.Binding.VirtualKey)!=0));
            }
            RefreshShortcutPolling();
        }
    }
    private void ClearSceneShortcut(object sender,RoutedEventArgs e)
    {
        if(!CanEditSceneShortcuts||sender is not Button {Tag:string target})return;
        if(TryUpdateLiveShortcut(target,null)){AssignShortcut(target,null);SaveShortcutSettings();}
    }
    private void ResetSceneShortcuts(object sender,RoutedEventArgs e)
    {
        if(session!=null||!Config.IsEnabled)return;
        CancelPushToTalkBinding();breakShortcut=DefaultBreak;cameraShortcut=DefaultCamera;microphoneShortcut=DefaultMicrophone;
        endingShortcut=layoutShortcut=null;sceneShortcuts.Clear();pushToTalkKey=PushToTalkGate.DefaultKey;SaveShortcutSettings();
    }
    private bool PushToTalkKeyConflict(int key)=>key==Emergency.VirtualKey||Bindings().Any(b=>b.Binding.VirtualKey==key);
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
    [DllImport("user32.dll",EntryPoint="GetAsyncKeyState")]private static extern short ShortcutKeyState(int vk);
    private static bool ShortcutHeld(int vk)=>(ShortcutKeyState(vk)&0x8000)!=0;
    private static uint CurrentShortcutModifiers()
        =>(ShortcutHeld(0x12)?1u:0u)|(ShortcutHeld(0x11)?2u:0u)|(ShortcutHeld(0x10)?4u:0u)|((ShortcutHeld(0x5B)||ShortcutHeld(0x5C))?8u:0u);
    private bool InstallSessionShortcut(int id,Shortcut binding,Action action)
    {
        if(ShortcutRules.UseRegistration(binding.Modifiers,binding.VirtualKey))
        {
            if(hotkeySource==null||!RegisterHotKey(hotkeySource.Handle,id,binding.Modifiers|NoRepeat,(uint)binding.VirtualKey))return false;
            registeredHotkeys.Add(id);
        }
        else observedShortcuts.Add((id,binding,new ShortcutPressGate(ShortcutRules.ModifierBit(binding.VirtualKey)!=0)));
        sessionShortcutActions[id]=action;
        activeShortcutBindings[id]=binding;
        if(ShortcutHeld(binding.VirtualKey))blockedShortcutIds.Add(id);
        return true;
    }
    private bool RemoveSessionShortcut(int id)
    {
        if(registeredHotkeys.Contains(id))
        {
            if(hotkeySource==null||!UnregisterHotKey(hotkeySource.Handle,id))return false;
            registeredHotkeys.Remove(id);
        }
        observedShortcuts.RemoveAll(item=>item.Id==id);
        sessionShortcutActions.Remove(id);activeShortcutBindings.Remove(id);blockedShortcutIds.Remove(id);
        return true;
    }
    private bool TryUpdateLiveShortcut(string target,Shortcut? binding)
    {
        if(session==null)return true;
        if(!CanEditSceneShortcuts){ShortcutStatus.Text="Session is stopping or reconnecting. Retry when ready.";return false;}
        if(!liveShortcutTargets.TryGetValue(target,out var action))return true; // Action unavailable in this session.
        bool hasOld=liveShortcutIds.TryGetValue(target,out int oldId);
        if(hasOld&&activeShortcutBindings[oldId]==binding)return true;
        int newId=0;
        if(binding!=null)
        {
            if(nextLiveShortcutId>0xbfff){ShortcutStatus.Text="Live shortcut ID limit reached. Keep the existing binding until the app is restarted.";return false;}
            newId=nextLiveShortcutId++;
            if(!InstallSessionShortcut(newId,binding,action.Run))
            {
                ShortcutStatus.Text="Windows or another app reserves "+ShortcutText(binding)+". Previous binding kept.";
                return false;
            }
        }
        // UI-thread transaction: acquire replacement before releasing old registration.
        if(hasOld&&!RemoveSessionShortcut(oldId))
        {
            if(newId!=0&&!RemoveSessionShortcut(newId))
            {
                // Retain the OS registration for end-of-session cleanup, but never dispatch it.
                sessionShortcutActions.Remove(newId);activeShortcutBindings.Remove(newId);blockedShortcutIds.Remove(newId);
            }
            ShortcutStatus.Text="Could not release the old shortcut. Previous binding kept.";
            return false;
        }
        if(newId==0)liveShortcutIds.Remove(target);else liveShortcutIds[target]=newId;
        RefreshShortcutPolling();
        return true;
    }
    private void EmergencyShortcutChanged(object sender,RoutedEventArgs e)
    {
        if(restoringEmergency)return;
        bool enabled=StopHotkeyEnabled.IsChecked==true;
        if(!TryUpdateLiveShortcut("emergency",enabled?Emergency:null))
        {
            restoringEmergency=true;
            try{StopHotkeyEnabled.IsChecked=!enabled;}finally{restoringEmergency=false;}
            return;
        }
        SaveShortcutSettings();
    }
    private void RefreshShortcutPolling()
    {
        bool needed=session!=null&&(observedShortcuts.Count>0||blockedShortcutIds.Count>0);
        if(needed&&shortcutTimer==null)
        {
            shortcutTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
            shortcutTimer.Tick+=PollSceneShortcuts;shortcutTimer.Start();
        }
        else if(!needed&&shortcutTimer!=null){shortcutTimer.Stop();shortcutTimer.Tick-=PollSceneShortcuts;shortcutTimer=null;}
    }
    private void RegisterSessionHotkey()
    {
        ReleaseSessionHotkey();
        var active=session;if(active==null)return;
        hotkeySource=PresentationSource.FromVisual(this) as HwndSource;
        if(hotkeySource!=null)hotkeySource.AddHook(HandleSessionHotkey);
        void Register(string target,int id,Shortcut? binding,string name,Action action)
        {
            liveShortcutTargets[target]=(name,action);
            if(binding==null)return;
            if(InstallSessionShortcut(id,binding,action))
            {
                liveShortcutIds[target]=id;
                Log(name+": "+ShortcutText(binding)+(registeredHotkeys.Contains(id)?"":" (non-consuming)"));
            }
            else Log(name+" unavailable ("+ShortcutText(binding)+"); Windows or another app may reserve it. Use the studio button.");
        }
        Register("emergency",StopHotkeyId,StopHotkeyEnabled.IsChecked==true?Emergency:null,"Emergency stop",()=>{SessionStatus.Text="Stopping…";RequestCaptureStop(StopInitiator.Hotkey,StopReason.EmergencyHotkey);});
        if(active.HasBreakScene)Register("break",BreakHotkeyId,breakShortcut,"Break screen toggle",()=>_ = SwitchSceneAsync(false,"global shortcut "+ShortcutText(breakShortcut)));
        if(active.HasCameraScene)Register("camera",CameraHotkeyId,cameraShortcut,"Full-screen camera toggle",()=>_ = SwitchSceneAsync(true,"global shortcut "+ShortcutText(cameraShortcut)));
        if(MicrophoneDevice.Text.Trim().Length>0)Register("mic",MicrophoneHotkeyId,microphoneShortcut,active.PushToTalkEnabled?"Push-to-talk arm / disable":"Microphone mute toggle",()=>_ = ToggleMicrophoneAsync());
        if(active.HasEndingScene)Register("ending",EndingHotkeyId,endingShortcut,"Ending screen toggle",()=>_ = SwitchEndingSceneAsync());
        if(active.CustomScenes.Count>0)
        {
            Register("layout",LayoutHotkeyId,layoutShortcut,"Return to stream layout",()=>{if(customActive!=-1||breakActive)_=SelectCustomScene(active,-1);});
            for(int i=0;i<active.CustomScenes.Count;i++)
            {
                int index=i;var scene=active.CustomScenes[i];
                Register(scene.Id,CustomHotkeyBase+i,sceneShortcuts.GetValueOrDefault(scene.Id),"Scene: "+scene.Name,()=>{if(customActive!=index||breakActive)_=SelectCustomScene(active,index);});
            }
        }
        RefreshShortcutPolling();
        if(active.PushToTalkEnabled)Log("Push to talk: hold "+PushToTalkKeyText()+"; release to mute.");
    }
    private void PollSceneShortcuts(object? sender,EventArgs e)
    {
        if(session==null||session.IsStopping||session.Completion.IsCompleted)return;
        if(shortcutCapture)return;
        foreach(int id in blockedShortcutIds.ToArray())if(!activeShortcutBindings.TryGetValue(id,out var binding)||!ShortcutHeld(binding.VirtualKey))blockedShortcutIds.Remove(id);
        uint mods=CurrentShortcutModifiers();
        foreach(var item in observedShortcuts.ToArray())
        {
            if(blockedShortcutIds.Contains(item.Id))continue;
            bool held=ShortcutHeld(item.Binding.VirtualKey);
            bool match=(mods&~ShortcutRules.ModifierBit(item.Binding.VirtualKey))==item.Binding.Modifiers;
            if(item.Gate.Observe(held,match)&&sessionShortcutActions.TryGetValue(item.Id,out var run))run();
        }
        RefreshShortcutPolling();
    }
    private void ReleaseSessionHotkey()
    {
        if(shortcutTimer!=null){shortcutTimer.Stop();shortcutTimer.Tick-=PollSceneShortcuts;shortcutTimer=null;}
        observedShortcuts.Clear();sessionShortcutActions.Clear();liveShortcutIds.Clear();liveShortcutTargets.Clear();activeShortcutBindings.Clear();blockedShortcutIds.Clear();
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
        if(message!=0x0312||!registeredHotkeys.Contains(id)||session==null||session.IsStopping||session.Completion.IsCompleted)return IntPtr.Zero;
        handled=true;if(!shortcutCapture&&!blockedShortcutIds.Contains(id)&&sessionShortcutActions.TryGetValue(id,out var run))run();
        return IntPtr.Zero;
    }

}

using Microsoft.Win32;
using System.Windows;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private void OpenNativeExtension(object sender,RoutedEventArgs e)
    {
        RefreshNativeExtension();
        NavigateCard(Config.Items.IndexOf(NativeExtensionPage));
    }
    private void RefreshNativeExtension()
    {
        try
        {
            var engine=NativeEngineExtension.Installed();
            NativeExtensionStatus.Text=engine==null?"Not installed":$"Installed · v{engine.Version} · ABI 1 · Windows x64\nDLL SHA-256: {engine.Hash}";
            // 0.2.3 is an isolated hardware-test candidate, not a validated live backend.
            bool hardwareTestOnly=engine?.Version=="0.2.3";
            if(engine?.Version is "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8")NativeExtensionStatus.Text+="\nExperimental AMD/NVIDIA live candidate. NVIDIA preferred on mixed systems; AMD uses polling. Run local codec, synthetic A/V and approved-window tests before enabling live streaming.";
            if(hardwareTestOnly)NativeExtensionStatus.Text+="\nAMD/NVIDIA hardware-test candidate. Live integration is pending; use normal streaming or an older supported NVIDIA package.";
            EnableNativeExtension.IsEnabled=engine!=null&&!hardwareTestOnly;
            if(!EnableNativeExtension.IsEnabled)EnableNativeExtension.IsChecked=false;
            EnableNativeGpuAudio.IsEnabled=engine?.Version is "0.1.1" or "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
            NativeCodecTest.IsEnabled=engine?.Version is "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8" or "0.2.3";
            NativeAvTest.IsEnabled=engine?.Version is "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
            NativeWindowTest.IsEnabled=engine?.Version is "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
            EnableNativeFull.IsEnabled=engine?.Version is "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
            EnableNativeAsync.IsEnabled=engine?.Version is ("0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8");if(!EnableNativeAsync.IsEnabled)EnableNativeAsync.IsChecked=false;
            if(!EnableNativeFull.IsEnabled)EnableNativeFull.IsChecked=false;
            EnableNativeWasapi.IsEnabled=engine?.Version is "0.1.1" or "0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";
            if(!EnableNativeWasapi.IsEnabled)EnableNativeWasapi.IsChecked=false;
            if(!EnableNativeGpuAudio.IsEnabled)EnableNativeGpuAudio.IsChecked=false;
            NativeAudioBackend.IsEnabled=engine?.Version=="0.2.8";
            NativeAudioAdapter.IsEnabled=NativeAudioBackend.IsEnabled&&NativeAudioBackend.SelectedIndex==0;
            UninstallNativeExtension.IsEnabled=engine!=null;
            if(engine==null)EnableNativeExtension.IsChecked=false;
        }
        catch
        {
            EnableNativeExtension.IsChecked=false;EnableNativeExtension.IsEnabled=false;NativeCodecTest.IsEnabled=false;NativeAvTest.IsEnabled=false;NativeWindowTest.IsEnabled=false;EnableNativeFull.IsEnabled=false;EnableNativeFull.IsChecked=false;EnableNativeAsync.IsEnabled=false;EnableNativeAsync.IsChecked=false;EnableNativeWasapi.IsEnabled=false;EnableNativeWasapi.IsChecked=false;
            EnableNativeGpuAudio.IsChecked=false;EnableNativeGpuAudio.IsEnabled=false;NativeAudioBackend.IsEnabled=false;NativeAudioAdapter.IsEnabled=false;
            NativeExtensionStatus.Text="Installed extension is invalid or modified. Import a trusted package again.";
            UninstallNativeExtension.IsEnabled=true;
        }
    }
    private void NativeAudioBackendChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(NativeAudioAdapter!=null)NativeAudioAdapter.IsEnabled=NativeAudioBackend.IsEnabled&&NativeAudioBackend.SelectedIndex==0;
    }
    private async void TestNativeCodecs(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;
        NativeCodecResult.Text="Running local synthetic codec test…";
        try
        {
            NativeCodecResult.Text=await Task.Run(()=>{
                var engine=NativeEngineExtension.Installed();
                if(engine?.Version is not ("0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8" or "0.2.3"))throw new InvalidOperationException("Import a supported native engine v0.1.2–0.2.5 first.");
                using var module=new NativeEngineModule(engine);return engine.Version=="0.2.3"?module.TestAmfRuntime():module.TestNativeCodecs();
            });
        }
        catch{NativeDiagnosticLog.Write("codec.failure");NativeCodecResult.Text="Native codec diagnostic failed; no capture or publishing was started.";} 
        finally{captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&youtubeOperation==null;RefreshNativeExtension();}
    }
    private async void TestNativeAv(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        var picker=new SaveFileDialog{Title="Save local synthetic native A/V test",FileName="sys32-native-test.flv",Filter="FLV video (*.flv)|*.flv",AddExtension=true,OverwritePrompt=true};
        if(picker.ShowDialog(this)!=true)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;NativeCodecResult.Text="Encoding synthetic native A/V; no screen, microphone or network access…";
        try
        {
            NativeCodecResult.Text=await Task.Run(()=>{
                var engine=NativeEngineExtension.Installed();
                if(engine?.Version is not ("0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))throw new InvalidOperationException();
                using var module=new NativeEngineModule(engine);return module.RecordSyntheticAv(picker.FileName);
            });
        }
        catch{NativeCodecResult.Text="Native A/V diagnostic failed. Export native diagnostics for numeric stage and status.";} 
        finally{captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&youtubeOperation==null;RefreshNativeExtension();}
    }
    private async void TestNativeWindow(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        var choices=SelectedAppWindows();
        if(choices.Count==0){NativeCodecResult.Text="Approve a running application in Display & apps first.";return;}
        if(MessageBox.Show(this,"This local test captures only an approved foreground window and encodes it on the selected NVIDIA or AMD GPU. No media is saved or sent. Switch to the approved app within 12 seconds and keep it in focus for the test. Continue?","Native zero-copy test",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        captureProbeBusy=true;Config.IsEnabled=false;StartButton.IsEnabled=false;NativeCodecResult.Text="Switch to an approved application now…";
        try
        {
            NativeCodecResult.Text=await Task.Run(()=>{
                var engine=NativeEngineExtension.Installed();
                if(engine?.Version is not ("0.1.2" or "0.1.3" or "0.1.4" or "0.2.0" or "0.2.1" or "0.2.2" or "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8"))throw new InvalidOperationException();
                using var module=new NativeEngineModule(engine);return module.TestApprovedWindowGpu(choices);
            });
        }
        catch(Exception failure){NativeCodecResult.Text=failure is System.IO.IOException?failure.Message:"Native GPU test failed. Export diagnostics.";} 
        finally{captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&youtubeOperation==null;RefreshNativeExtension();}
    }
    private void ExportNativeDiagnostics(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy)return;
        var picker=new SaveFileDialog{Title="Export native engine diagnostics",FileName="sys32-native-diagnostics.jsonl",Filter="JSON lines (*.jsonl)|*.jsonl",AddExtension=true,OverwritePrompt=true};
        if(picker.ShowDialog(this)!=true)return;
        try{NativeDiagnosticLog.Export(picker.FileName);NativeCodecResult.Text="Native diagnostics exported. Only fixed event identifiers and numeric measurements are recorded.";}
        catch{NativeCodecResult.Text="Diagnostic export failed or no log exists. Run the local test first.";} 
    }
    private async void ImportNativeExtension(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        var picker=new OpenFileDialog{Title="Import SYS32 Native Engine",Filter="Native engine ZIP (*.zip)|*.zip",CheckFileExists=true,Multiselect=false};
        if(picker.ShowDialog(this)!=true)return;
        if(MessageBox.Show(this,"A native DLL can execute with your Windows user permissions. Verify the ZIP SHA-256 against the private release and install only a package you trust. Installation does not execute it or enable it. Continue?","Trust native extension",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        Config.IsEnabled=false;captureProbeBusy=true;StartButton.IsEnabled=false;EnableNativeExtension.IsChecked=false;EnableNativeGpuAudio.IsChecked=false;EnableNativeWasapi.IsChecked=false;EnableNativeFull.IsChecked=false;
        try
        {
            var installed=await Task.Run(()=>NativeEngineExtension.Install(picker.FileName));
            Log(installed.Version=="0.2.3"?"Native engine v0.2.3 installed; hardware-test candidate, live integration disabled.":$"Native engine v{installed.Version} installed; explicitly enable for the next session.");
        }
        catch(Exception ex){MessageBox.Show(this,"Extension import failed: "+ex.Message,"Native engine",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{captureProbeBusy=false;Config.IsEnabled=true;StartButton.IsEnabled=session==null&&youtubeOperation==null;RefreshNativeExtension();}
    }
    private void RemoveNativeExtension(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy)return;
        if(MessageBox.Show(this,"Deactivate and uninstall the active native engine package?","Native engine",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        EnableNativeExtension.IsChecked=false;EnableNativeGpuAudio.IsChecked=false;EnableNativeWasapi.IsChecked=false;EnableNativeFull.IsChecked=false;
        try{NativeEngineExtension.Remove();Log("Native engine extension deactivated.");}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Native engine",MessageBoxButton.OK,MessageBoxImage.Warning);}
        RefreshNativeExtension();
    }
}

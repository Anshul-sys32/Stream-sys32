using System.Windows;
using System.Windows.Controls;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private StreamingSession? mixerSession;
    private AudioMixerExtensionState mixerState=AudioMixerExtensionState.Defaults;
    private bool gainBusy,mixerReady,mixerLoading,mixerStateInvalid;
    private static string GainText(int value)=>$"{value:+0;-0;0} dB";
    private bool MixerIdle=>ExtensionIdle&&!gainBusy;
    private bool MixerLiveEditor=>monitoring&&ReferenceEquals(liveSettingsSource,AudioMixerExtensionPage);
    private void InitAudioMixerExtension()
    {
        try{mixerState=AudioMixerExtensionStore.Load();}
        catch{mixerState=AudioMixerExtensionState.Uninstalled;mixerStateInvalid=true;}
        mixerReady=true;
        LoadMixerControls();
        RefreshAudioMixerExtension();
    }
    private void LoadMixerControls()
    {
        mixerLoading=true;
        try
        {
            GameGainSlider.Value=mixerState.GameGainDb;
            MicGainSlider.Value=mixerState.MicGainDb;
            AudioMixerShowLive.IsChecked=mixerState.ShowInLiveControls;
        }
        finally{mixerLoading=false;}
    }
    private void RefreshAudioMixerExtension()
    {
        if(!mixerReady||InstalledAudioMixerCard==null)return;
        InstalledAudioMixerCard.Visibility=mixerState.Installed?Visibility.Visible:Visibility.Collapsed;
        LiveAudioMixerCard.Visibility=mixerState.Installed&&mixerState.ShowInLiveControls?Visibility.Visible:Visibility.Collapsed;
        InstallAudioMixerButton.IsEnabled=!mixerState.Installed&&MixerIdle;
        InstallAudioMixerButton.Content=mixerState.Installed?"Installed":"Install extension";
        UninstallAudioMixerButton.IsEnabled=mixerState.Installed&&MixerIdle;
        AudioMixerShowLive.IsEnabled=mixerState.Installed&&!gainBusy&&(MixerIdle||MixerLiveEditor);
        InstalledExtensionsEmpty.Visibility=enhancementInstalled||mixerState.Installed||trackerState.Installed?Visibility.Collapsed:Visibility.Visible;
        RenderLiveAudioMixer(session);
    }
    private void OpenAudioMixerExtension(object sender,RoutedEventArgs e)
    {
        if(mixerState.Installed&&(MixerIdle||monitoring))NavigateExtensionPage(AudioMixerExtensionPage);
    }
    private void OpenLiveAudioMixerShortcut(object sender,RoutedEventArgs e)
    {
        if(mixerState.Installed&&mixerState.ShowInLiveControls&&monitoring&&ReferenceEquals(WorkflowMonitor.SelectedItem,MoreControlsPage))
            NavigateExtensionPage(AudioMixerExtensionPage);
    }
    private void InstallAudioMixer(object sender,RoutedEventArgs e)
    {
        if(!MixerIdle||mixerState.Installed)return;
        try
        {
            var next=AudioMixerExtensionState.Defaults;
            AudioMixerExtensionStore.Save(next);mixerState=next;mixerStateInvalid=false;
            LoadMixerControls();RefreshEnhancement();AudioMixerExtensionStatus.Text="Installed. Gains are saved automatically.";
            NavigateExtensionPage(InstalledExtensionsPage);
        }
        catch{MessageBox.Show(this,"Could not install Audio Mixer. Check AppData permissions.","Audio Mixer");}
    }
    private void UninstallAudioMixer(object sender,RoutedEventArgs e)
    {
        if(!MixerIdle||!mixerState.Installed)return;
        if(MessageBox.Show(this,"Remove Audio Mixer and reset its saved gains to 0 dB? Basic microphone mute remains available.","Uninstall extension",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try
        {
            AudioMixerExtensionStore.Save(AudioMixerExtensionState.Uninstalled);
            mixerState=AudioMixerExtensionState.Uninstalled;LoadMixerControls();RefreshEnhancement();
            if(monitoring)BackLiveDetail();else WorkflowBackClick(sender,e);
        }
        catch{AudioMixerExtensionStatus.Text="Could not uninstall Audio Mixer. Settings are unchanged.";}
    }
    private void AudioMixerShowLiveChanged(object sender,RoutedEventArgs e)
    {
        if(!mixerReady||mixerLoading||!mixerState.Installed||gainBusy||!(MixerIdle||MixerLiveEditor))return;
        var next=mixerState with {ShowInLiveControls=AudioMixerShowLive.IsChecked==true};
        try{AudioMixerExtensionStore.Save(next);mixerState=next;RefreshAudioMixerExtension();}
        catch
        {
            mixerLoading=true;try{AudioMixerShowLive.IsChecked=mixerState.ShowInLiveControls;}finally{mixerLoading=false;}
            AudioMixerExtensionStatus.Text="Could not save the live-control preference.";
        }
    }
    private void LiveGainSliderChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(GameGainSlider==null||MicGainSlider==null||GameGainReadout==null||MicGainReadout==null)return;
        GameGainReadout.Text=GainText((int)GameGainSlider.Value);
        MicGainReadout.Text=GainText((int)MicGainSlider.Value);
        if(!mixerLoading&&mixerReady)RenderLiveAudioMixer(session);
    }
    private void RenderLiveAudioMixer(StreamingSession? active)
    {
        if(!mixerReady||GameGainSlider==null||MixerMuteToggle==null)return;
        if(!ReferenceEquals(mixerSession,active))
        {
            mixerSession=active;
            mixerLoading=true;
            try
            {
                GameGainSlider.Value=active?.GameGainDb??mixerState.GameGainDb;
                MicGainSlider.Value=active?.MicGainDb??mixerState.MicGainDb;
            }
            finally{mixerLoading=false;}
        }
        bool idle=mixerState.Installed&&MixerIdle;
        bool game=mixerState.Installed&&(idle||active?.CanAdjustGameGain==true);
        bool mic=mixerState.Installed&&(idle||active?.CanAdjustMicGain==true);
        int gameCurrent=active?.GameGainDb??mixerState.GameGainDb,micCurrent=active?.MicGainDb??mixerState.MicGainDb;
        bool gameConfirmed=active?.GameGainConfirmed??true,micConfirmed=active?.MicGainConfirmed??true;
        GameGainSlider.IsEnabled=GameGainReset.IsEnabled=game&&!gainBusy;
        MicGainSlider.IsEnabled=MicGainReset.IsEnabled=mic&&!gainBusy;
        bool gameSaved=mixerState.GameGainDb==gameCurrent,micSaved=mixerState.MicGainDb==micCurrent;
        bool gameApplied=gameConfirmed&&gameSaved&&(int)GameGainSlider.Value==gameCurrent;
        bool micApplied=micConfirmed&&micSaved&&(int)MicGainSlider.Value==micCurrent;
        GameGainApply.Content=gameApplied?"Saved":active==null?"Save gain":"Apply & save";
        MicGainApply.Content=micApplied?"Saved":active==null?"Save gain":"Apply & save";
        GameGainApply.IsEnabled=game&&!gainBusy&&!gameApplied;
        MicGainApply.IsEnabled=mic&&!gainBusy&&!micApplied;
        GameGainStatus.Text=active==null?"Saved: "+GainText(mixerState.GameGainDb):!game?"Unavailable · no active game/system input or audio not ready.":gameConfirmed?"Applied: "+GainText(gameCurrent)+(gameSaved?" · saved":" · not saved"):"Last change not confirmed. Apply an absolute value again.";
        MicGainStatus.Text=active==null?"Saved: "+GainText(mixerState.MicGainDb):!mic?"Unavailable · no active microphone or audio not ready.":(active.MicrophoneMuted?"MUTED · ":"LIVE · ")+(micConfirmed?"Applied: "+GainText(micCurrent)+(micSaved?" · saved":" · not saved"):"Last gain not confirmed. Apply again.");
        MixerMuteToggle.Content=MicrophoneToggle.Content;
        MixerMuteToggle.IsEnabled=mixerState.Installed&&active!=null&&MicrophoneToggle.IsEnabled;
        if(mixerStateInvalid)AudioMixerExtensionStatus.Text="Invalid mixer preferences. Reinstall to reset safely.";
    }
    private async void ApplyLiveGain(object sender,RoutedEventArgs e)=>await ChangeLiveGain(sender,false);
    private async void ResetLiveGain(object sender,RoutedEventArgs e)=>await ChangeLiveGain(sender,true);
    private async Task ChangeLiveGain(object sender,bool reset)
    {
        if(sender is not Button b||gainBusy||!mixerState.Installed)return;
        var active=session;
        bool mic=b.Tag?.ToString()=="mic";
        if(active==null?!MixerIdle:!(mic?active.CanAdjustMicGain:active.CanAdjustGameGain))return;
        var slider=mic?MicGainSlider:GameGainSlider;
        if(reset)slider.Value=0;
        int desired=(int)slider.Value;
        gainBusy=true;RefreshAudioMixerExtension();
        try
        {
            if(active!=null)
            {
                if(!await active.SetAudioGainAsync(mic,desired))
                {AudioMixerExtensionStatus.Text="Gain not confirmed; saved value unchanged.";return;}
            }
            var next=mic?mixerState with {MicGainDb=desired}:mixerState with {GameGainDb=desired};
            AudioMixerExtensionStore.Save(next);mixerState=next;
            AudioMixerExtensionStatus.Text=active==null?"Saved for future streams.":"Gain applied and saved.";
        }
        catch{AudioMixerExtensionStatus.Text="Could not save gain. If applied live, retry saving; mute is unchanged.";}
        finally{gainBusy=false;RefreshAudioMixerExtension();}
    }
}

using System.Windows;
using System.Windows.Controls;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private StreamingSession? mixerSession;
    private bool gainBusy;
    private static string GainText(int value)=>$"{value:+0;-0;0} dB";
    private void LiveGainSliderChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(GameGainSlider==null||MicGainSlider==null||GameGainReadout==null||MicGainReadout==null)return;
        GameGainReadout.Text=GainText((int)GameGainSlider.Value);
        MicGainReadout.Text=GainText((int)MicGainSlider.Value);
        if(GameGainApply!=null&&MicGainApply!=null&&MixerMuteToggle!=null)RenderLiveAudioMixer(session);
    }
    private void RenderLiveAudioMixer(StreamingSession? active)
    {
        if(GameGainSlider==null||MixerMuteToggle==null)return;
        if(!ReferenceEquals(mixerSession,active))
        {
            mixerSession=active;
            GameGainSlider.Value=active?.GameGainDb??0;
            MicGainSlider.Value=active?.MicGainDb??0;
        }
        bool game=active?.CanAdjustGameGain==true,mic=active?.CanAdjustMicGain==true;
        GameGainSlider.IsEnabled=GameGainApply.IsEnabled=GameGainReset.IsEnabled=game&&!gainBusy;
        MicGainSlider.IsEnabled=MicGainApply.IsEnabled=MicGainReset.IsEnabled=mic&&!gainBusy;
        GameGainApply.Content=game&&active!.GameGainConfirmed&&(int)GameGainSlider.Value==active.GameGainDb?"Applied":"Apply gain";
        MicGainApply.Content=mic&&active!.MicGainConfirmed&&(int)MicGainSlider.Value==active.MicGainDb?"Applied":"Apply gain";
        GameGainApply.IsEnabled=game&&!gainBusy&&(!active!.GameGainConfirmed||(int)GameGainSlider.Value!=active.GameGainDb);
        MicGainApply.IsEnabled=mic&&!gainBusy&&(!active!.MicGainConfirmed||(int)MicGainSlider.Value!=active.MicGainDb);
        GameGainStatus.Text=!game?"Unavailable · no active game/system input or audio not ready.":active!.GameGainConfirmed?"Applied: "+GainText(active.GameGainDb):"Last change not confirmed. Apply an absolute value again.";
        MicGainStatus.Text=!mic?"Unavailable · no active microphone or audio not ready.":(active!.MicrophoneMuted?"MUTED · ":"LIVE · ")+(active.MicGainConfirmed?"Applied: "+GainText(active.MicGainDb):"Last gain not confirmed. Apply again.");
        MixerMuteToggle.Content=MicrophoneToggle.Content;
        MixerMuteToggle.IsEnabled=MicrophoneToggle.IsEnabled;
    }
    private async void ApplyLiveGain(object sender,RoutedEventArgs e)=>await ChangeLiveGain(sender,false);
    private async void ResetLiveGain(object sender,RoutedEventArgs e)=>await ChangeLiveGain(sender,true);
    private async Task ChangeLiveGain(object sender,bool reset)
    {
        if(sender is not Button b||gainBusy||session is not {} active)return;
        bool mic=b.Tag?.ToString()=="mic";
        if(!(mic?active.CanAdjustMicGain:active.CanAdjustGameGain))return;
        var slider=mic?MicGainSlider:GameGainSlider;
        if(reset)slider.Value=0;
        int desired=(int)slider.Value;
        gainBusy=true;RenderLiveAudioMixer(active);
        try{await active.SetAudioGainAsync(mic,desired);}
        finally{gainBusy=false;RenderLiveAudioMixer(session);}
    }
}

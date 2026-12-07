using System.Globalization;

namespace StreamSys32.Studio;

public static class MicrophoneMix
{
    public const int MinGainDb=-30,MaxGainDb=20;
    public static bool ValidGain(int db)=>db is >=MinGainDb and <=MaxGainDb;
    public static string GainValue(int db)
    {
        if(!ValidGain(db))throw new ArgumentOutOfRangeException(nameof(db));
        return db.ToString(CultureInfo.InvariantCulture)+"dB";
    }
    public static string GainCommand(bool microphone,int db)=>"volume@"+(microphone?"micgain":"gamegain")+" volume "+GainValue(db);
    public static string MuteCommand(bool muted)=>"volume@microphone volume "+(muted?"0":"1");

    // Retain the original entry point for older callers and smoke tests.
    public static string Build(int microphoneInput,int port,bool muted,bool mixOther,int feeds)
        =>BuildMixer(microphoneInput,port,muted,mixOther,feeds);
    public static string BuildMixer(int microphoneInput,int port,bool muted,bool gameAudio,int feeds,int gameGainDb=0,int micGainDb=0)
    {
        bool microphone=microphoneInput>=2;
        if((!microphone&&microphoneInput!=-1)||(!microphone&&!gameAudio)||port is <0 or >65535||feeds is <1 or >BitrateGroups.MaxFeeds)
            throw new ArgumentException("Invalid audio mixer graph.");
        string control=port==0?"":$"azmq=bind_address='tcp\\://127.0.0.1\\:{port}',";
        const string format="aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,";
        var graph=new List<string>();
        // Exactly one command socket, spanning the entire filter graph. Gain
        // and mute are separate filters, so a gain change can never unmute.
        if(gameAudio)graph.Add("[1:a]"+format+control+"volume@gamegain="+GainValue(gameGainDb)+"[game]");
        if(microphone)graph.Add($"[{microphoneInput}:a]"+format+(gameAudio?"":control)+"volume@micgain="+GainValue(micGainDb)+",volume@microphone="+(muted?"0":"1")+"[mic]");
        string source=gameAudio?"game":"mic";
        if(gameAudio&&microphone){graph.Add("[game][mic]amix=inputs=2:duration=longest:normalize=0[mixed]");source="mixed";}
        // Disable automatic make-up gain; bound the sum before AAC encoding.
        graph.Add("["+source+"]alimiter=limit=0.95:level=0[limited]");
        graph.Add("[limited]"+(feeds==1?"anull[aout0]":"asplit="+feeds+string.Concat(Enumerable.Range(0,feeds).Select(i=>$"[aout{i}]"))));
        return string.Join(";",graph);
    }
}

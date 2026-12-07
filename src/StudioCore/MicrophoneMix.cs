namespace StreamSys32.Studio;

public static class MicrophoneMix
{
    public static string Build(int microphoneInput,int port,bool muted,bool mixOther,int feeds)
    {
        if(microphoneInput<2||port is <0 or >65535||feeds is <1 or >2)throw new ArgumentException("Invalid microphone graph.");
        string control=port==0?"":$"azmq=bind_address='tcp\\://127.0.0.1\\:{port}',";
        string graph=$"[{microphoneInput}:a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,{control}volume@microphone={(muted?0:1)}[mic]";
        string source="mic";
        if(mixOther)
        {
            graph+=";[1:a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[other];[other][mic]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.95[mixed]";
            source="mixed";
        }
        return graph+$";[{source}]"+(feeds==1?"anull[aout0]":"asplit=2[aout0][aout1]");
    }
}

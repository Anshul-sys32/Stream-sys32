using System.IO;
using System.Media;

namespace StreamSys32.Desktop;

internal sealed class SceneTransitionCue:IDisposable
{
    private readonly object gate=new();
    private readonly byte[] pcm;
    private readonly bool outgoing;
    private readonly MemoryStream? wave;
    private readonly SoundPlayer? player;
    private int position;
    private bool disposed;
    private SceneTransitionCue(byte[] data,bool outgoing)
    {
        pcm=data;position=data.Length;this.outgoing=outgoing;
        if(!outgoing)
        {
            wave=new MemoryStream();
            using(var w=new BinaryWriter(wave,System.Text.Encoding.ASCII,true))
            {
                w.Write("RIFF"u8);w.Write(36+pcm.Length);w.Write("WAVEfmt "u8);w.Write(16);
                w.Write((short)1);w.Write((short)2);w.Write(48000);w.Write(192000);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(pcm.Length);w.Write(pcm);
            }
            wave.Position=0;player=new SoundPlayer(wave);player.Load();
        }
    }
    internal static SceneTransitionCue Load(string path,bool outgoing,double volume)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||Path.GetPathRoot(path) is not {Length:3}||!double.IsFinite(volume)||volume<0||volume>100)throw new ArgumentException("Invalid local sound.");
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <44 or >600000)throw new ArgumentException("WAV size invalid.");
        byte[] bytes=new byte[(int)input.Length];input.ReadExactly(bytes);
        byte[] pcm=StreamSys32.Studio.SceneCuePcm.Decode(bytes,volume);
        return new(pcm,outgoing);
    }
    internal void Trigger()
    {
        lock(gate){if(disposed)return;if(outgoing)position=0;else{player!.Stop();player.Play();}NativeDiagnosticLog.Write("native.scene.cue",outgoing?1:0,pcm.Length/4);}
    }
    internal void Mix(byte[] block)
    {
        if(!outgoing)return;
        lock(gate)
        {
            if(disposed||position>=pcm.Length)return;
            position=StreamSys32.Studio.SceneCuePcm.Mix(block,pcm,position);
        }
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;position=pcm.Length;try{player?.Stop();}catch{}player?.Dispose();wave?.Dispose();Array.Clear(pcm);}
    }
}

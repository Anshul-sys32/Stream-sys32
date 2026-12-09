using System.Buffers.Binary;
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
        var b=bytes.AsSpan();
        if(!b[..4].SequenceEqual("RIFF"u8)||!b.Slice(8,4).SequenceEqual("WAVE"u8)||BinaryPrimitives.ReadUInt32LittleEndian(b[4..])!=b.Length-8)throw new ArgumentException("Invalid WAV header.");
        bool format=false;byte[]? pcm=null;
        for(int at=12;at+8<=b.Length;)
        {
            uint raw=BinaryPrimitives.ReadUInt32LittleEndian(b[(at+4)..]);if(raw>(uint)(b.Length-at-8))throw new ArgumentException("Invalid WAV chunk.");
            int len=(int)raw;var id=b.Slice(at,4);var chunk=b.Slice(at+8,len);
            if(id.SequenceEqual("fmt "u8))
            {
                if(format||len!=16||BinaryPrimitives.ReadUInt16LittleEndian(chunk)!=1||BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..])!=2||
                    BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..])!=48000||BinaryPrimitives.ReadUInt32LittleEndian(chunk[8..])!=192000||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..])!=4||BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..])!=16)throw new ArgumentException("Use 48 kHz, 16-bit stereo PCM WAV.");
                format=true;
            }
            else if(id.SequenceEqual("data"u8))
            {
                if(pcm!=null||len<4||len>576000||len%4!=0)throw new ArgumentException("Sound must be at most three seconds.");
                pcm=chunk.ToArray();
            }
            at+=8+len+(len&1);if(at>b.Length)throw new ArgumentException("Invalid WAV padding.");
        }
        if(!format||pcm==null)throw new ArgumentException("WAV PCM missing.");
        // Apply configured volume plus a short anti-click ramp at the edges.
        int frames=pcm.Length/4;
        for(int i=0;i<frames;i++)
        {
            double gain=volume/100*Math.Min(1,Math.Min(i,frames-1-i)/240.0);
            for(int ch=0;ch<2;ch++){var sample=pcm.AsSpan(i*4+ch*2,2);BinaryPrimitives.WriteInt16LittleEndian(sample,(short)Math.Round(BinaryPrimitives.ReadInt16LittleEndian(sample)*gain));}
        }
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
            int count=Math.Min(block.Length,pcm.Length-position)&~1;
            for(int i=0;i<count;i+=2)
            {
                int value=BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(i,2))+BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(position+i,2));
                BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(i,2),(short)Math.Clamp(value,-31130,31130));
            }
            position+=count;
        }
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;position=pcm.Length;try{player?.Stop();}catch{}player?.Dispose();wave?.Dispose();Array.Clear(pcm);}
    }
}

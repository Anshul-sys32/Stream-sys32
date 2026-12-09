using System.Buffers.Binary;

namespace StreamSys32.Studio;

/// <summary>Bounded, non-executable short PCM transition cues; independent of capture devices.</summary>
public static class SceneCuePcm
{
    public static byte[] Decode(byte[] bytes,double volume)
    {
        if(bytes.Length is <44 or >600000||!double.IsFinite(volume)||volume<0||volume>100)throw new ArgumentException("Invalid WAV or volume.");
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
        return pcm;
    }
    public static int Mix(Span<byte> block,ReadOnlySpan<byte> pcm,int position)
    {
        if(position<0||position>pcm.Length||position%2!=0||block.Length%2!=0||pcm.Length%2!=0)throw new ArgumentException("Invalid PCM position.");
        int count=Math.Min(block.Length,pcm.Length-position);
        for(int i=0;i<count;i+=2)
        {
            int value=BinaryPrimitives.ReadInt16LittleEndian(block.Slice(i,2))+BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(position+i,2));
            BinaryPrimitives.WriteInt16LittleEndian(block.Slice(i,2),(short)Math.Clamp(value,-31130,31130));
        }
        return position+count;
    }
}

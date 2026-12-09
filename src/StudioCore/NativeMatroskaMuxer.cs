using System.Buffers.Binary;
using System.Text;

namespace StreamSys32.Studio;

/// <summary>Streaming Matroska writer for native H.264 (no B frames) and AAC-LC.
/// Unknown-length Segment/Clusters permit recovery without a seek or external process.
/// No Cues or Duration index: players may scan to seek.</summary>
public static class NativeMatroskaMuxer
{
    public sealed record Result(int Video,int Audio);
    private static byte[] Id(uint value)
    {
        Span<byte> data=stackalloc byte[4];BinaryPrimitives.WriteUInt32BigEndian(data,value);
        int first=0;while(first<3&&data[first]==0)first++;return data[first..].ToArray();
    }
    private static byte[] Size(ulong value)
    {
        int n=1;while(n<8&&value>=((1UL<<(7*n))-1))n++;
        if(value>=((1UL<<56)-1))throw new ArgumentOutOfRangeException(nameof(value));
        var data=new byte[n];for(int i=n-1;i>=0;i--){data[i]=(byte)value;value>>=8;}
        data[0]|=(byte)(1<<(8-n));return data;
    }
    private static byte[] Join(params byte[][] values)
    {
        using var s=new MemoryStream();foreach(var value in values)s.Write(value);return s.ToArray();
    }
    private static byte[] Element(uint id,byte[] data)=>Join(Id(id),Size((ulong)data.Length),data);
    private static byte[] U(uint id,ulong value)
    {
        Span<byte> data=stackalloc byte[8];BinaryPrimitives.WriteUInt64BigEndian(data,value);
        int first=0;while(first<7&&data[first]==0)first++;return Element(id,data[first..].ToArray());
    }
    private static byte[] S(uint id,string value)=>Element(id,Encoding.ASCII.GetBytes(value));
    private static byte[] F(uint id,double value)
    {var data=new byte[8];BinaryPrimitives.WriteInt64BigEndian(data,BitConverter.DoubleToInt64Bits(value));return Element(id,data);}
    private static byte[] Master(uint id,params byte[][] children)=>Element(id,Join(children));
    private static byte[] Unknown(uint id)=>Join(Id(id),[1,255,255,255,255,255,255,255]);
    private static byte[] Headers(int width,int height,byte[] avcc,byte[] asc)
    {
        var ebml=Master(0x1a45dfa3,U(0x4286,1),U(0x42f7,1),U(0x42f2,4),U(0x42f3,8),S(0x4282,"matroska"),U(0x4287,4),U(0x4285,2));
        var info=Master(0x1549a966,U(0x2ad7b1,1_000_000),S(0x4d80,"Stream-sys32"),S(0x5741,"Stream-sys32"));
        var video=Master(0xae,U(0xd7,1),U(0x73c5,1),U(0x83,1),U(0x9c,0),S(0x86,"V_MPEG4/ISO/AVC"),Element(0x63a2,avcc),Master(0xe0,U(0xb0,(ulong)width),U(0xba,(ulong)height)));
        var audio=Master(0xae,U(0xd7,2),U(0x73c5,2),U(0x83,2),U(0x9c,0),S(0x86,"A_AAC"),Element(0x63a2,asc),Master(0xe1,F(0xb5,48000),U(0x9f,2)));
        return Join(ebml,Unknown(0x18538067),info,Master(0x1654ae6b,video,audio));
    }
    public static async Task<Result> WriteAsync(Stream flvInput,Stream output,int width,int height,CancellationToken ct)
    {
        if((width,height) is not ((1280,720) or (1920,1080) or (720,1280) or (1080,1920)))throw new ArgumentException("Invalid native recording dimensions.");
        var reader=await FlvStream.OpenAsync(flvInput,ct);
        byte[]? avcc=null,asc=null;bool started=false,cluster=false;uint origin=0,last=0;int video=0,audio=0;
        while(await reader.ReadAsync(ct) is {} p)
        {
            if(p.Type==18)continue;
            int offset=p.Type==9?16:13;
            if(p.Raw.Length<=offset+4)throw new InvalidDataException("Empty native recording packet.");
            int size=p.Raw.Length-offset-4;
            if(p.Raw[12]==0)
            {
                var config=p.Raw.AsSpan(offset,size).ToArray();
                if(p.Type==9)
                {
                    if(config.Length<7||config[0]!=1||(config[4]&3)!=3||avcc!=null&&!avcc.SequenceEqual(config))throw new InvalidDataException("Invalid or changed AVC configuration.");
                    avcc=config;
                }
                else
                {
                    if(!config.SequenceEqual(new byte[]{0x11,0x90})||asc!=null&&!asc.SequenceEqual(config))throw new InvalidDataException("Unsupported AAC configuration.");
                    asc=config;
                }
                continue;
            }
            if(p.Raw[12]!=1||p.Type==9&&(p.Raw[13]!=0||p.Raw[14]!=0||p.Raw[15]!=0))throw new InvalidDataException("Unsupported native recording packet or reordered frame.");
            if(!started)
            {
                if(avcc==null||asc==null)throw new InvalidDataException("Missing native recording configuration.");
                await output.WriteAsync(Headers(width,height,avcc,asc),ct);started=true;
            }
            if(p.Type==9&&video==0&&!p.IsKeyframe)throw new InvalidDataException("Recording requires a first IDR.");
            if(cluster&&p.Timestamp<last)throw new InvalidDataException("Native recording timestamps moved backwards.");
            if(!cluster||p.Timestamp-origin>=10000||p.IsKeyframe&&p.Timestamp-origin>=2000)
            {
                origin=p.Timestamp;cluster=true;
                await output.WriteAsync(Join(Unknown(0x1f43b675),U(0xe7,origin)),ct);
            }
            last=p.Timestamp;int delta=checked((int)(p.Timestamp-origin));
            if(delta>short.MaxValue)throw new InvalidDataException("Native recording cluster overflow.");
            byte[] prefix=[p.Type==9?(byte)0x81:(byte)0x82,(byte)(delta>>8),(byte)delta,(p.Type==8||p.IsKeyframe)?(byte)0x80:(byte)0];
            await output.WriteAsync(Join(Id(0xa3),Size((ulong)size+4),prefix),ct);
            await output.WriteAsync(p.Raw.AsMemory(offset,size),ct);
            if(p.Type==9)video++;else audio++;
        }
        if(video==0||audio==0)throw new InvalidDataException("Native recording contains no complete A/V media.");
        await output.FlushAsync(ct);return new(video,audio);
    }
}

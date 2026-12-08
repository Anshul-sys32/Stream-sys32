using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace StreamSys32.Studio;

/// <summary>In-process RTMP publisher. The caller owns authenticated/bound transport
/// (including TLS), cancellation, and reconnect. No connection or route fallback.
/// Adapted from the project's existing Android RTMP publisher.</summary>
public sealed class NativeRtmpPublisher(Stream transport) : IDisposable
{
    private const int Limit=4*1024*1024;
    private readonly SemaphoreSlim sendGate=new(1,1);
    private readonly Dictionary<int,Chunk> chunks=new();
    private int outChunk=128,inChunk=128,streamId;
    private long received,lastAck;
    private uint ackWindow;
    private bool ready;
    private sealed class Chunk
    {
        public uint Timestamp,Delta;
        public int Length,Type,Stream,Offset;
        public bool Extended;
        public byte[] Data=[];
    }
    private sealed record Message(int Type,int Stream,uint Timestamp,byte[] Data);
    private static int U24(ReadOnlySpan<byte> b)=>b[0]<<16|b[1]<<8|b[2];
    private static void U24(Span<byte> b,int n){b[0]=(byte)(n>>16);b[1]=(byte)(n>>8);b[2]=(byte)n;}
    private async Task<byte[]> Read(int count,CancellationToken ct)
    {
        var b=new byte[count];await ReadInto(b,ct);return b;
    }
    private async Task ReadInto(Memory<byte> b,CancellationToken ct)
    {
        await transport.ReadExactlyAsync(b,ct);received+=b.Length;
    }
    private async Task<int> Byte(CancellationToken ct)=>(await Read(1,ct))[0];
    private async Task<uint> Read32(CancellationToken ct)=>BinaryPrimitives.ReadUInt32BigEndian(await Read(4,ct));
    private static byte[] BE(uint value){var b=new byte[4];BinaryPrimitives.WriteUInt32BigEndian(b,value);return b;}
    private async Task Send(int type,int stream,uint timestamp,byte[] data,int csid,CancellationToken ct)
    {
        if(data.Length>Limit||csid is <2 or >63)throw new InvalidDataException("Invalid RTMP outbound message.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(5));var token=deadline.Token;
        await sendGate.WaitAsync(token);
        try
        {
            bool extended=timestamp>=0xffffff;
            var head=new byte[extended?16:12];head[0]=(byte)csid;U24(head.AsSpan(1),extended?0xffffff:(int)timestamp);U24(head.AsSpan(4),data.Length);
            head[7]=(byte)type;BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(8),stream);
            if(extended)BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12),timestamp);
            await transport.WriteAsync(head,token);
            var continuation=new byte[extended?5:1];continuation[0]=(byte)(0xc0|csid);
            if(extended)BinaryPrimitives.WriteUInt32BigEndian(continuation.AsSpan(1),timestamp);
            for(int offset=0;offset<data.Length;)
            {
                if(offset!=0)await transport.WriteAsync(continuation,token);
                int n=Math.Min(outChunk,data.Length-offset);
                await transport.WriteAsync(data.AsMemory(offset,n),token);offset+=n;
            }
            await transport.FlushAsync(token);
        }
        finally{sendGate.Release();}
    }
    private void Allocate(Chunk c)
    {
        if(c.Length<0||c.Length>Limit||chunks.Values.Sum(x=>(long)x.Data.Length)-c.Data.Length+c.Length>8L*1024*1024)
            throw new InvalidDataException("RTMP inbound bound exceeded.");
        c.Data=new byte[c.Length];c.Offset=0;
    }
    private async Task<Message> ReadMessage(CancellationToken ct)
    {
        while(true)
        {
            int basic=await Byte(ct),format=basic>>6,id=basic&63;
            if(id==0)id=64+await Byte(ct);
            else if(id==1)id=64+await Byte(ct)+((await Byte(ct))<<8);
            if(!chunks.TryGetValue(id,out var c))
            {
                if(format!=0||chunks.Count>=64)throw new InvalidDataException("Invalid RTMP chunk stream.");
                c=new Chunk();chunks.Add(id,c);
            }
            if(format!=3)
            {
                if(c.Offset!=c.Length)throw new InvalidDataException("Interrupted RTMP chunk.");
                int time=U24(await Read(3,ct));
                if(format<=1){c.Length=U24(await Read(3,ct));c.Type=await Byte(ct);}
                if(format==0)c.Stream=BinaryPrimitives.ReadInt32LittleEndian(await Read(4,ct));
                c.Extended=time==0xffffff;
                uint value=c.Extended?await Read32(ct):(uint)time;
                if(format==0){c.Timestamp=value;c.Delta=0;}
                else{c.Delta=value;c.Timestamp=unchecked(c.Timestamp+value);}
                Allocate(c);
            }
            else
            {
                if(c.Extended)_=await Read32(ct);
                if(c.Offset==c.Length){c.Timestamp=unchecked(c.Timestamp+c.Delta);Allocate(c);}
            }
            int n=Math.Min(inChunk,c.Length-c.Offset);
            await ReadInto(c.Data.AsMemory(c.Offset,n),ct);c.Offset+=n;
            if(ackWindow>0&&received-lastAck>=ackWindow)
            {
                await Send(3,0,0,BE(unchecked((uint)received)),2,ct);lastAck=received;
            }
            if(c.Offset==c.Length){var result=new Message(c.Type,c.Stream,c.Timestamp,c.Data);c.Data=[];return result;}
        }
    }
    private async Task Control(Message m,CancellationToken ct)
    {
        switch(m.Type)
        {
            case 1:
                if(m.Data.Length!=4)throw new InvalidDataException();
                uint size=BinaryPrimitives.ReadUInt32BigEndian(m.Data);
                if(size is <1 or >1048576)throw new InvalidDataException("RTMP chunk size out of range.");
                inChunk=(int)size;break;
            case 2:
                if(m.Data.Length==4&&chunks.TryGetValue(BinaryPrimitives.ReadInt32BigEndian(m.Data),out var c)){c.Offset=c.Length;c.Data=[];}
                break;
            case 4:
                if(m.Data.Length>=6&&BinaryPrimitives.ReadUInt16BigEndian(m.Data)==6)
                {
                    var pong=(byte[])m.Data.Clone();pong[0]=0;pong[1]=7;await Send(4,0,0,pong,2,ct);
                }
                break;
            case 5:
            case 6:
                if(m.Data.Length>=4&&(m.Type==5||ackWindow==0))ackWindow=BinaryPrimitives.ReadUInt32BigEndian(m.Data);
                break;
        }
    }
    private static List<object?>? Commands(Message m)
    {
        if(m.Type is not (17 or 20))return null;
        using var input=new MemoryStream(m.Data,false);
        if(m.Type==17&&input.ReadByte()!=0)throw new InvalidDataException("Unsupported AMF3.");
        var values=new List<object?>();
        while(input.Position<input.Length)
        {
            if(values.Count>=64)throw new InvalidDataException("AMF command bound exceeded.");
            values.Add(ReadAmf(input,0));
        }
        return values;
    }
    private static string? Status(List<object?> v)=>v.OfType<Dictionary<string,object?>>().Select(d=>d.GetValueOrDefault("code") as string).LastOrDefault(x=>x!=null);
    private static bool Rejected(List<object?> v)=>Equals(v.FirstOrDefault(),"_error")||Status(v) is {} s&&
        (s.EndsWith("Failed",StringComparison.Ordinal)||s.EndsWith("BadName",StringComparison.Ordinal)||s.EndsWith("Denied",StringComparison.Ordinal)||s.EndsWith("Stop",StringComparison.Ordinal));
    private async Task Command(int stream,CancellationToken ct,params object?[] values)
    {
        using var data=new MemoryStream();foreach(var value in values)WriteAmf(data,value);
        await Send(20,stream,0,data.ToArray(),3,ct);
    }
    private async Task<List<object?>> Result(double tx,CancellationToken ct)
    {
        while(true)
        {
            var m=await ReadMessage(ct);await Control(m,ct);var v=Commands(m);
            if(v==null)continue;
            if(Rejected(v))throw new IOException("RTMP command rejected.");
            if(v.Count>1&&Equals(v[1],tx)&&Equals(v[0],"_result"))return v;
        }
    }
    public async Task ConnectAsync(string app,string tcUrl,string key,CancellationToken ct)
    {
        if(ready||string.IsNullOrWhiteSpace(app)||string.IsNullOrWhiteSpace(key)||app.Length>512||tcUrl.Length>1024||key.Length>2048)
            throw new ArgumentException("Invalid RTMP target.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(20));var token=deadline.Token;
        var handshake=new byte[1537];RandomNumberGenerator.Fill(handshake.AsSpan(9));handshake[0]=3;
        await transport.WriteAsync(handshake,token);await transport.FlushAsync(token);
        if(await Byte(token)!=3)throw new IOException("Unsupported RTMP version.");
        var s1=await Read(1536,token);_=await Read(1536,token);
        await transport.WriteAsync(s1,token);await transport.FlushAsync(token);
        await Send(1,0,0,BE(4096),2,token);outChunk=4096;
        await Command(0,token,"connect",1.0,new Dictionary<string,object?>{
            ["app"]=app,["type"]="nonprivate",["flashVer"]="FMLE/3.0 (compatible; Stream-sys32)",["tcUrl"]=tcUrl,
            ["fpad"]=false,["capabilities"]=15.0,["audioCodecs"]=4071.0,["videoCodecs"]=252.0,["videoFunction"]=1.0,["objectEncoding"]=0.0});
        await Result(1.0,token);
        await Command(0,token,"releaseStream",0.0,null,key);
        await Command(0,token,"FCPublish",0.0,null,key);
        await Command(0,token,"createStream",2.0,null);
        var result=await Result(2.0,token);
        if(result.Count<4||result[3] is not double id||!double.IsFinite(id)||id<1||id>int.MaxValue||id!=Math.Truncate(id))throw new IOException("Invalid RTMP stream ID.");
        streamId=(int)id;await Command(streamId,token,"publish",0.0,null,key,"live");
        while(true)
        {
            var m=await ReadMessage(token);await Control(m,token);var v=Commands(m);
            if(v==null)continue;
            if(Rejected(v))throw new IOException("RTMP publishing rejected.");
            if(Status(v)=="NetStream.Publish.Start"){ready=true;return;}
        }
    }
    public async Task RunControlAsync(CancellationToken ct)
    {
        if(!ready)throw new InvalidOperationException();
        while(!ct.IsCancellationRequested)
        {
            var m=await ReadMessage(ct);await Control(m,ct);var v=Commands(m);
            if(v!=null&&Rejected(v))throw new IOException("RTMP publishing terminated.");
        }
    }
    public Task PublishFlvTagAsync(byte[] tag,CancellationToken ct)
    {
        if(!ready||tag.Length<16||tag[0] is not (8 or 9 or 18)||U24(tag.AsSpan(8))!=0)throw new InvalidDataException("Invalid FLV tag.");
        int len=U24(tag.AsSpan(1));
        if(len>Limit||tag.Length!=len+15||BinaryPrimitives.ReadUInt32BigEndian(tag.AsSpan(len+11))!=(uint)(len+11))
            throw new InvalidDataException("Invalid FLV length.");
        uint time=((uint)tag[7]<<24)|(uint)U24(tag.AsSpan(4));
        return Send(tag[0],streamId,time,tag.AsSpan(11,len).ToArray(),tag[0] switch{8=>4,9=>6,_=>5},ct);
    }
    private static int B(Stream s){int b=s.ReadByte();if(b<0)throw new EndOfStreamException();return b;}
    private static byte[] Bytes(Stream s,int n){if(n<0||n>65536)throw new InvalidDataException("AMF string bound.");var b=new byte[n];s.ReadExactly(b);return b;}
    private static string Str(Stream s)=>Encoding.UTF8.GetString(Bytes(s,B(s)<<8|B(s)));
    private static object? ReadAmf(Stream s,int depth,int type=-1)
    {
        if(depth>8)throw new InvalidDataException("AMF depth.");
        type=type<0?B(s):type;
        switch(type)
        {
            case 0:return BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(Bytes(s,8)));
            case 1:return B(s)!=0;
            case 2:return Str(s);
            case 3:
            case 8:
                if(type==8)_=Bytes(s,4);
                var d=new Dictionary<string,object?>();
                for(int i=0;i<=128;i++)
                {
                    string key=Str(s);int marker=B(s);
                    if(key.Length==0&&marker==9)return d;
                    if(i==128)break;
                    d[key]=ReadAmf(s,depth+1,marker);
                }
                throw new InvalidDataException("AMF object bound.");
            case 5:case 6:return null;
            case 10:
                int count=BinaryPrimitives.ReadInt32BigEndian(Bytes(s,4));
                if(count is <0 or >128)throw new InvalidDataException("AMF array bound.");
                var list=new List<object?>();for(int i=0;i<count;i++)list.Add(ReadAmf(s,depth+1));return list;
            case 11:var date=Bytes(s,8);_=Bytes(s,2);return BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(date));
            case 12:return Encoding.UTF8.GetString(Bytes(s,BinaryPrimitives.ReadInt32BigEndian(Bytes(s,4))));
            default:throw new InvalidDataException("Unsupported AMF type.");
        }
    }
    private static void WriteString(Stream s,string value)
    {
        var b=Encoding.UTF8.GetBytes(value);
        if(b.Length>65535)throw new InvalidDataException("AMF string bound.");
        s.WriteByte((byte)(b.Length>>8));s.WriteByte((byte)b.Length);s.Write(b);
    }
    private static void WriteAmf(Stream s,object? value)
    {
        switch(value)
        {
            case null:s.WriteByte(5);break;
            case double d:s.WriteByte(0);var b=new byte[8];BinaryPrimitives.WriteInt64BigEndian(b,BitConverter.DoubleToInt64Bits(d));s.Write(b);break;
            case bool flag:s.WriteByte(1);s.WriteByte(flag?(byte)1:(byte)0);break;
            case string text:s.WriteByte(2);WriteString(s,text);break;
            case Dictionary<string,object?> map:
                s.WriteByte(3);foreach(var (key,v) in map){WriteString(s,key);WriteAmf(s,v);}
                s.WriteByte(0);s.WriteByte(0);s.WriteByte(9);break;
            default:throw new ArgumentException("Unsupported AMF value.");
        }
    }
    public void Dispose()=>sendGate.Dispose();
}

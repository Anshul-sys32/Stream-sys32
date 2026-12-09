using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using StreamSys32.Studio;

internal static class NativeRtmpTests
{
    static void Assert(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static async Task<byte[]> Read(Stream s,int count,CancellationToken ct){var data=new byte[count];await s.ReadExactlyAsync(data,ct);return data;}
    static int U24(byte[] x,int i)=>x[i]<<16|x[i+1]<<8|x[i+2];
    static async Task<(int type,int stream,byte[] body)> Message(Stream s,int chunk,CancellationToken ct)
    {
        var h=await Read(s,12,ct);Assert(h[0] is >=2 and <64,"Expected fresh RTMP header.");
        int len=U24(h,4);Assert(len<=65536,"Fixture message bound.");
        var body=new byte[len];
        for(int i=0;i<len;)
        {
            if(i>0)Assert((await Read(s,1,ct))[0]==(0xc0|h[0]),"Expected RTMP continuation.");
            int n=Math.Min(chunk,len-i);await s.ReadExactlyAsync(body.AsMemory(i,n),ct);i+=n;
        }
        return(h[7],BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(8)),body);
    }
    static void Text(Stream s,string text)
    {
        byte[] b=Encoding.UTF8.GetBytes(text);s.WriteByte((byte)(b.Length>>8));s.WriteByte((byte)b.Length);s.Write(b);
    }
    static void AmfString(Stream s,string text){s.WriteByte(2);Text(s,text);}
    static void AmfNumber(Stream s,double v){s.WriteByte(0);var b=new byte[8];BinaryPrimitives.WriteInt64BigEndian(b,BitConverter.DoubleToInt64Bits(v));s.Write(b);}
    static byte[] Result(double tx,double? id=null)
    {
        using var s=new MemoryStream();AmfString(s,"_result");AmfNumber(s,tx);s.WriteByte(5);if(id.HasValue)AmfNumber(s,id.Value);else s.WriteByte(5);return s.ToArray();
    }
    static byte[] Status(string code)
    {
        using var s=new MemoryStream();AmfString(s,"onStatus");AmfNumber(s,0);s.WriteByte(5);s.WriteByte(3);Text(s,"code");AmfString(s,code);s.Write(new byte[]{0,0,9});return s.ToArray();
    }
    static async Task Send(Stream s,int type,byte[] body,CancellationToken ct)
    {
        var h=new byte[12];h[0]=3;h[4]=(byte)(body.Length>>16);h[5]=(byte)(body.Length>>8);h[6]=(byte)body.Length;h[7]=(byte)type;
        await s.WriteAsync(h,ct);
        for(int i=0;i<body.Length;)
        {
            if(i!=0)await s.WriteAsync(new byte[]{0xc3},ct);
            int n=Math.Min(128,body.Length-i);await s.WriteAsync(body.AsMemory(i,n),ct);i+=n;
        }
        await s.FlushAsync(ct);
    }
    public static async Task Run()
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));var ct=deadline.Token;
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start(1);
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        var payload=new byte[5000];Array.Fill(payload,(byte)0x55);
        var tag=NativeFlvMuxer.AacAccessUnit(payload,20).Raw;
        async Task Server()
        {
            using var peer=await listener.AcceptTcpClientAsync(ct);using var stream=peer.GetStream();
            var c=await Read(stream,1537,ct);Assert(c[0]==3,"RTMP C0");
            var response=new byte[3073];response[0]=3;c.AsSpan(1).CopyTo(response.AsSpan(1537));await stream.WriteAsync(response,ct);
            _=await Read(stream,1536,ct);
            var chunk=await Message(stream,128,ct);Assert(chunk.type==1&&BinaryPrimitives.ReadInt32BigEndian(chunk.body)==4096,"Native chunk negotiation.");
            var connect=await Message(stream,4096,ct);Assert(connect.type==20&&Encoding.UTF8.GetString(connect.body).Contains("connect"),"Native connect command.");
            await Send(stream,20,Result(1),ct);
            for(int i=0;i<3;i++)Assert((await Message(stream,4096,ct)).type==20,"Native publish setup command.");
            await Send(stream,20,Result(2,1),ct);
            var publish=await Message(stream,4096,ct);Assert(publish.stream==1&&Encoding.UTF8.GetString(publish.body).Contains("publish"),"Native publish command.");
            await Send(stream,20,Status("NetStream.Publish.Start"),ct);
            var media=await Message(stream,4096,ct);Assert(media.type==8&&media.stream==1&&media.body.SequenceEqual(tag.AsSpan(11,tag.Length-15).ToArray()),"Native RTMP AAC tag payload and chunk continuation.");
            await Send(stream,4,new byte[]{0,6,1,2,3,4},ct);
            var pong=await Message(stream,4096,ct);Assert(pong.type==4&&pong.body.SequenceEqual(new byte[]{0,7,1,2,3,4}),"Native RTMP ping response.");
        }
        var server=Server();
        using var client=new TcpClient();await client.ConnectAsync(IPAddress.Loopback,port,ct);
        using var publisher=new NativeRtmpPublisher(client.GetStream());
        await publisher.ConnectAsync("live","rtmp://127.0.0.1/live","synthetic-key",ct);
        await publisher.PublishFlvTagAsync(tag,ct);
        var control=publisher.RunControlAsync(ct);
        await server;
        client.Dispose();
        try{await control;}catch(IOException){}catch(ObjectDisposedException){}
        Console.WriteLine("Native RTMP protocol fixture passed.");
    }
}

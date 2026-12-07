using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace StreamSys32.Desktop;

// Never use the default Windows DNS path for a protected stream.
internal static class DedicatedDns
{
    internal static void Bind(Socket socket,AdapterChoice adapter)
    {
        socket.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(adapter.Index));
        socket.Bind(new IPEndPoint(adapter.Address,0));
    }
    internal static async Task<IPAddress[]> ResolveAsync(AdapterChoice adapter,string host,CancellationToken ct)
    {
        var nic=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.OperationalStatus==OperationalStatus.Up &&
            n.GetIPProperties().GetIPv4Properties()?.Index==adapter.Index &&
            n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(adapter.Address)));
        if(nic==null)throw new IOException("Streaming adapter is unavailable.");
        var servers=nic.GetIPProperties().DnsAddresses.Where(a=>a.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(a)).Distinct().ToArray();
        foreach(var server in servers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var id=(ushort)RandomNumberGenerator.GetInt32(65536);
                var query=Query(host,id);
                using var udp=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
                Bind(udp,adapter);
                await udp.ConnectAsync(new IPEndPoint(server,53),timeout.Token);
                await udp.SendAsync(query.AsMemory(),SocketFlags.None,timeout.Token);
                var response=new byte[4096];
                int size=await udp.ReceiveAsync(response.AsMemory(),SocketFlags.None,timeout.Token);
                var result=Parse(response.AsSpan(0,size),id,host);
                if(result.Length>0)return result;
            }
            catch when(!ct.IsCancellationRequested){}
        }
        ct.ThrowIfCancellationRequested();
        throw new IOException("No public IPv4 ingest address was resolved on the streaming adapter. Check its DNS or configure an explicit address.");
    }
    private static byte[] Query(string host,ushort id)
    {
        using var ms=new MemoryStream();
        var header=new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header,id);header[2]=1;header[5]=1;
        ms.Write(header);
        foreach(var label in host.TrimEnd('.').Split('.'))
        {
            var bytes=Encoding.ASCII.GetBytes(label);
            if(bytes.Length is <1 or >63)throw new IOException("Invalid ingest hostname.");
            ms.WriteByte((byte)bytes.Length);ms.Write(bytes);
        }
        ms.Write(new byte[]{0,0,1,0,1});
        return ms.ToArray();
    }
    private static ushort U16(ReadOnlySpan<byte> bytes,int at)=>BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(at,2));
    private static string ReadName(ReadOnlySpan<byte> b,ref int pos)
    {
        var labels=new List<string>();int cursor=pos;bool jumped=false;
        for(int hops=0;hops<128;hops++)
        {
            if(cursor>=b.Length)throw new IOException("Invalid DNS response.");
            int len=b[cursor++];
            if(len==0){if(!jumped)pos=cursor;return string.Join(".",labels);}
            if((len&192)==192)
            {
                if(cursor>=b.Length)throw new IOException("Invalid DNS pointer.");
                int pointer=((len&63)<<8)|b[cursor++];if(!jumped)pos=cursor;
                jumped=true;cursor=pointer;continue;
            }
            if(len>63||cursor+len>b.Length)throw new IOException("Invalid DNS label.");
            labels.Add(Encoding.ASCII.GetString(b.Slice(cursor,len)));cursor+=len;
        }
        throw new IOException("DNS name too complex.");
    }
    internal static IPAddress[] Parse(ReadOnlySpan<byte> bytes,ushort id,string host)
    {
        if(bytes.Length<12||U16(bytes,0)!=id||(U16(bytes,2)&0xFA0F)!=0x8000||U16(bytes,4)!=1)return Array.Empty<IPAddress>();
        int pos=12;string question=ReadName(bytes,ref pos);
        if(!question.Equals(host.TrimEnd('.'),StringComparison.OrdinalIgnoreCase)||U16(bytes,pos)!=1||U16(bytes,pos+2)!=1)return Array.Empty<IPAddress>();
        pos+=4;var addresses=new List<(string Name,IPAddress Address)>();var aliases=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<U16(bytes,6);i++)
        {
            string name=ReadName(bytes,ref pos);int type=U16(bytes,pos),klass=U16(bytes,pos+2),len=U16(bytes,pos+8);pos+=10;
            if(pos+len>bytes.Length)throw new IOException("Truncated DNS response.");
            if(klass==1&&type==1&&len==4)
            {
                var address=new IPAddress(bytes.Slice(pos,4));
                if(Public(address))addresses.Add((name,address));
            }
            else if(klass==1&&type==5){int aliasPos=pos;string alias=ReadName(bytes,ref aliasPos);if(aliasPos>pos+len)throw new IOException("Invalid CNAME.");aliases[name]=alias;}
            pos+=len;
        }
        var allowed=new HashSet<string>(StringComparer.OrdinalIgnoreCase){question};
        while(aliases.TryGetValue(question,out var alias)&&allowed.Add(alias))question=alias;
        return addresses.Where(a=>allowed.Contains(a.Name)).Select(a=>a.Address).Distinct().ToArray();
    }
    private static bool Public(IPAddress ip)
    {
        var b=ip.GetAddressBytes();
        return b.Length==4&&b[0] is >=1 and <=223&&b[0] is not (10 or 127)&&!(b[0]==172&&b[1] is >=16 and <=31)&&
            !(b[0]==192&&b[1]==168)&&!(b[0]==169&&b[1]==254)&&!(b[0]==100&&b[1] is >=64 and <=127)&&!(b[0]==198&&b[1] is 18 or 19);
    }
}

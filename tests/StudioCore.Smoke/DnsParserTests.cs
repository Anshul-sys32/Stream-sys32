using System.Buffers.Binary;
using System.Net;
using System.Text;

// Compile the real production resolver into this smoke test; only parsing is exercised,
// not Windows socket binding. No live DNS requests are made.
namespace StreamSys32.Desktop
{
    internal sealed record AdapterChoice(int Index,IPAddress Address,string Label);
}
internal static class DnsParserTests
{
    internal static void Run()
    {
        byte[] name={6,115,116,114,101,97,109,7,101,120,97,109,112,108,101,0};
        byte[] alias={4,101,100,103,101,7,101,120,97,109,112,108,101,0};
        const ushort id=0x1234;
        byte[] Response(params byte[][] answers)
        {
            var header=new byte[12];BinaryPrimitives.WriteUInt16BigEndian(header,id);
            header[2]=0x81;header[3]=0x80;header[5]=1;
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6),(ushort)answers.Length);
            return header.Concat(name).Concat(new byte[]{0,1,0,1}).Concat(answers.SelectMany(a=>a)).ToArray();
        }
        byte[] Record(byte[] owner,int type,byte[] data)
        {
            var fixedPart=new byte[10];fixedPart[1]=(byte)type;fixedPart[3]=1;
            BinaryPrimitives.WriteUInt16BigEndian(fixedPart.AsSpan(8),(ushort)data.Length);
            return owner.Concat(fixedPart).Concat(data).ToArray();
        }
        var pointer=new byte[]{0xc0,0x0c};
        void Check(bool ok,string message){if(!ok)throw new Exception(message);}
        var good=Response(Record(pointer,1,new byte[]{8,8,8,8}),Record(pointer,1,new byte[]{1,1,1,1}));
        var parsed=StreamSys32.Desktop.DedicatedDns.Parse(good,id,"stream.example");
        Check(parsed.Length==2,"Dedicated DNS must accept multiple public A answers.");
        Check(StreamSys32.Desktop.DedicatedDns.Parse(good,0,"stream.example").Length==0,"Reject unrelated transaction ID.");
        Check(StreamSys32.Desktop.DedicatedDns.Parse(good,id,"other.example").Length==0,"Reject unrelated question.");
        good[2]|=2;
        Check(StreamSys32.Desktop.DedicatedDns.Parse(good,id,"stream.example").Length==0,"Reject truncated UDP answers.");
        var privateOnly=Response(Record(pointer,1,new byte[]{192,168,1,1}));
        Check(StreamSys32.Desktop.DedicatedDns.Parse(privateOnly,id,"stream.example").Length==0,"Reject private ingest address.");
        var cname=Response(Record(pointer,5,alias),Record(alias,1,new byte[]{8,8,4,4}),Record(new byte[]{3,98,97,100,0},1,new byte[]{9,9,9,9}));
        var linked=StreamSys32.Desktop.DedicatedDns.Parse(cname,id,"stream.example");
        Check(linked.Length==1&&linked[0].Equals(IPAddress.Parse("8.8.4.4")),"Follow only the requested CNAME chain.");
        Console.WriteLine("Dedicated DNS parser smoke tests passed.");
    }
}

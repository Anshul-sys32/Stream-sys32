using System.IO;
using System.Threading.Channels;

namespace StreamSys32.Desktop;

// Bounded producer channel already owned by the recording sink; no extra media queue.
internal sealed class ChannelReadStream(ChannelReader<byte[]> reader):Stream
{
    private byte[]? current;private int offset;
    public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;
    public override long Length=>throw new NotSupportedException();
    public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)
    {
        if(buffer.IsEmpty)return 0;
        while(current==null||offset>=current.Length)
        {
            current=null;offset=0;
            if(!await reader.WaitToReadAsync(cancellationToken))return 0;
            if(reader.TryRead(out var bytes))current=bytes;
        }
        int n=Math.Min(buffer.Length,current.Length-offset);
        current.AsMemory(offset,n).CopyTo(buffer);offset+=n;return n;
    }
    public override int Read(byte[] buffer,int offset,int count)=>ReadAsync(buffer.AsMemory(offset,count)).AsTask().GetAwaiter().GetResult();
    public override void Flush(){}
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
    public override void SetLength(long value)=>throw new NotSupportedException();
    public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
}

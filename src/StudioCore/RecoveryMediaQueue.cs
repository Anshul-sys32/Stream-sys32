using System.Threading.Channels;
using System.Diagnostics;

namespace StreamSys32.Studio;

public sealed record RecoveryBufferStats(long Bytes,int Tags,long AgeMilliseconds,long DroppedTags);

/// <summary>Never blocks the encoder. Every discontinuity discards the entire attempt,
/// including any partial writes, and requires a new transport and fresh keyframe.</summary>
public sealed class RecoveryMediaQueue : IDisposable
{
    private sealed record Entry(byte[] Data,long Time);
    private readonly object gate=new();
    private readonly Channel<Entry> queue=Channel.CreateUnbounded<Entry>(new UnboundedChannelOptions{SingleReader=false,SingleWriter=false,AllowSynchronousContinuations=false});
    private readonly Queue<Entry> pending=new();
    private readonly Func<long> clock;
    private readonly long maxBytes,maxAge;
    private readonly int maxTags;
    private long bytes,dropped;
    private bool accepting,needsKeyframe=true,closed;
    private uint origin;
    private readonly CancellationTokenSource stop;
    public CancellationToken Token=>stop.Token;
    public RecoveryMediaQueue(CancellationToken cancellation,long maxBytes=4*1024*1024,int maxTags=1024,long maxAgeMilliseconds=2500,Func<long>? clock=null)
    {
        if(maxBytes<1||maxTags<1||maxAgeMilliseconds<1)throw new ArgumentOutOfRangeException();
        this.maxBytes=maxBytes;this.maxTags=maxTags;maxAge=maxAgeMilliseconds;
        this.clock=clock??(()=>Stopwatch.GetTimestamp()*1000/Stopwatch.Frequency);
        stop=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    }
    public void Ready(){lock(gate){if(!closed&&!stop.IsCancellationRequested)accepting=true;}}
    private long Age()=>pending.TryPeek(out var e)?Math.Max(0,clock()-e.Time):0;
    public RecoveryBufferStats Stats{get{lock(gate)return new(bytes,pending.Count,Age(),dropped);}}
    private void AbortLocked()
    {
        if(closed)return;
        closed=true;accepting=false;dropped+=pending.Count;
        pending.Clear();bytes=0;queue.Writer.TryComplete();
        while(queue.Reader.TryRead(out _)){}
        // Socket cancellation callbacks must not block capture distribution.
        _=stop.CancelAsync();
    }
    public void Abort(){lock(gate)AbortLocked();}
    public void Offer(FlvStream flv,FlvPacket packet)
    {
        lock(gate)
        {
            if(closed||!accepting||stop.IsCancellationRequested){dropped++;return;}
            if(Age()>=maxAge){dropped++;AbortLocked();return;}
            byte[][] data;
            if(needsKeyframe)
            {
                if(!packet.IsKeyframe||flv.VideoConfig==null){dropped++;return;}
                origin=packet.Timestamp;
                data=flv.Bootstrap(packet).ToArray();
            }
            else data=new[]{packet.AtTimestamp(packet.Timestamp>=origin?packet.Timestamp-origin:0)};
            if(bytes+data.Sum(b=>(long)b.Length)>maxBytes||pending.Count+data.Length>maxTags)
            {dropped+=data.Length;AbortLocked();return;}
            needsKeyframe=false;
            foreach(var part in data)
            {
                var e=new Entry(part,clock());pending.Enqueue(e);bytes+=part.Length;queue.Writer.TryWrite(e);
            }
        }
    }
    public async IAsyncEnumerable<byte[]> ReadAll([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        while(await queue.Reader.WaitToReadAsync(ct))
        {
            Entry? entry=null;
            lock(gate)
            {
                if(closed||Age()>=maxAge){AbortLocked();ct.ThrowIfCancellationRequested();yield break;}
                if(queue.Reader.TryRead(out var item))
                {entry=item;pending.Dequeue();bytes-=item.Data.Length;}
            }
            if(entry!=null)yield return entry.Data;
        }
    }
    public void Dispose(){lock(gate){AbortLocked();} /* linked cancellation is disposed after callbacks finish */ _=DisposeWhenCanceled();}
    private async Task DisposeWhenCanceled(){try{await stop.CancelAsync();}catch{}finally{stop.Dispose();}}
}

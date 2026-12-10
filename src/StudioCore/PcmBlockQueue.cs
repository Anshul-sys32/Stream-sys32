namespace StreamSys32.Studio;

// Fixed size bounded PCM FIFO. Producers may reuse their capture buffer immediately.
// Timestamps use a monotonic millisecond clock, not wall clock.
public sealed class PcmBlockQueue<T>(int blockBytes,int prefill,int capacity,int maxAgeMs)
{
    private readonly object gate=new();
    private readonly Queue<(byte[] Bytes,T Identity,long At)> blocks=new();
    private bool primed;
    private long underflows,overflows,expired;
    public (long Underflows,long Overflows,long Expired) Counters
    {get{lock(gate)return(underflows,overflows,expired);}}
    private void Drop()
    {var b=blocks.Dequeue();Array.Clear(b.Bytes);}
    public void Clear()
    {lock(gate){while(blocks.Count>0)Drop();primed=false;}}
    public void Offer(byte[] bytes,T identity,long now)
    {
        if(bytes.Length>blockBytes)throw new ArgumentException("Unexpected PCM block size.");
        lock(gate)
        {
            // Never carry captured samples from a previous approved application.
            if(blocks.Count>0&&!EqualityComparer<T>.Default.Equals(blocks.Peek().Identity,identity))
            {while(blocks.Count>0)Drop();primed=false;}
            if(blocks.Count==capacity){Drop();overflows++;}
            var copy=new byte[blockBytes];Buffer.BlockCopy(bytes,0,copy,0,bytes.Length);
            blocks.Enqueue((copy,identity,now));
        }
    }
    public bool Take(byte[] output,long now,out T identity)
    {
        if(output.Length!=blockBytes)throw new ArgumentException("Unexpected output block size.");
        lock(gate)
        {
            Array.Clear(output);identity=default!;
            while(blocks.Count>0&&now-blocks.Peek().At>maxAgeMs){Drop();expired++;primed=false;}
            if(!primed){if(blocks.Count<prefill)return false;primed=true;}
            if(blocks.Count==0){primed=false;underflows++;return false;}
            var b=blocks.Dequeue();Buffer.BlockCopy(b.Bytes,0,output,0,blockBytes);Array.Clear(b.Bytes);identity=b.Identity;return true;
        }
    }
}

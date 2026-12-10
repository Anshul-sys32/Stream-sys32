namespace StreamSys32.Studio;

// Fixed-size bounded PCM FIFO. Producers may reuse their capture buffer immediately.
// Timestamps use a monotonic millisecond clock, not wall clock.
public sealed class PcmBlockQueue<T>
{
    private readonly object gate=new();
    private readonly byte[][] blocks;
    private readonly T[] identities;
    private readonly long[] times;
    private readonly int blockBytes,prefill,capacity,maxAgeMs;
    private int head,count;
    private bool primed;
    private long underflows,overflows,expired;
    public PcmBlockQueue(int blockBytes,int prefill,int capacity,int maxAgeMs)
    {
        if(blockBytes<=0||prefill<1||capacity<prefill||maxAgeMs<=0)throw new ArgumentOutOfRangeException(nameof(capacity));
        this.blockBytes=blockBytes;this.prefill=prefill;this.capacity=capacity;this.maxAgeMs=maxAgeMs;
        blocks=Enumerable.Range(0,capacity).Select(_=>new byte[blockBytes]).ToArray();
        identities=new T[capacity];times=new long[capacity];
    }
    public (long Underflows,long Overflows,long Expired) Counters
    {get{lock(gate)return(underflows,overflows,expired);}}
    private void Drop()
    {Array.Clear(blocks[head]);identities[head]=default!;head=(head+1)%capacity;count--;}
    private void Reset()
    {while(count>0)Drop();primed=false;}
    public void Clear(){lock(gate)Reset();}
    public void Offer(byte[] bytes,T identity,long now)
    {
        if(bytes.Length>blockBytes)throw new ArgumentException("Unexpected PCM block size.");
        lock(gate)
        {
            // Never carry captured samples from a previous approved application.
            if(count>0&&!EqualityComparer<T>.Default.Equals(identities[head],identity))Reset();
            if(count==capacity){Drop();overflows++;}
            int tail=(head+count)%capacity;
            Array.Clear(blocks[tail]);Buffer.BlockCopy(bytes,0,blocks[tail],0,bytes.Length);
            identities[tail]=identity;times[tail]=now;count++;
        }
    }
    public bool Take(byte[] output,long now,out T identity)
    {
        if(output.Length!=blockBytes)throw new ArgumentException("Unexpected output block size.");
        lock(gate)
        {
            Array.Clear(output);identity=default!;
            while(count>0&&now-times[head]>maxAgeMs){Drop();expired++;primed=false;}
            if(!primed){if(count<prefill)return false;primed=true;}
            if(count==0){primed=false;underflows++;return false;}
            Buffer.BlockCopy(blocks[head],0,output,0,blockBytes);identity=identities[head];Drop();return true;
        }
    }
}

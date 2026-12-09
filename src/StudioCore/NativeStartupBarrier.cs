namespace StreamSys32.Studio;

/// <summary>Startup only: audio warm-up precedes the first video IDR; outputs
/// are not opened until the mux has successfully written both media tracks.</summary>
public sealed class NativeStartupBarrier
{
    private readonly TaskCompletionSource<bool> audio=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> media=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int tracks;
    public Task AudioReady=>audio.Task;
    public Task MediaReady=>media.Task;
    public bool MarkAudioReady()=>audio.TrySetResult(true);
    public bool MarkWritten(byte type)
    {
        int bit=type==8?1:type==9?2:0;
        if(bit==0)return false;
        int previous=Interlocked.Or(ref tracks,bit);
        return (previous|bit)==3&&media.TrySetResult(true);
    }
}

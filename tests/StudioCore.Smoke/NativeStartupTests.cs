using StreamSys32.Studio;

internal static class NativeStartupTests
{
    internal static async Task Run()
    {
        var barrier=new NativeStartupBarrier();
        if(barrier.AudioReady.IsCompleted||barrier.MediaReady.IsCompleted)throw new Exception("Startup initially blocked.");
        if(!barrier.MarkAudioReady()||barrier.MarkAudioReady()||!barrier.AudioReady.IsCompletedSuccessfully||barrier.MediaReady.IsCompleted)
            throw new Exception("PCM warm-up must not release relay output.");
        if(barrier.MarkWritten(9)||barrier.MarkWritten(9)||barrier.MarkWritten(18)||barrier.MediaReady.IsCompleted)
            throw new Exception("Video-only media must not release relay output.");
        if(!barrier.MarkWritten(8)||!barrier.MediaReady.IsCompletedSuccessfully||barrier.MarkWritten(9))
            throw new Exception("Both encoded tracks must release relay output exactly once.");
        var reverse=new NativeStartupBarrier();
        if(reverse.MarkWritten(8)||!reverse.MarkWritten(9))throw new Exception("Either encoded track may be written first.");
        var failure=new NativeWorkerFailure();
        var original=new IOException("first worker fault");
        if(failure.Signal.IsCompleted||failure.Worker!=0)throw new Exception("New failure latch must be empty.");
        if(!failure.TryReport(3,original)||failure.TryReport(4,new TaskCanceledException())||failure.Worker!=3)
            throw new Exception("Sibling cancellation replaced initial native failure.");
        await failure.Signal.WaitAsync(TimeSpan.FromSeconds(1));
        try{failure.ThrowIfReported();throw new Exception("Native failure was swallowed.");}
        catch(IOException ex) when(ReferenceEquals(ex,original)){}
        var raced=new NativeWorkerFailure();
        var winners=await Task.WhenAll(Enumerable.Range(1,16).Select(i=>Task.Run(()=>raced.TryReport(i,new IOException()))));
        if(winners.Count(x=>x)!=1||raced.Worker==0||!raced.Signal.IsCompleted)throw new Exception("Native failure race must have exactly one winner.");
        Console.WriteLine("Native first-failure propagation passed.");
    }
}

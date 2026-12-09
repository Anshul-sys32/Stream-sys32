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
        var rate=new NativeRateControl(4500);
        if(!rate.Request(6000)||rate.Applied!=4500||rate.Requested!=6000||rate.Request(0))throw new Exception("Native bitrate request must be separate from confirmation.");
        rate.Confirm(6000);if(rate.Applied!=6000)throw new Exception("Native bitrate confirmation failed.");
        var cadence=new NativeAdaptiveCadence(60);
        if(cadence.Observe(true,false)!=60||cadence.Observe(true,false)!=45||cadence.Observe(true,false)!=45||cadence.Observe(true,false)!=30)throw new Exception("Adaptive cadence must use hysteresis and minimum 30 FPS.");
        if(cadence.Observe(false,true)!=30||cadence.Observe(false,true)!=30||cadence.Observe(false,true)!=45)throw new Exception("Adaptive cadence restores gradually.");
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

using StreamSys32.Studio;

internal static class NativeStartupTests
{
    internal static async Task Run()
    {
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

using System.Runtime.ExceptionServices;

namespace StreamSys32.Studio;

/// <summary>First failure wins; publish before cancelling sibling workers.</summary>
public sealed class NativeWorkerFailure
{
    private sealed record Failure(int Worker,ExceptionDispatchInfo Error);
    private Failure? first;
    private readonly TaskCompletionSource<bool> signal=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Signal=>signal.Task;
    public int Worker=>Volatile.Read(ref first)?.Worker??0;
    public bool TryReport(int worker,Exception error)
    {
        var item=new Failure(worker,ExceptionDispatchInfo.Capture(error));
        if(Interlocked.CompareExchange(ref first,item,null)!=null)return false;
        signal.TrySetResult(true);
        return true;
    }
    public void ThrowIfReported()=>Volatile.Read(ref first)?.Error.Throw();
}

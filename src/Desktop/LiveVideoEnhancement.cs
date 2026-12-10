namespace StreamSys32.Desktop;

// One immutable request shared by all encoder groups. A request is only
// confirmed after every owning capture thread acknowledges it.
internal sealed class LiveVideoEnhancement
{
    internal sealed record Request(long Revision,VideoEnhancement? Filter);
    private readonly object gate=new();
    private readonly int groups;
    private Request requested;
    private VideoEnhancement? confirmed;
    private readonly HashSet<int> acknowledged=new();
    private TaskCompletionSource<bool>? completion;
    private bool failed,rollback;
    internal LiveVideoEnhancement(int groups,VideoEnhancement? initial)
    {this.groups=groups;requested=new(0,initial);confirmed=initial;}
    internal Request Snapshot{get{lock(gate)return requested;}}
    internal Task<bool>? TryRequest(VideoEnhancement? filter)
    {
        lock(gate)
        {
            if(completion!=null||rollback||groups==0)return null;
            acknowledged.Clear();failed=false;
            completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
            requested=new(requested.Revision+1,filter);return completion.Task;
        }
    }
    internal void Acknowledge(int group,long revision,bool success)
    {
        lock(gate)
        {
            if(revision!=requested.Revision||group<0||group>=groups||!acknowledged.Add(group))return;
            failed|=!success;if(acknowledged.Count!=groups)return;
            if(rollback){rollback=false;return;}
            var done=completion;completion=null;
            if(failed)
            {
                acknowledged.Clear();failed=false;rollback=true;
                requested=new(revision+1,confirmed);
                done?.TrySetResult(false);
            }
            else{confirmed=requested.Filter;done?.TrySetResult(true);}
        }
    }
    internal void Stop(){lock(gate){completion?.TrySetResult(false);completion=null;}}
}

namespace StreamSys32.Studio;

/// <summary>One scene request must be confirmed by every active encoder group.</summary>
public sealed class NativeSceneControl
{
    public readonly record struct State(int Mode,int Generation);
    private readonly object gate=new();
    private readonly int[] acknowledged;
    private bool breakOn,endingOn;
    private int customMode;
    private int generation;
    private TaskCompletionSource<bool>? pending;
    public NativeSceneControl(int groups,bool initialBreak=false,bool initialEnding=false)
    {
        if(groups is <1 or >2)throw new ArgumentOutOfRangeException(nameof(groups));
        acknowledged=new int[groups];Array.Fill(acknowledged,-1);breakOn=initialBreak;endingOn=initialEnding;
    }
    public State Snapshot{get{lock(gate)return new(endingOn?2:breakOn?1:customMode,generation);}}
    public Task<bool> Request(bool ending,bool enabled)
    {
        lock(gate)
        {
            if(ending?endingOn==enabled:breakOn==enabled&&customMode==0)return pending?.Task??Task.FromResult(true);
            if(ending)endingOn=enabled;else{breakOn=enabled;customMode=0;}
            generation=checked(generation+1);pending?.TrySetResult(false);
            pending=new(TaskCreationOptions.RunContinuationsAsynchronously);return pending.Task;
        }
    }
    public Task<bool> RequestCustom(int index)
    {
        if(index is < -1 or >3)throw new ArgumentOutOfRangeException(nameof(index));
        lock(gate)
        {
            if(endingOn)return Task.FromResult(false);
            int mode=index<0?0:4+index;
            if(!breakOn&&customMode==mode)return pending?.Task??Task.FromResult(true);
            breakOn=false;customMode=mode;generation=checked(generation+1);pending?.TrySetResult(false);
            pending=new(TaskCreationOptions.RunContinuationsAsynchronously);return pending.Task;
        }
    }
    public void Confirm(int group,int version)
    {
        lock(gate)
        {
            if(group<0||group>=acknowledged.Length||version!=generation)return;
            acknowledged[group]=version;
            if(acknowledged.All(x=>x==generation)){pending?.TrySetResult(true);pending=null;}
        }
    }
}

namespace StreamSys32.Studio;

/// <summary>One independent encoder group's requested and confirmed bitrates.</summary>
public sealed class NativeRateControl
{
    private int requested,applied;
    public NativeRateControl(int kbps){if(kbps is <500 or >25000)throw new ArgumentOutOfRangeException(nameof(kbps));requested=applied=kbps;}
    public int Requested=>Volatile.Read(ref requested);
    public int Applied=>Volatile.Read(ref applied);
    public bool Request(int kbps){if(kbps is <500 or >25000)return false;Volatile.Write(ref requested,kbps);return true;}
    public void Confirm(int kbps){if(kbps is <500 or >25000)throw new ArgumentOutOfRangeException(nameof(kbps));Volatile.Write(ref applied,kbps);}
}
/// <summary>Hysteretic game-priority cadence. Encoder stays at nominal maximum; no bursts.</summary>
public sealed class NativeAdaptiveCadence(int nominal)
{
    private int current=nominal,high,low;
    public int Current=>current;
    public int Observe(bool overloaded,bool healthy)
    {
        if(overloaded){low=0;if(++high>=2){current=Math.Max(30,current-15);high=0;}}
        else if(healthy){high=0;if(++low>=3){current=Math.Min(nominal,current+15);low=0;}}
        else high=low=0;
        return current;
    }
}

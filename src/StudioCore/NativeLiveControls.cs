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

    
/// <summary>One start-to-start interval, skipping missed slots rather than catching up.</summary>
public sealed class NativeFrameSchedule(long frequency)
{
    private long? lastStart;
    public (long Due,int Skipped) Plan(long now,int fps)
    {
        if(frequency<=0||fps<=0||fps>frequency)throw new ArgumentOutOfRangeException(nameof(fps));
        if(lastStart is not long start)return(now,0);
        long interval=(frequency+fps-1)/fps,due=checked(start+interval);
        int skipped=(int)Math.Min(10000,Math.Max(0,now-due)/interval);
        return(Math.Max(now,due),skipped);
    }
    public void Started(long actual)=>lastStart=actual;
}

/// <summary>In-place shared-rate control; requires fresh telemetry from every publisher.
/// The caller owns serialization and gives manual requests precedence.</summary>
public sealed class NativeAdaptiveRate(int ceilingKbps,bool localDiscard=false)
{
    private RecoveryQualityAdvisor? advisor;
    private int lastApplied;
    private long changedAt,lastSample=-1;
    public int? Observe(long now,int applied,bool pending,IReadOnlyList<RelayMetrics> reports)
    {
        if(applied is <500 or >25000||ceilingKbps is <500 or >25000||applied>ceilingKbps||pending)return null;
        if(advisor==null||lastApplied!=applied)
        {
            lastApplied=applied;changedAt=now;lastSample=-1;
            advisor=new RecoveryQualityAdvisor(applied,ceilingKbps,localDiscard);
        }
        if(lastSample>=0&&now-lastSample<1000)return null;
        if(lastSample>=0&&now-lastSample>3000)advisor=new RecoveryQualityAdvisor(applied,ceilingKbps,localDiscard);
        lastSample=now;
        int suggestion=advisor.Observe(reports);
        if(now-changedAt<30000||!advisor.ReadyToApply||suggestion==applied)return null;
        return suggestion;
    }
}

// Phase-locked cadence for the resilient live path: advance by scheduled slots
// rather than permanently accumulating timer overshoot. Never burst to catch up.
public sealed class NativePhaseSchedule(long frequency)
{
    private long? due,last;private int previousFps;
    public (long Due,int Skipped) Plan(long now,int fps)
    {
        if(frequency<=0||fps<=0||fps>frequency)throw new ArgumentOutOfRangeException(nameof(fps));
        long interval=(frequency+fps-1)/fps;
        if(due is not long slot)return(now,0);
        if(previousFps!=fps)slot=checked(last!.Value+interval);
        long skipped=Math.Max(0,now-slot)/interval;
        slot=checked(slot+skipped*interval);
        long minimum=checked(last!.Value+interval*9/10);
        return(Math.Max(Math.Max(now,slot),minimum),(int)Math.Min(10000,skipped));
    }
    public void Started(long actual,long planned,int fps)
    {
        long interval=(frequency+fps-1)/fps;
        // Preserve phase through small timer overshoot, rebase after long stalls.
        due=checked(planned+interval);last=actual;previousFps=fps;
    }
}

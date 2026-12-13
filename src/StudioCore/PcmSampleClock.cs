namespace StreamSys32.Studio;

// Independent monotonic clock for 960 frames at 48 kHz.
// Calculate each deadline from the original epoch, not from the preceding wakeup.
public sealed class PcmSampleClock
{
    private const int BlocksPerSecond=50;
    private readonly long frequency;
    private long epoch,index;
    public PcmSampleClock(long frequency,long epoch)
    {
        if(frequency<BlocksPerSecond||frequency>long.MaxValue/BlocksPerSecond)throw new ArgumentOutOfRangeException(nameof(frequency));
        this.frequency=frequency;this.epoch=epoch;
    }
    public long Next(long now,out bool reset)
    {
        index++;
        long deadline=epoch+index/BlocksPerSecond*frequency+index%BlocksPerSecond*frequency/BlocksPerSecond;
        // Allow short catch-up, but cap historical work after a significant stall.
        // Re-anchor explicitly and expose the discontinuity to the caller.
        reset=now>deadline&&now-deadline>frequency/25;
        if(reset){epoch=now;index=1;deadline=epoch+frequency/BlocksPerSecond;}
        return deadline;
    }
}

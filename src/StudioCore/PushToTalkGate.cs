namespace StreamSys32.Studio;

/// <summary>Fail-closed, session-scoped hold-to-talk gate. Never open on a key
/// already held at startup, after disabling, or while capture is not ready.</summary>
public sealed class PushToTalkGate
{
    private readonly object sync=new();
    private bool armed=true,needsRelease=true,open;
    public bool Armed { get { lock(sync)return armed; } }
    public bool IsOpen { get { lock(sync)return open; } }
    public void SetArmed(bool value)
    {
        lock(sync)
        {
            armed=value;needsRelease=true;open=false;
        }
    }
    public bool Observe(bool pressed,bool ready)
    {
        lock(sync)
        {
            if(!armed||!ready){needsRelease=true;open=false;return false;}
            if(!pressed){needsRelease=false;open=false;return false;}
            open=!needsRelease;
            return open;
        }
    }
    // Both observations must authorize the block. Recheck under the same
    // lock used by disarm so a disabled gate cannot approve a pending block.
    public bool FilterBlock(Span<byte> pcm,bool beganOpen,bool pressed,bool ready)
    {
        lock(sync)
        {
            bool endedOpen=Observe(pressed,ready);
            bool pass=beganOpen&&endedOpen;
            if(!pass)pcm.Clear();
            return pass;
        }
    }
    public static string[] InputArguments(bool queueSupported,string endpoint)
        =>CaptureInputOptions.Queue(queueSupported,4).Concat(new[]{"-f","s16le","-ar","48000","-ac","2","-i",endpoint}).ToArray();
    public static bool ValidKey(int key)=>key is >=0x30 and <=0x39 or >=0x41 and <=0x5A or >=0x70 and <=0x7B;
    public const int DefaultKey=0x77; // F8
}

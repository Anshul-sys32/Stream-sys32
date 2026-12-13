namespace StreamSys32.Studio;

/// <summary>Fail-closed, session-scoped hold-to-talk gate. Never open on a key
/// already held at startup, after disabling, or while capture is not ready.</summary>
public sealed class PushToTalkGate
{
    private readonly object sync=new();
    private bool armed=true,needsRelease=true,open;
    private long revision;
    public long Revision { get { lock(sync)return revision; } }
    private void ChangeOpen(bool value){if(open!=value){open=value;revision++;}}
    public bool Armed { get { lock(sync)return armed; } }
    public bool IsOpen { get { lock(sync)return open; } }
    public void SetArmed(bool value)
    {
        lock(sync)
        {
            armed=value;needsRelease=true;ChangeOpen(false);revision++;
        }
    }
    public bool Observe(bool pressed,bool ready)
    {
        lock(sync)
        {
            if(!armed||!ready){needsRelease=true;ChangeOpen(false);return false;}
            if(!pressed){needsRelease=false;ChangeOpen(false);return false;}
            ChangeOpen(!needsRelease);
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
    // Windows physical mouse virtual-key codes, not WPF MouseButton enum values.
    public static bool IsMouseButton(int key)=>key is 0x01 or 0x02 or 0x04 or 0x05 or 0x06;
    public static bool ValidKey(int key)=>IsMouseButton(key)||key is >=0x30 and <=0x39 or >=0x41 and <=0x5A or >=0x70 and <=0x7B;
    public static string KeyLabel(int key)=>key switch
    {
        0x01=>"Mouse 1 (left)",0x02=>"Mouse 2 (right)",0x04=>"Mouse 3 (middle)",
        0x05=>"Mouse 4 (X1)",0x06=>"Mouse 5 (X2)",
        >=0x70 and <=0x7B=>"F"+(key-0x6F),
        >=0x30 and <=0x39 or >=0x41 and <=0x5A=>((char)key).ToString(),
        _=>"Not assigned"
    };
    // WPF left/right messages follow logical buttons; GetAsyncKeyState
    // reads physical buttons. Translate for a swapped-button Windows setup.
    public static int PhysicalMouseKey(int logicalKey,bool swapped)
        =>swapped?(logicalKey switch {0x01=>0x02,0x02=>0x01,_=>logicalKey}):logicalKey;
    public const int DefaultKey=0x77; // F8
}

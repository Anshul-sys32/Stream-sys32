namespace StreamSys32.Studio;
/// <summary>Windows virtual-key shortcut validation; single keys and mouse buttons need no modifiers.</summary>
public static class ShortcutRules
{
    public static uint ModifierBit(int key)=>key switch{0x12 or 0xA4 or 0xA5=>1,0x11 or 0xA2 or 0xA3=>2,0x10 or 0xA0 or 0xA1=>4,0x5B or 0x5C=>8,_=>0};
    public static bool Valid(uint mods,int key)=>mods<=15&&(mods&ModifierBit(key))==0&&
        (PushToTalkGate.IsMouseButton(key)||key is 0x08 or 0x09 or 0x0C or 0x0D or >=0x10 and <=0x14 or 0x1B or >=0x20 and <=0x2F or >=0x30 and <=0x39 or >=0x41 and <=0x5A or >=0x5B and <=0x5D or >=0x60 and <=0x87 or 0x90 or 0x91 or >=0xA0 and <=0xB7 or >=0xBA and <=0xC0 or >=0xDB and <=0xDF or 0xE2);
    public static bool Conflict(uint a,int x,uint b,int y)=>a==b&&x==y||
        (a==0&&ModifierBit(x)!=0&&(b&ModifierBit(x))!=0)||
        (b==0&&ModifierBit(y)!=0&&(a&ModifierBit(y))!=0);
    public static bool UseRegistration(uint mods,int key)=>mods!=0&&!PushToTalkGate.IsMouseButton(key)&&ModifierBit(key)==0&&key!=0x7B;
}
/// <summary>One trigger per physical press; never trigger a key held at session startup or on modifier changes while held.</summary>
public sealed class ShortcutPressGate(bool onRelease=false)
{
    private bool released,down,eligible;
    public bool Observe(bool pressed,bool matches)
    {
        if(!pressed)
        {
            bool fire=onRelease&&released&&down&&eligible&&matches;
            released=true;down=false;eligible=false;return fire;
        }
        if(down){if(!matches)eligible=false;return false;}
        down=true;eligible=released&&matches;return !onRelease&&eligible;
    }
}

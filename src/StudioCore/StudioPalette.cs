namespace StreamSys32.Studio;

/// <summary>Shared desktop design tokens. Android mirrors the default palette via color resources.</summary>
public static class StudioPalette
{
    public const string DefaultId="studio";
    private static readonly string[] Keys={"CanvasBrush","SurfaceBrush","FieldBrush","BorderBrush","InkBrush","MutedBrush","AccentBrush","HoverBrush","OnAccentBrush","WarningBrush","SuccessBrush","DangerBrush","OnDangerBrush","DangerBorderBrush","PrimaryBrush","OnPrimaryBrush"};
    private static readonly Dictionary<string,string[]> Palettes=new(StringComparer.Ordinal)
    {
        ["crimson"]=new[]{"#101116","#1B1D26","#13151D","#6D697B","#F6F3F5","#BCB7C4","#FF9BAC","#3A2330","#310B16","#FFD08A","#79E0AA","#B93E49","#FFFFFF","#F38B92","#B52C43","#FFFFFF"},
        ["studio"]=new[]{"#0A0818","#17122F","#0F0B24","#7068A8","#F8F5FF","#BFB8E0","#C58CFF","#2B2360","#1A0B38","#FFC86B","#5CF0B0","#B93E49","#FFFFFF","#F38B92","#7043D8","#FFFFFF"},
        ["teal"]=new[]{"#0D141E","#16202D","#101B28","#526477","#EFF6FB","#A3B5C6","#5EEAD4","#26394A","#0D2523","#F0BA66","#8BE3A8","#B93E49","#FFFFFF","#F38B92","#5EEAD4","#0D2523"},
        ["light"]=new[]{"#F4F7FA","#FFFFFF","#EAF0F4","#8192A2","#182735","#465A6B","#096C61","#DDE9EF","#FFFFFF","#92520A","#166C41","#AD2838","#FFFFFF","#AD2838","#096C61","#FFFFFF"},
        ["midnight"]=new[]{"#0B1224","#152039","#101A30","#586D91","#F0F4FF","#B3C2DD","#91B8FF","#243656","#101D36","#FFD08A","#8FE0B0","#B93E49","#FFFFFF","#F38B92","#91B8FF","#101D36"},
        ["graphite"]=new[]{"#171615","#24221F","#1D1B19","#73675C","#F5F0E9","#C7BAAC","#E5BA8C","#39322B","#302117","#F4C76D","#A8E4B0","#B93E49","#FFFFFF","#F38B92","#E5BA8C","#302117"},
    };
    public static bool Contains(string id)=>Palettes.ContainsKey(id);

    /// <summary>
    /// Colors derived from a palette for gradient surfaces. They never carry text colors of their own:
    /// the aurora end color keeps at least 4.5:1 contrast with OnPrimaryBrush, and the tints are small
    /// blends of existing tokens so body text keeps its contrast.
    /// </summary>
    public static IReadOnlyDictionary<string,string> Derive(string id)
    {
        var p=Get(id);
        var primary=Rgb(p["PrimaryBrush"]);var accent=Rgb(p["AccentBrush"]);var canvas=Rgb(p["CanvasBrush"]);
        var surface=Rgb(p["SurfaceBrush"]);var onPrimary=Rgb(p["OnPrimaryBrush"]);
        var end=AuroraEnd(primary,onPrimary);
        return new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["AuroraEndColor"]=Hex(end),
            ["CanvasWashColor"]=Hex(Mix(canvas,primary,.16)),
            ["CardTintColor"]=Hex(Mix(surface,primary,.10)),
            ["SidebarTintColor"]=Hex(Mix(surface,primary,.18)),
            ["EdgeStartColor"]="#70"+Hex(accent)[1..],
            ["EdgeEndColor"]="#40"+Hex(end)[1..],
        };
    }
    public static double Contrast(string a,string b)
    {
        var x=Luminance(Rgb(a));var y=Luminance(Rgb(b));
        return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);
    }
    private static (int R,int G,int B) Rgb(string hex)
        =>(Convert.ToInt32(hex.Substring(1,2),16),Convert.ToInt32(hex.Substring(3,2),16),Convert.ToInt32(hex.Substring(5,2),16));
    private static string Hex((int R,int G,int B) c)=>$"#{c.R:X2}{c.G:X2}{c.B:X2}";
    private static (int R,int G,int B) Mix((int R,int G,int B) a,(int R,int G,int B) b,double t)
        =>((int)Math.Round(a.R+(b.R-a.R)*t),(int)Math.Round(a.G+(b.G-a.G)*t),(int)Math.Round(a.B+(b.B-a.B)*t));
    private static double Luminance((int R,int G,int B) c)
    {
        static double Lin(int v){var s=v/255d;return s<=0.03928?s/12.92:Math.Pow((s+0.055)/1.055,2.4);}
        return 0.2126*Lin(c.R)+0.7152*Lin(c.G)+0.0722*Lin(c.B);
    }
    private static double Contrast((int R,int G,int B) a,(int R,int G,int B) b)
    {
        var x=Luminance(a);var y=Luminance(b);
        return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);
    }
    private static (double H,double S,double V) ToHsv((int R,int G,int B) c)
    {
        double r=c.R/255d,g=c.G/255d,b=c.B/255d;
        double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),d=max-min,h=0;
        if(d>0)
        {
            if(max==r)h=60*(((g-b)/d)%6);
            else if(max==g)h=60*((b-r)/d+2);
            else h=60*((r-g)/d+4);
        }
        if(h<0)h+=360;
        return (h,max<=0?0:d/max,max);
    }
    private static (int R,int G,int B) FromHsv(double h,double s,double v)
    {
        h=((h%360)+360)%360;
        double c=v*s,x=c*(1-Math.Abs(h/60%2-1)),m=v-c,r,g,b;
        switch((int)(h/60))
        {
            case 0:r=c;g=x;b=0;break;
            case 1:r=x;g=c;b=0;break;
            case 2:r=0;g=c;b=x;break;
            case 3:r=0;g=x;b=c;break;
            case 4:r=x;g=0;b=c;break;
            default:r=c;g=0;b=x;break;
        }
        static int Ch(double v)=>(int)Math.Round(Math.Clamp(v,0,1)*255);
        return (Ch(r+m),Ch(g+m),Ch(b+m));
    }
    // A second hue 48 degrees around the wheel from the primary color, nudged until OnPrimary text stays readable.
    private static (int R,int G,int B) AuroraEnd((int R,int G,int B) primary,(int R,int G,int B) onPrimary)
    {
        var (h,s,v)=ToHsv(primary);
        var darkenBackground=Luminance(onPrimary)>Luminance(primary);
        for(var i=0;i<40;i++)
        {
            var candidate=FromHsv(h+48,s,v);
            if(Contrast(onPrimary,candidate)>=4.6)return candidate;
            if(darkenBackground)v=Math.Max(0,v-0.02);
            else{v=Math.Min(1,v+0.02);s=Math.Max(0,s-0.01);}
        }
        return primary;
    }
    public static IReadOnlyDictionary<string,string> Get(string id)
        =>Keys.Zip(Palettes[Contains(id)?id:DefaultId],(key,color)=>(key,color)).ToDictionary(x=>x.key,x=>x.color,StringComparer.Ordinal);
}

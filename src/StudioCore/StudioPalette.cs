namespace StreamSys32.Studio;

/// <summary>Shared desktop design tokens. Android mirrors the default palette via color resources.</summary>
public static class StudioPalette
{
    public const string DefaultId="studio";
    private static readonly string[] Keys={"CanvasBrush","SurfaceBrush","FieldBrush","BorderBrush","InkBrush","MutedBrush","AccentBrush","HoverBrush","OnAccentBrush","WarningBrush","SuccessBrush","DangerBrush","OnDangerBrush","DangerBorderBrush","PrimaryBrush","OnPrimaryBrush"};
    private static readonly Dictionary<string,string[]> Palettes=new(StringComparer.Ordinal)
    {
        ["crimson"]=new[]{"#101116","#1B1D26","#13151D","#6D697B","#F6F3F5","#BCB7C4","#FF9BAC","#3A2330","#310B16","#FFD08A","#79E0AA","#B93E49","#FFFFFF","#F38B92","#B52C43","#FFFFFF"},
        ["studio"]=new[]{"#0C0E19","#151827","#101321","#626A86","#F4F3FF","#B3B9D0","#B79AFF","#272443","#160D2D","#F4C36F","#79E0AA","#B93E49","#FFFFFF","#F38B92","#7043D8","#FFFFFF"},
        ["teal"]=new[]{"#0D141E","#16202D","#101B28","#526477","#EFF6FB","#A3B5C6","#5EEAD4","#26394A","#0D2523","#F0BA66","#8BE3A8","#B93E49","#FFFFFF","#F38B92","#5EEAD4","#0D2523"},
        ["light"]=new[]{"#F4F7FA","#FFFFFF","#EAF0F4","#8192A2","#182735","#465A6B","#096C61","#DDE9EF","#FFFFFF","#92520A","#166C41","#AD2838","#FFFFFF","#AD2838","#096C61","#FFFFFF"},
        ["midnight"]=new[]{"#0B1224","#152039","#101A30","#586D91","#F0F4FF","#B3C2DD","#91B8FF","#243656","#101D36","#FFD08A","#8FE0B0","#B93E49","#FFFFFF","#F38B92","#91B8FF","#101D36"},
        ["graphite"]=new[]{"#171615","#24221F","#1D1B19","#73675C","#F5F0E9","#C7BAAC","#E5BA8C","#39322B","#302117","#F4C76D","#A8E4B0","#B93E49","#FFFFFF","#F38B92","#E5BA8C","#302117"},
    };
    public static bool Contains(string id)=>Palettes.ContainsKey(id);
    public static IReadOnlyDictionary<string,string> Get(string id)
        =>Keys.Zip(Palettes[Contains(id)?id:DefaultId],(key,color)=>(key,color)).ToDictionary(x=>x.key,x=>x.color,StringComparer.Ordinal);
}

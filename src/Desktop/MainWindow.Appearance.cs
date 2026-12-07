using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace StreamSys32.Desktop;

public static class StudioIcon
{
    public static readonly DependencyProperty DataProperty=DependencyProperty.RegisterAttached("Data",typeof(Geometry),typeof(StudioIcon),new PropertyMetadata(null));
    public static Geometry? GetData(DependencyObject obj)=>(Geometry?)obj.GetValue(DataProperty);
    public static void SetData(DependencyObject obj,Geometry? value)=>obj.SetValue(DataProperty,value);
    private static Geometry Frozen(string value){var g=Geometry.Parse(value);g.Freeze();return g;}
    internal static readonly Geometry Eye=Frozen("M2,12 Q12,0 22,12 Q12,24 2,12 Z M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8");
    internal static readonly Geometry EyeOff=Frozen("M3,3 L21,21 M2,12 Q5,8 8,7 M11,5 Q17,4 22,12 Q20,15 17,17 M13,19 Q7,19 2,12");
}

public partial class MainWindow
{
    private bool themeReady;
    private static string ThemePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","appearance.txt");
    private static readonly string[] ThemeKeys={"CanvasBrush","SurfaceBrush","FieldBrush","BorderBrush","InkBrush","MutedBrush","AccentBrush","HoverBrush","OnAccentBrush","WarningBrush","SuccessBrush","DangerBrush","OnDangerBrush","DangerBorderBrush"};
    private static readonly Dictionary<string,string[]> Palettes=new(StringComparer.Ordinal)
    {
        ["studio"]=new[]{"#0D141E","#16202D","#101B28","#526477","#EFF6FB","#A3B5C6","#5EEAD4","#26394A","#0D2523","#F0BA66","#8BE3A8","#B93E49","#FFFFFF","#F38B92"},
        ["light"]=new[]{"#F4F7FA","#FFFFFF","#EAF0F4","#8192A2","#182735","#465A6B","#096C61","#DDE9EF","#FFFFFF","#92520A","#166C41","#AD2838","#FFFFFF","#AD2838"},
        ["midnight"]=new[]{"#0B1224","#152039","#101A30","#586D91","#F0F4FF","#B3C2DD","#91B8FF","#243656","#101D36","#FFD08A","#8FE0B0","#B93E49","#FFFFFF","#F38B92"},
        ["graphite"]=new[]{"#171615","#24221F","#1D1B19","#73675C","#F5F0E9","#C7BAAC","#E5BA8C","#39322B","#302117","#F4C76D","#A8E4B0","#B93E49","#FFFFFF","#F38B92"},
    };
    private void LoadTheme()
    {
        string id="studio";
        try{if(File.Exists(ThemePath)&&new FileInfo(ThemePath).Length<=64){var saved=File.ReadAllText(ThemePath).Trim();if(Palettes.ContainsKey(saved))id=saved;}}catch{}
        var choice=id switch{"light"=>Theme_light,"midnight"=>Theme_midnight,"graphite"=>Theme_graphite,_=>Theme_studio};
        choice.IsChecked=true;
        ApplyTheme(id);
        ThemeStatus.Text="Selected: "+AutomationProperties.GetName(choice);
        themeReady=true;
    }
    private void ApplyTheme(string id)
    {
        if(!Palettes.TryGetValue(id,out var colors))return;
        for(int i=0;i<ThemeKeys.Length;i++)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));brush.Freeze();
            Resources[ThemeKeys[i]]=brush;
        }
    }
    private void ThemeChanged(object sender,RoutedEventArgs e)
    {
        if(!themeReady||sender is not RadioButton choice||choice.Tag is not string id||!Palettes.ContainsKey(id))return;
        ApplyTheme(id);
        ThemeStatus.Text="Selected: "+AutomationProperties.GetName(choice);
        string? temp=null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ThemePath)!);
            temp=ThemePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,id);File.Move(temp,ThemePath,true);temp=null;
        }
        catch{ThemeStatus.Text+=" · could not save preference; current session updated.";}
        finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
}

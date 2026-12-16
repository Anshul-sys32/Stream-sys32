using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public static partial class StudioIcon
{
    public static readonly DependencyProperty DataProperty=DependencyProperty.RegisterAttached("Data",typeof(Geometry),typeof(StudioIcon),new PropertyMetadata(null));
    public static Geometry? GetData(DependencyObject obj)=>(Geometry?)obj.GetValue(DataProperty);
    public static void SetData(DependencyObject obj,Geometry? value)=>obj.SetValue(DataProperty,value);
    private static Geometry Frozen(string value){var g=Geometry.Parse(value);g.Freeze();return g;}
    internal static readonly Geometry Locked=Frozen("M5,10 H19 V21 H5 Z M8,10 V7 A4,4 0 0 1 16,7 V10 M12,14 V17");
    internal static readonly Geometry Unlocked=Frozen("M5,10 H19 V21 H5 Z M8,10 V7 A4,4 0 0 1 16,7 M12,14 V17");
    internal static readonly Geometry Eye=Frozen("M2,12 Q12,0 22,12 Q12,24 2,12 Z M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8");
    internal static readonly Geometry EyeOff=Frozen("M3,3 L21,21 M2,12 Q5,8 8,7 M11,5 Q17,4 22,12 Q20,15 17,17 M13,19 Q7,19 2,12");
}

public partial class MainWindow
{
    private bool themeReady;
    private static string ThemePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","appearance.txt");
    private void LoadTheme()
    {
        string id=StudioPalette.DefaultId;
        try{if(File.Exists(ThemePath)&&new FileInfo(ThemePath).Length<=64){var saved=File.ReadAllText(ThemePath).Trim();if(StudioPalette.Contains(saved))id=saved;}}catch{}
        var choice=id switch{"crimson"=>Theme_crimson,"teal"=>Theme_teal,"light"=>Theme_light,"midnight"=>Theme_midnight,"graphite"=>Theme_graphite,_=>Theme_studio};
        choice.IsChecked=true;
        ApplyTheme(id);
        ThemeStatus.Text="Selected: "+AutomationProperties.GetName(choice);
        themeReady=true;
    }
    private void ApplyTheme(string id)
    {
        if(!StudioPalette.Contains(id))return;
        foreach(var token in StudioPalette.Get(id))
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(token.Value));brush.Freeze();
            Resources[token.Key]=brush;
        }
        ApplyGradients(this,id);
        if(StudioMenu!=null){
            foreach(var item in new[]{(SystemColors.MenuBrushKey,"SurfaceBrush"),(SystemColors.MenuTextBrushKey,"InkBrush"),(SystemColors.WindowBrushKey,"SurfaceBrush"),(SystemColors.WindowTextBrushKey,"InkBrush"),(SystemColors.HighlightBrushKey,"HoverBrush"),(SystemColors.HighlightTextBrushKey,"InkBrush"),(SystemColors.ControlBrushKey,"SurfaceBrush"),(SystemColors.ControlTextBrushKey,"InkBrush")})
                StudioMenu.Resources[item.Item1]=Resources[item.Item2];
        }
    }
    // Gradient surfaces are derived from the same palette tokens so every theme keeps one coherent look.
    private static Color Hue(string hex)=>(Color)ColorConverter.ConvertFromString(hex);
    private static LinearGradientBrush Gradient(Point start,Point end,params (string Color,double Offset)[] stops)
    {
        var brush=new LinearGradientBrush{StartPoint=start,EndPoint=end};
        foreach(var stop in stops)brush.GradientStops.Add(new GradientStop(Hue(stop.Color),stop.Offset));
        brush.Freeze();return brush;
    }
    internal static void ApplyGradients(Window target,string id)
    {
        if(!StudioPalette.Contains(id))return;
        var p=StudioPalette.Get(id);var d=StudioPalette.Derive(id);
        target.Resources["AuroraBrush"]=Gradient(new Point(0,0.5),new Point(1,0.5),(p["PrimaryBrush"],0),(d["AuroraEndColor"],1));
        target.Resources["CanvasWashBrush"]=Gradient(new Point(0,0),new Point(0,1),(p["CanvasBrush"],0),(d["CanvasWashColor"],1));
        target.Resources["CardWashBrush"]=Gradient(new Point(0,0),new Point(1,1),(p["SurfaceBrush"],0),(d["CardTintColor"],1));
        target.Resources["SidebarWashBrush"]=Gradient(new Point(0,0),new Point(0,1),(p["SurfaceBrush"],0),(d["SidebarTintColor"],1));
        target.Resources["CardEdgeBrush"]=Gradient(new Point(0,0),new Point(1,1),(d["EdgeStartColor"],0),(d["EdgeEndColor"],1));
    }
    // Secondary windows snapshot the current palette and reuse the same control templates.
    // The windows remain independent OS windows (no ownership changes).
    internal static void ApplySecondaryTheme(Window target,Window source)
    {
        foreach(var key in StudioPalette.Get(StudioPalette.DefaultId).Keys)
            if(source.TryFindResource(key) is Brush brush)target.Resources[key]=brush;
        foreach(var key in new[]{"AuroraBrush","CanvasWashBrush","CardWashBrush","SidebarWashBrush","CardEdgeBrush"})
            if(source.TryFindResource(key) is Brush gradient)target.Resources[key]=gradient;
        foreach(var type in new[]{typeof(TextBlock),typeof(Button),typeof(TextBox),typeof(PasswordBox),typeof(ComboBox),typeof(ComboBoxItem),typeof(CheckBox)})
            if(source.TryFindResource(type) is Style style)target.Resources[type]=style;
        // Scene list styles are opt-in so other settings controls are unchanged.
        foreach(var key in new[]{"StudioSceneList","StudioSceneListItem","StudioSourceTreeItem"})
            if(source.TryFindResource(key) is Style sceneStyle)target.Resources[key]=sceneStyle;
        target.FontFamily=source.FontFamily;target.FontSize=source.FontSize;
        target.SetResourceReference(Window.BackgroundProperty,"CanvasBrush");
        target.SetResourceReference(Window.ForegroundProperty,"InkBrush");
    }
    private void ThemeChanged(object sender,RoutedEventArgs e)
    {
        if(!themeReady||sender is not RadioButton choice||choice.Tag is not string id||!StudioPalette.Contains(id))return;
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

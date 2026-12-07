using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool appCaptureSelected;
    private readonly List<(AppWindowChoice Window,CheckBox Check)> appRows=new();
    private void SelectScreenCapture(object sender,RoutedEventArgs e)=>SetAppCaptureMode(false);
    private void SelectAppCapture(object sender,RoutedEventArgs e)=>SetAppCaptureMode(true);
    private void SetAppCaptureMode(bool apps)
    {
        if(session!=null||!Config.IsEnabled)return;
        appCaptureSelected=apps;
        ScreenCaptureOptions.Visibility=apps?Visibility.Collapsed:Visibility.Visible;
        AppCaptureOptions.Visibility=apps?Visibility.Visible:Visibility.Collapsed;
        ScreenModeSelected.Visibility=apps?Visibility.Collapsed:Visibility.Visible;
        AppsModeSelected.Visibility=apps?Visibility.Visible:Visibility.Collapsed;
        if(apps)LoadAppWindows();
        RefreshWorkflow();
    }
    private void RefreshAppList(object sender,RoutedEventArgs e)
    {
        if(session==null&&Config.IsEnabled&&appCaptureSelected)LoadAppWindows();
    }
    private IReadOnlyList<AppWindowChoice> SelectedAppWindows()=>appRows.Where(r=>r.Check.IsChecked==true).Select(r=>r.Window).ToArray();
    private string CaptureSourceSummary()=>appCaptureSelected?$"Selected apps · {SelectedAppWindows().Count} approved window(s)":CaptureDisplay.SelectedItem?.ToString()??"Default display";
    private void LoadAppWindows()
    {
        var selected=SelectedAppWindows().Select(w=>w.Identity).ToHashSet();
        IReadOnlyList<AppWindowChoice> current;
        try{current=AppWindowCapture.Enumerate();}
        catch{AppListStatus.Text="Could not refresh open apps. Try again.";return;}
        AppChoices.Children.Clear();appRows.Clear();
        foreach(var item in current)
        {
            var title=new TextBlock{Text=item.Title,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
            var app=new TextBlock{Text=item.Application,FontSize=12,TextWrapping=TextWrapping.Wrap};
            app.SetResourceReference(TextBlock.ForegroundProperty,"MutedBrush");
            var details=new StackPanel();details.Children.Add(title);details.Children.Add(app);
            var check=new CheckBox{Content=details,IsChecked=selected.Contains(item.Identity),Margin=new Thickness(0,8,0,8)};
            System.Windows.Automation.AutomationProperties.SetName(check,item.Application+" — "+item.Title);
            appRows.Add((item,check));AppChoices.Children.Add(check);
            check.Checked+=(_,_)=>RefreshAppCount();check.Unchecked+=(_,_)=>RefreshAppCount();
        }
        RefreshAppCount();
    }
    private void RefreshAppCount()
    {
        int count=SelectedAppWindows().Count;
        AppListStatus.Text=appRows.Count==0?"No eligible open windows. Open an app and refresh.":count==0?$"{appRows.Count} open windows · choose at least one to continue":$"{appRows.Count} open windows · {count} selected";
        RefreshWorkflow();
    }
}

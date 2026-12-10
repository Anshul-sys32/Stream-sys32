using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private bool appCaptureSelected,appCatalogBusy;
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
        RefreshAppAudioSetup();
        RefreshWorkflow();
        QueuePreferenceSave();
    }
    private bool UseSelectedAppAudio=>appCaptureSelected&&AppAudioEnabled?.IsChecked==true;
    private void RefreshAppAudioSetup()
    {
        if(AppAudioOptions==null||SystemAudioOptions==null)return;
        AppAudioOptions.Visibility=appCaptureSelected?Visibility.Visible:Visibility.Collapsed;
        SystemAudioOptions.Visibility=appCaptureSelected?Visibility.Collapsed:Visibility.Visible;
        AppAudioHint.Text=SelectedAppAudio.Supported?"Captures the foreground approved app and its child processes. Other apps are silent. No Stereo Mix or virtual cable needed.":"This Windows version does not support process loopback. Turn off app audio to stream silently or use full-screen capture.";
        RefreshWorkflow();
    }
    private void AppAudioChanged(object sender,RoutedEventArgs e){if(AppAudioOptions!=null)RefreshAppAudioSetup();}
    private void RefreshAppList(object sender,RoutedEventArgs e){if(session==null&&Config.IsEnabled&&appCaptureSelected)LoadAppWindows();}
    private IReadOnlyList<AppWindowChoice> SelectedAppWindows()=>appRows.Where(r=>r.Check.IsChecked==true).Select(r=>r.Window).ToArray();
    private string CaptureSourceSummary()=>appCaptureSelected?$"Selected apps · {SelectedAppWindows().Count} approved sources":CaptureDisplay.SelectedItem?.ToString()??"Default display";
    private async void LoadAppWindows()
    {
        if(appCatalogBusy)return;appCatalogBusy=true;AppListStatus.Text="Finding running and installed applications…";
        try
        {
            var running=AppWindowCapture.Enumerate();
            var installed=await Task.Run(InstalledAppCatalog.Discover);
            if(session!=null)return;
            var selected=SelectedAppWindows().ToDictionary(w=>w.Key,StringComparer.OrdinalIgnoreCase);
            var items=running.Concat(installed).Concat(selected.Values).GroupBy(i=>i.Key,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).OrderByDescending(i=>i.Running).ThenBy(i=>i.Title,StringComparer.OrdinalIgnoreCase).ToArray();
            AppChoices.Children.Clear();appRows.Clear();
            foreach(var item in items)AddAppChoice(item,selected.ContainsKey(item.Key));
            ApplyAppSearch();
        }
        catch{AppListStatus.Text="Could not refresh application catalog. You can add an executable manually.";}
        finally{appCatalogBusy=false;RefreshWorkflow();}
    }
    private void AddInstalledExecutable(object sender,RoutedEventArgs e)
    {
        if(session!=null||!Config.IsEnabled)return;
        var picker=new OpenFileDialog{Title="Select an application executable",Filter="Applications (*.exe)|*.exe",CheckFileExists=true};
        if(picker.ShowDialog(this)!=true)return;
        if(InstalledAppCatalog.FromExecutable(picker.FileName) is not {} item){AppListStatus.Text="Choose an accessible application executable.";return;}
        var existing=appRows.FirstOrDefault(r=>r.Window.Key.Equals(item.Key,StringComparison.OrdinalIgnoreCase));
        if(existing.Check!=null)existing.Check.IsChecked=true;
        else AddAppChoice(item,true);
        AppSearch.Text="";ApplyAppSearch();QueuePreferenceSave();
    }
    private void AddAppChoice(AppWindowChoice item,bool selected)
    {
        var title=new TextBlock{Text=item.Title,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
        var sub=new TextBlock{Text=(item.Running?"Running":"Installed / saved")+(item.Executable==null?" · current window only":" · "+item.Application),FontSize=12,TextWrapping=TextWrapping.Wrap};
        sub.SetResourceReference(TextBlock.ForegroundProperty,"MutedBrush");
        var details=new StackPanel();details.Children.Add(title);details.Children.Add(sub);
        var check=new CheckBox{Content=details,IsChecked=selected,Margin=new Thickness(0,8,0,8),ToolTip=item.Executable??"Current window only"};
        System.Windows.Automation.AutomationProperties.SetName(check,item.Title+" — "+sub.Text);
        appRows.Add((item,check));AppChoices.Children.Add(check);
        check.Checked+=(_,_)=>{RefreshAppCount();QueuePreferenceSave();};check.Unchecked+=(_,_)=>{RefreshAppCount();QueuePreferenceSave();};
    }
    private void AppSearchChanged(object sender,TextChangedEventArgs e){if(AppSearch!=null&&AppChoices!=null)ApplyAppSearch();}
    private void ApplyAppSearch()
    {
        var query=AppSearch.Text.Trim();
        foreach(var row in appRows)row.Check.Visibility=query.Length==0||row.Window.Title.Contains(query,StringComparison.OrdinalIgnoreCase)||row.Window.Application.Contains(query,StringComparison.OrdinalIgnoreCase)?Visibility.Visible:Visibility.Collapsed;
        RefreshAppCount();
    }
    private void RefreshAppCount()
    {
        if(AppListStatus==null)return;
        int count=SelectedAppWindows().Count;
        AppListStatus.Text=appRows.Count==0?"No apps found. Add an executable or refresh.":$"{appRows.Count} applications · {count} selected";
        RefreshWorkflow();
    }
}

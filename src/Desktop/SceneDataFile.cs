using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StreamSys32.Studio;
namespace StreamSys32.Desktop;
internal sealed class SceneDataFile : IDisposable
{
    private readonly CancellationTokenSource stop=new();
    private readonly Task task;
    internal SceneDataFile(string path,SceneLiveValues values,bool valorantTracker=false)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||Path.GetPathRoot(path) is not {Length:3}||Path.GetExtension(path).ToLowerInvariant()!=".json")throw new ArgumentException("Select a local JSON data file.");
        task=Task.Run(async ()=>{
            bool? good=null;
            while(!stop.IsCancellationRequested)
            {
                try{
                    using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(file.Length is <2 or >16384)throw new IOException();
                    var bytes=new byte[(int)file.Length];await file.ReadExactlyAsync(bytes,stop.Token);values.ApplyJson(bytes,valorantTracker);
                    if(good!=true){NativeDiagnosticLog.Write("native.scene.data",1);good=true;}
                }catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
                catch{if(good!=false){good=false;NativeDiagnosticLog.Write("native.scene.data",0);}}
                try{await Task.Delay(1000,stop.Token);}catch(OperationCanceledException){break;}
            }
        });
    }
    public void Dispose(){stop.Cancel();try{if(task.Wait(1500))stop.Dispose();}catch{}}
}
public partial class MainWindow
{
    private string? liveDataPath;
    private void ChooseLiveDataFile(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle)return;
        var picker=new OpenFileDialog{Title="Select extension live data JSON",Filter="JSON (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true)return;
        liveDataPath=picker.FileName;LiveDataLabel.Text=Path.GetFileName(liveDataPath);EnableLiveData.IsChecked=true;QueuePreferenceSave();
    }
    private void ClearLiveDataFile(object sender,RoutedEventArgs e){if(!SceneEditIdle)return;liveDataPath=null;LiveDataLabel.Text="No data source selected";EnableLiveData.IsChecked=false;QueuePreferenceSave();}
    private void EditLiveData(object sender,RoutedEventArgs e)
    {
        var active=session;var data=active?.LiveValues;
        if(active==null||data==null||data.AllowedKeys.Length==0)return;
        var dialog=new Window{Owner=this,Title="Live text values",Width=540,Height=500,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        ApplySecondaryTheme(dialog,this);
        var panel=new StackPanel{Margin=new Thickness(16)};
        var hint=new TextBlock{Text="Manual overrides take precedence over file updates; Clear override restores extension input.",TextWrapping=TextWrapping.Wrap};panel.Children.Add(hint);
        foreach(var key in data.AllowedKeys)
        {
            panel.Children.Add(new TextBlock{Text=key,Margin=new Thickness(0,12,0,2)});
            var value=new TextBox{Text=data.Snapshot().Values.GetValueOrDefault(key,""),MaxLength=160};panel.Children.Add(value);
            var row=new WrapPanel();
            var apply=new Button{Content="Apply"};apply.Click+=(_,_)=>{if(ReferenceEquals(session,active)&&data.SetManual(key,value.Text))hint.Text="Live text updated.";else hint.Text="Update rejected or session ended.";};row.Children.Add(apply);
            var clear=new Button{Content="Clear override"};clear.Click+=(_,_)=>{if(ReferenceEquals(session,active)){data.SetManual(key,null);value.Text=data.Snapshot().Values.GetValueOrDefault(key,"");hint.Text="Extension input restored.";}};row.Children.Add(clear);
            panel.Children.Add(row);
        }
        dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};dialog.ShowDialog();
    }
}

using System.IO;
using System.Text.Json;
using System.Windows;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private SceneLayouts layouts=SceneLayouts.Default();
    private static string LayoutPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","layouts.json");
    private sealed record StoredLayout(bool Enabled,SceneLayouts Layouts);
    private bool layoutLoadFailed,layoutAssetIncomplete;
    private void LoadLayoutSettings()
    {
        try
        {
            if(!File.Exists(LayoutPath))return;
            using var input=new FileStream(LayoutPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length>65536)throw new IOException();
            var saved=JsonSerializer.Deserialize<StoredLayout>(input)??throw new IOException();
            saved.Layouts.Validate();layouts=saved.Layouts;UseCustomLayout.IsChecked=saved.Enabled;
        }
        catch{layoutLoadFailed=true;LayoutStatus.Text="Saved layout could not be loaded. Original file retained.";return;}
        RefreshLayoutStatus();
        SaveLayoutSettings(); // Migrate older absolute media paths on first open.
    }
    private void RefreshLayoutStatus()
    {
        if(LayoutStatus==null||UseCustomLayout==null)return;
        if(layoutLoadFailed){LayoutStatus.Text="Saved layout file is unreadable; original retained.";return;}
        LayoutStatus.Text=UseCustomLayout.IsChecked==true
            ?$"Custom layout enabled · horizontal {layouts.Horizontal.Layers.Count(x=>x.Visible)} visible layers · vertical {layouts.Vertical.Layers.Count(x=>x.Visible)} visible layers."
            :"Default full-canvas screen fit · custom layouts are retained.";
        if(layoutAssetIncomplete)LayoutStatus.Text+=" Some media could not be copied to AppData; reselect missing assets.";
    }
    private void SaveLayoutSettings()
    {
        if(layoutLoadFailed){LayoutStatus.Text="Saved layout file is unreadable; move it aside and reopen before replacing it.";return;}
        string? temp=null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
            temp=LayoutPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            var assets=new PersistentSceneAssets();var persisted=assets.Layouts(layouts);
            File.WriteAllText(temp,JsonSerializer.Serialize(new StoredLayout(UseCustomLayout.IsChecked==true,persisted)));
            if(File.Exists(LayoutPath))File.Replace(temp,LayoutPath,LayoutPath+".bak",true);else File.Move(temp,LayoutPath);
            temp=null;layouts=persisted;layoutAssetIncomplete=assets.Incomplete;RefreshLayoutStatus();
        }
        catch{LayoutStatus.Text="Layout is available for this session, but saving to disk failed.";}
        finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
    private bool layoutReady;
    private void LayoutEnabledChanged(object sender,RoutedEventArgs e)
    {
        if(!layoutReady)return;
        RefreshLayoutStatus();SaveLayoutSettings();
    }
    private void EditStreamLayout(object sender,RoutedEventArgs e)
    {
        if(session!=null||captureProbeBusy||pairingBusy||youtubeOperation!=null)return;
        var editor=new LayoutEditorWindow(this,layouts,EnginePath(),CaptureDisplay.SelectedItem as DisplayCapture,EnableCamera.IsChecked==true,appCaptureSelected);
        if(editor.ShowDialog()!=true||editor.Result==null)return;
        layouts=editor.Result;UseCustomLayout.IsChecked=true;
        RefreshLayoutStatus();SaveLayoutSettings();
    }
}

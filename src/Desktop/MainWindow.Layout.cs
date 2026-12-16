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
    // Update only the existing validated composition model. Nothing here
    // mutates an active native encoder or changes capture authorization.
    private void StudioChangeLayer(LayoutLayer layer,string command)
    {
        if(!SceneEditIdle)return;
        if(command=="lock"){
            string key=StudioLockKey(layer);if(!studioLocked.Add(key))studioLocked.Remove(key);
            RenderStudioLayout();return;
        }
        if(StudioLayerLocked(layer)){StudioEditStatus.Text="Unlock the source first.";return;}
        var saved=FindCustom((StudioSceneChoices.SelectedItem as StudioSceneChoice)?.Id);
        var pair=saved?.Layouts??(UseCustomLayout.IsChecked==true?layouts:studioDefaultLayouts);
        var orientation=pair.For(studioVertical);
        var list=orientation.Layers.ToList();int index=list.FindIndex(l=>ReferenceEquals(l,layer));
        // Default layouts are freshly allocated, so match by value if necessary.
        if(index<0)index=list.IndexOf(layer);if(index<0)return;
        try{
            switch(command){
                case "eye":list[index]=layer with{Visible=!layer.Visible};break;
                case "up":case "down":
                    int next=index+(command=="up"?1:-1);
                    if(next<0||next>=list.Count||StudioLayerLocked(list[next]))return;
                    (list[index],list[next])=(list[next],list[index]);break;
                case "rect":
                    // Direct manipulation on the stage; the pending rectangle is validated by the layer model below.
                    if(studioPendingRect is not {} rect)return;
                    list[index]=layer with{X=rect.X,Y=rect.Y,Width=rect.Width,Height=rect.Height};break;
                case "center":list[index]=layer with{X=(orientation.Width-layer.Width)/2,Y=(orientation.Height-layer.Height)/2};break;
                case "fit":list[index]=layer with{X=0,Y=0,Width=orientation.Width,Height=orientation.Height};break;
                case "reset":
                    var standard=SceneLayout.Default(studioVertical).Layers.FirstOrDefault(l=>l.Source==layer.Source);
                    list[index]=standard==null?layer with{X=0,Y=0,Crop=new()}:layer with{X=standard.X,Y=standard.Y,Width=standard.Width,Height=standard.Height,Crop=new(),CameraRoundness=0};break;
                case "apply":
                    int Value(System.Windows.Controls.TextBox field)=>int.Parse(field.Text,System.Globalization.CultureInfo.InvariantCulture);
                    list[index]=layer with{X=Value(StudioEditX),Y=Value(StudioEditY),Width=Value(StudioEditWidth),Height=Value(StudioEditHeight),CameraRoundness=layer.Source==LayoutSource.Camera?Value(StudioEditRadius):0,Crop=new LayerCrop(Value(StudioCropLeft),Value(StudioCropTop),Value(StudioCropRight),Value(StudioCropBottom))};break;
                default:return;
            }
            var updated=orientation with{Layers=list.ToArray()};
            var result=studioVertical?pair with{Vertical=updated}:pair with{Horizontal=updated};result.Validate();
            if(saved!=null){CustomSceneLibrary.ValidateLayouts(result);int i=customScenes.FindIndex(s=>s.Id==saved.Id);if(i<0)return;customScenes[i]=saved with{Layouts=result};SaveCustomScenes();}
            else{layouts=result;UseCustomLayout.IsChecked=true;SaveLayoutSettings();}
            RenderStudioLayout();StudioEditStatus.Text="Layout updated.";
        }catch(Exception ex) when(ex is ArgumentException or FormatException or OverflowException){StudioEditStatus.Text=ex.Message;}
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
        var editor=new LayoutEditorWindow(this,layouts,EnginePath(),CaptureDisplay.SelectedItem as DisplayCapture,EnableCamera.IsChecked==true,appCaptureSelected,initialSource:studioAddKind);
        if(editor.ShowDialog()!=true||editor.Result==null)return;
        layouts=editor.Result;UseCustomLayout.IsChecked=true;
        RefreshLayoutStatus();SaveLayoutSettings();
    }
}

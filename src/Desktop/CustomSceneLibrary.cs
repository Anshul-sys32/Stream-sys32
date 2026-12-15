using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed record CustomScene(string Id,string Name,SceneLayouts Layouts);
internal sealed record PreparedCustomScene(string Id,string Name,string? Horizontal,string? Vertical,SceneLayouts Layouts);
internal sealed class PreparedCustomScenes : IDisposable
{
    internal IReadOnlyList<PreparedCustomScene> Scenes{get;}
    private readonly List<string> files;
    private readonly List<PreparedLayouts> staged;
    private PreparedCustomScenes(List<PreparedCustomScene> scenes,List<string> files,List<PreparedLayouts> staged){Scenes=scenes.AsReadOnly();this.files=files;this.staged=staged;}
    internal static PreparedCustomScenes Prepare(IReadOnlyList<CustomScene> scenes,bool horizontal,bool vertical,int height)
    {
        if(scenes.Count>4)throw new ArgumentException("Maximum four custom scenes.");
        var result=new List<PreparedCustomScene>();var files=new List<string>();var staged=new List<PreparedLayouts>();
        try{
            foreach(var scene in scenes)
            {
                CustomSceneLibrary.Validate(scene);
                var assets=LayoutMedia.Stage(scene.Layouts,horizontal,vertical);staged.Add(assets);
                string? h=null,v=null;
                if(horizontal){h=CustomSceneLibrary.Render(assets.Layouts.Horizontal,height,true);files.Add(h);}
                if(vertical){v=CustomSceneLibrary.Render(assets.Layouts.Vertical,height,true);files.Add(v);}
                result.Add(new(scene.Id,scene.Name,h,v,assets.Layouts));
            }
            return new(result,files,staged);
        }catch{foreach(var item in staged)item.Dispose();foreach(var path in files)try{File.Delete(path);}catch{}throw;}
    }
    public void Dispose(){foreach(var item in staged)item.Dispose();foreach(var path in files)try{File.Delete(path);}catch{}}
}
internal static class CustomSceneLibrary
{
    internal static void Validate(CustomScene scene)
    {
        if(!Guid.TryParseExact(scene.Id,"N",out _)||string.IsNullOrWhiteSpace(scene.Name)||scene.Name.Length>60||scene.Name.Any(char.IsControl))throw new ArgumentException("Invalid scene name.");
        ValidateLayouts(scene.Layouts);
    }
    internal static void ValidateLayouts(SceneLayouts layouts)
    {
        layouts.Validate();
        foreach(var layout in new[]{layouts.Horizontal,layouts.Vertical})
            if(layout.Layers.Any(l=>l.Visible&&(l.Source is LayoutSource.Screen or LayoutSource.Camera))||!layout.Layers.Any(l=>l.Visible)||layout.Layers.Count(l=>l.Visible&&l.Source==LayoutSource.Gif)>1)
                throw new ArgumentException("Each orientation needs a visible image, GIF, text or browser layer; one visible GIF maximum and no capture sources.");
    }
    internal static void DrawLayer(DrawingContext dc,LayoutLayer layer,BitmapSource source,double scale)
    {
        int sw=source.PixelWidth,sh=source.PixelHeight;var c=layer.Crop;int x=sw*c.Left/100,y=sh*c.Top/100;
        int cw=Math.Clamp(sw*(100-c.Left-c.Right)/100,1,sw-x),ch=Math.Clamp(sh*(100-c.Top-c.Bottom)/100,1,sh-y);
        var cropped=new CroppedBitmap(source,new Int32Rect(x,y,cw,ch));
        double fit=Math.Min(layer.Width*scale/cw,layer.Height*scale/ch),dw=cw*fit,dh=ch*fit;
        dc.DrawImage(cropped,new Rect(layer.X*scale+(layer.Width*scale-dw)/2,layer.Y*scale+(layer.Height*scale-dh)/2,dw,dh));
    }
    internal static string Render(SceneLayout layout,int height,bool browserPlaceholder=false)
    {
        layout.Validate();if(height is not (720 or 1080))throw new ArgumentException("Invalid scene size.");
        if(layout.Layers.Any(l=>l.Visible&&(l.Source is LayoutSource.Screen or LayoutSource.Camera))||!layout.Layers.Any(l=>l.Visible))throw new ArgumentException("Invalid custom scene layers.");
        if(!browserPlaceholder&&layout.Layers.Any(l=>l.Visible&&l.Source==LayoutSource.Browser))throw new ArgumentException("Browser layers are live only. Switch to this custom scene from live controls, or hide browser layers for static break/ending assignments.");
        int w=layout.Vertical?height:height*16/9,h=layout.Vertical?height*16/9:height;
        double scale=w/(double)layout.Width;
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,w,h));
            foreach(var layer in layout.Layers.Where(l=>l.Visible))
            {
                if(layer.Source==LayoutSource.Browser)continue; // Live browser layers are transparent in static snapshots.
                if(layer.ImageBinding is {} binding){DrawLayer(dc,layer,BoundImageMedia.Fallback(binding),scale);continue;}
                if(layer.Source==LayoutSource.Text){DrawLayer(dc,layer,SceneTextRaster.Bitmap(layer,new Dictionary<string,string>()),scale);continue;}
                if(layer.Source==LayoutSource.Gif){using var animation=NativeSceneMedia.DecodeGif(layer.Path!);var gif=BitmapSource.Create(animation.Width,animation.Height,96,96,PixelFormats.Pbgra32,null,animation.Pixels(0),animation.Width*4);DrawLayer(dc,layer,gif,scale);continue;}
                LayoutMedia.Preview(layer.Path!,LayoutSource.Image);
                using var input=new FileStream(layer.Path!,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(input.Length is <8 or >LayoutMedia.MaxBytes)throw new ArgumentException("Invalid scene image size.");
                var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
                if(decoder is not (PngBitmapDecoder or JpegBitmapDecoder)||decoder.Frames.Count!=1)throw new ArgumentException("Invalid static scene image.");
                var source=decoder.Frames[0];int sw=source.PixelWidth,sh=source.PixelHeight;
                if(sw is <2 or >4096||sh is <2 or >4096)throw new ArgumentException("Scene image dimensions exceed the limit.");
                var c=layer.Crop;int x=sw*c.Left/100,y=sh*c.Top/100;
                int cw=Math.Clamp(sw*(100-c.Left-c.Right)/100,1,sw-x),ch=Math.Clamp(sh*(100-c.Top-c.Bottom)/100,1,sh-y);
                var cropped=new CroppedBitmap(source,new Int32Rect(x,y,cw,ch));
                // Fully detach the decoded bitmap from the file before closing it.
                var copy=new WriteableBitmap(cropped);copy.Freeze();
                double fit=Math.Min(layer.Width*scale/cw,layer.Height*scale/ch),dw=cw*fit,dh=ch*fit;
                dc.DrawImage(copy,new Rect(layer.X*scale+(layer.Width*scale-dw)/2,layer.Y*scale+(layer.Height*scale-dh)/2,dw,dh));
            }
        }
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        var path=Path.Combine(Path.GetTempPath(),"stream-sys32-scene-"+Guid.NewGuid().ToString("N")+".png");
        try{using var output=new FileStream(path,FileMode.CreateNew);png.Save(output);return path;}catch{try{File.Delete(path);}catch{}throw;}
    }
}
public partial class MainWindow
{
    private List<CustomScene> customScenes=new();
    private string? breakCustomId,endingCustomId,sceneCuePath;
    private int customActive=-1;
    private SceneTransitionCue? previewCue;
    private bool customSceneSettingsReady,sceneLoadFailed,sceneAssetIncomplete;
    private static string CustomScenesPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","custom-scenes.json");
    private sealed record SceneSettings(CustomScene[] Scenes,string? BreakId,string? EndingId,bool Enabled,string? CuePath,bool CueEnabled,int CueOutput,double Volume,bool BreakEnabled=false,bool EndingEnabled=false,string? BreakPath=null,string? EndingPath=null);
    private bool SceneEditIdle=>session==null&&Config.IsEnabled&&!captureProbeBusy&&!pairingBusy&&youtubeOperation==null;
    private CustomScene? FindCustom(string? id)=>customScenes.FirstOrDefault(s=>s.Id==id);
    private void LoadCustomScenes()
    {
        try
        {
            if(!File.Exists(CustomScenesPath))return;
            using var input=new FileStream(CustomScenesPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length>256*1024)throw new IOException();
            var saved=JsonSerializer.Deserialize<SceneSettings>(input)??throw new IOException();
            if(saved.Scenes==null||saved.Scenes.Length>4||saved.Scenes.Select(s=>s.Id).Distinct().Count()!=saved.Scenes.Length)throw new IOException();
            foreach(var s in saved.Scenes)CustomSceneLibrary.Validate(s);
            customScenes=saved.Scenes.ToList();breakCustomId=FindCustom(saved.BreakId)?.Id;endingCustomId=FindCustom(saved.EndingId)?.Id;
            CustomScenesEnabled.IsChecked=saved.Enabled;
            customBreakPath=breakCustomId==null?saved.BreakPath:null;customEndingPath=endingCustomId==null?saved.EndingPath:null;
            BreakImageLabel.Text=FindCustom(breakCustomId)?.Name??(customBreakPath==null?"Built-in break screen":Path.GetFileName(customBreakPath));
            EndingImageLabel.Text=FindCustom(endingCustomId)?.Name??(customEndingPath==null?"Built-in ending screen":Path.GetFileName(customEndingPath));
            EnableBreak.IsChecked=saved.BreakEnabled;EnableEnding.IsChecked=saved.EndingEnabled;
            sceneCuePath=saved.CuePath;SceneCueLabel.Text=sceneCuePath==null?"No sound selected":Path.GetFileName(sceneCuePath);
            SceneCueEnabled.IsChecked=saved.CueEnabled&&sceneCuePath!=null;SceneCueOutput.SelectedIndex=Math.Clamp(saved.CueOutput,0,1);
            SceneCueVolume.Value=double.IsFinite(saved.Volume)?Math.Clamp(saved.Volume,0,100):50;
        }catch{sceneLoadFailed=true;CustomSceneStatus.Text="Saved custom scenes could not be loaded. Original file retained.";}
        finally{customSceneSettingsReady=true;}
        if(!sceneLoadFailed)SaveCustomScenes(); // Migrate legacy media paths.
    }
    private void SceneSettingsChanged(object sender,RoutedEventArgs e){if(customSceneSettingsReady&&session==null)SaveCustomScenes();}
    private void SaveSceneSoundSettings(object sender,RoutedEventArgs e){if(SceneEditIdle)SaveCustomScenes();}
    private void SaveCustomScenes()
    {
        if(sceneLoadFailed){CustomSceneStatus.Text="Saved scene file is unreadable; move it aside and reopen before replacing it.";return;}
        string? temp=null;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(CustomScenesPath)!);
            temp=CustomScenesPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            var assets=new PersistentSceneAssets();
            var scenes=customScenes.Select(s=>s with {Layouts=assets.Layouts(s.Layouts)}).ToArray();
            var cue=assets.Sound(sceneCuePath);var br=assets.Image(customBreakPath);var end=assets.Image(customEndingPath);
            File.WriteAllText(temp,JsonSerializer.Serialize(new SceneSettings(scenes,breakCustomId,endingCustomId,CustomScenesEnabled.IsChecked==true,cue,SceneCueEnabled.IsChecked==true,SceneCueOutput.SelectedIndex,SceneCueVolume.Value,EnableBreak.IsChecked==true,EnableEnding.IsChecked==true,br,end)));
            if(File.Exists(CustomScenesPath))File.Replace(temp,CustomScenesPath,CustomScenesPath+".bak",true);else File.Move(temp,CustomScenesPath);
            temp=null;
            customScenes=scenes.ToList();sceneCuePath=cue;customBreakPath=br;customEndingPath=end;
            sceneAssetIncomplete=assets.Incomplete;
            if(sceneAssetIncomplete)CustomSceneStatus.Text="Some media could not be copied to AppData. Original paths retained; reselect missing assets.";
        }catch{CustomSceneStatus.Text="Settings could not be saved to disk.";}
        finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
    private void RefreshCustomLibrary(){CustomSceneList.ItemsSource=customScenes.ToArray();CustomSceneStatus.Text=sceneLoadFailed?"Saved scene file is unreadable; original retained.":$"{customScenes.Count}/4 saved scenes."+(sceneAssetIncomplete?" Some media could not be copied to AppData; reselect missing assets.":"");RefreshSceneShortcutRows();}
    private void OpenCustomSceneLibrary(object sender,RoutedEventArgs e){if(!SceneEditIdle)return;RefreshCustomLibrary();NavigateCard(Config.Items.IndexOf(CustomSceneLibraryPage));}
    private string? AskSceneName(string initial)
    {
        var box=new TextBox{Text=initial,MaxLength=60,Margin=new Thickness(0,8,0,12)};
        var dialog=new Window{Owner=this,Title="Scene name",Width=420,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        ApplySecondaryTheme(dialog,this);
        var root=new StackPanel{Margin=new Thickness(16)};root.Children.Add(new TextBlock{Text="Name your scene"});root.Children.Add(box);
        var ok=new Button{Content="Save",IsDefault=true};ok.Click+=(_,_)=>{if(!string.IsNullOrWhiteSpace(box.Text)&&!box.Text.Any(char.IsControl))dialog.DialogResult=true;};root.Children.Add(ok);
        dialog.Content=root;dialog.Loaded+=(_,_)=>{box.Focus();box.SelectAll();};
        return dialog.ShowDialog()==true?box.Text.Trim():null;
    }
    private void CreateCustomScene(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle||customScenes.Count>=4)return;
        var name=AskSceneName("Scene "+(customScenes.Count+1));if(name==null)return;
        var editor=new LayoutEditorWindow(this,SceneLayouts.Default(),"",null,false,true,true);
        if(editor.ShowDialog()!=true||editor.Result==null)return;
        customScenes.Add(new(Guid.NewGuid().ToString("N"),name,editor.Result));CustomScenesEnabled.IsChecked=true;SaveCustomScenes();RefreshCustomLibrary();
    }
    private void EditCustomScene(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle||CustomSceneList.SelectedItem is not CustomScene selected)return;
        var editor=new LayoutEditorWindow(this,selected.Layouts,"",null,false,true,true,initialSource:studioAddKind);
        if(editor.ShowDialog()!=true||editor.Result==null)return;
        int index=customScenes.FindIndex(s=>s.Id==selected.Id);if(index<0)return;
        customScenes[index]=selected with {Layouts=editor.Result};SaveCustomScenes();RefreshCustomLibrary();
    }
    private void RenameCustomScene(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle||CustomSceneList.SelectedItem is not CustomScene selected)return;
        var name=AskSceneName(selected.Name);if(name==null)return;
        int index=customScenes.FindIndex(s=>s.Id==selected.Id);if(index<0)return;customScenes[index]=selected with {Name=name};
        if(breakCustomId==selected.Id)BreakImageLabel.Text=name;if(endingCustomId==selected.Id)EndingImageLabel.Text=name;
        SaveCustomScenes();RefreshCustomLibrary();
    }
    private void DeleteCustomScene(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle||CustomSceneList.SelectedItem is not CustomScene selected||MessageBox.Show(this,"Delete this saved composition? Original images are not deleted.","Delete scene",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        customScenes.RemoveAll(s=>s.Id==selected.Id);if(sceneShortcuts.Remove(selected.Id))SaveShortcutSettings();
        if(breakCustomId==selected.Id){breakCustomId=null;customBreakPath=null;BreakImageLabel.Text="Built-in break screen";}
        if(endingCustomId==selected.Id){endingCustomId=null;customEndingPath=null;EndingImageLabel.Text="Built-in ending screen";}
        SaveCustomScenes();RefreshCustomLibrary();
    }
    private void AssignBreakCustomScene(object sender,RoutedEventArgs e)=>AssignCustomScene(sender,false);
    private void AssignEndingCustomScene(object sender,RoutedEventArgs e)=>AssignCustomScene(sender,true);
    private void AssignCustomScene(object sender,bool ending)
    {
        if(!SceneEditIdle||sender is not Button button)return;
        if(customScenes.Count==0){MessageBox.Show(this,"Create a scene in Scene editor & library first.","Custom scenes");return;}
        var menu=new ContextMenu();
        foreach(var scene in customScenes)
        {
            var item=new MenuItem{Header=scene.Name};item.Click+=(_,_)=>{
                if(!SceneEditIdle||FindCustom(scene.Id)==null)return;
                if(ending){endingCustomId=scene.Id;customEndingPath=null;EndingImageLabel.Text=scene.Name;EnableEnding.IsChecked=true;}
                else{breakCustomId=scene.Id;customBreakPath=null;BreakImageLabel.Text=scene.Name;EnableBreak.IsChecked=true;}
                SaveCustomScenes();
            };menu.Items.Add(item);
        }
        button.ContextMenu=menu;menu.PlacementTarget=button;menu.IsOpen=true;
    }
    private void ShowLiveCustomScenes(object sender,RoutedEventArgs e)
    {
        if(session is not {} active||!active.CanSwitchCustomScene||sceneBusy||endingActive||sender is not Button button)return;
        var menu=new ContextMenu();
        void Add(string label,int index){var item=new MenuItem{Header=label,IsEnabled=index!=customActive||breakActive};item.Click+=async (_,_)=>await SelectCustomScene(active,index);menu.Items.Add(item);}
        Add("Return to stream layout",-1);
        for(int i=0;i<active.CustomScenes.Count;i++)Add(active.CustomScenes[i].Name,i);
        button.ContextMenu=menu;menu.PlacementTarget=button;menu.IsOpen=true;
    }
    private async Task SelectCustomScene(StreamingSession active,int index)
    {
        if(session!=active||sceneBusy||endingActive||bitrateRestarting)return;
        sceneBusy=true;RenderSceneControls();
        try{if(await active.SetCustomSceneAsync(index)&&session==active){customActive=index;breakActive=false;cameraActive=false;}}
        finally{sceneBusy=false;RenderSceneControls();}
    }
    private void ChooseSceneCue(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle)return;
        var picker=new OpenFileDialog{Title="Choose short scene switching WAV",Filter="PCM WAV (*.wav)|*.wav"};
        if(picker.ShowDialog(this)!=true)return;
        try{using var check=SceneTransitionCue.Load(picker.FileName,false,SceneCueVolume.Value);sceneCuePath=picker.FileName;SceneCueLabel.Text=Path.GetFileName(sceneCuePath);SceneCueEnabled.IsChecked=true;SaveCustomScenes();}
        catch{SceneCueLabel.Text="Invalid WAV. Use 48 kHz, 16-bit stereo PCM, up to 3 seconds.";}
    }
    private void PreviewSceneCue(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle||sceneCuePath==null)return;
        try{previewCue?.Dispose();previewCue=SceneTransitionCue.Load(sceneCuePath,false,SceneCueVolume.Value);previewCue.Trigger();}
        catch{SceneCueLabel.Text="Sound preview failed. Choose a valid WAV.";}
    }
    private void RemoveSceneCue(object sender,RoutedEventArgs e)
    {
        if(!SceneEditIdle)return;previewCue?.Dispose();previewCue=null;sceneCuePath=null;SceneCueLabel.Text="No sound selected";SceneCueEnabled.IsChecked=false;SaveCustomScenes();
    }
    private SceneTransitionCue? PrepareTransitionCue(bool native)
    {
        previewCue?.Dispose();previewCue=null;SaveCustomScenes();
        if(SceneCueEnabled.IsChecked!=true)return null;
        if(sceneCuePath==null)throw new ArgumentException("Choose a scene switching WAV or disable the sound.");
        bool outgoing=SceneCueOutput.SelectedIndex==1;
        if(outgoing&&!native)throw new ArgumentException("Outgoing transition sound requires the native engine; choose local notification for FFmpeg.");
        return SceneTransitionCue.Load(sceneCuePath,outgoing,SceneCueVolume.Value);
    }
}

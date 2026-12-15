using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private sealed record StudioSceneChoice(string Name,string? Id)
    {
        public override string ToString()=>Name;
    }
    private bool studioVertical,studioUpdating,studioWasHome;
    private void RefreshStudioWorkspace()
    {
        if(StudioHomeWorkspace==null||StudioLiveWorkspace==null||StudioSidebarWidth==null||Config==null||WorkflowMonitor==null)return;
        bool home=!monitoring&&ReferenceEquals(Config.SelectedItem,StudioHomePage);
        bool workspace=home||monitoring&&WorkflowMonitor.SelectedIndex==0;
        StudioLegacySidebar.Visibility=workspace?Visibility.Collapsed:Visibility.Visible;
        StudioSidebarWidth.Width=new GridLength(workspace?0:174);
        StudioSidebarGap.Width=new GridLength(workspace?0:14);
        StudioRoot.Margin=new Thickness(workspace?8:14);
        StudioHeader.Margin=new Thickness(0,0,0,workspace?5:12);
        StudioFooter.Margin=new Thickness(0,workspace?5:16,0,0);
        StudioFooter.Padding=workspace?new Thickness(8,4):new Thickness(16,12);
        if(home&&!studioWasHome)RefreshStudioSceneList();
        studioWasHome=home;
        if(home)StudioSetupSummary.Text=SelectedRouteSummary.Text+" · "+SelectedOutputHeight+"p / "+FpsValue.Text+" fps";
    }
    private void RefreshStudioSceneList()
    {
        if(StudioSceneChoices==null||studioUpdating)return;
        studioUpdating=true;
        try{
            string? selected=(StudioSceneChoices.SelectedItem as StudioSceneChoice)?.Id;
            var choices=new[]{new StudioSceneChoice("Main gameplay",null)}
                .Concat(customScenes.Select(s=>new StudioSceneChoice(s.Name,s.Id))).ToArray();
            StudioSceneChoices.ItemsSource=choices;
            StudioSceneChoices.SelectedItem=choices.FirstOrDefault(c=>c.Id==selected)??choices[0];
        }finally{studioUpdating=false;}
        RenderStudioLayout();
    }
    private void StudioSceneSelected(object sender,SelectionChangedEventArgs e){if(!studioUpdating)RenderStudioLayout();}
    private void StudioHorizontal(object sender,RoutedEventArgs e){studioVertical=false;RenderStudioLayout();}
    private void StudioVertical(object sender,RoutedEventArgs e){studioVertical=true;RenderStudioLayout();}
    private void StudioSourceSelected(object sender,RoutedPropertyChangedEventArgs<object> e)
    {
        if(studioUpdating||StudioLayerName==null)return;
        if(e.NewValue is TreeViewItem {Tag:LayoutLayer layer}){
            StudioLayerName.Text=layer.Name;
            StudioLayerDetails.Text=$"{layer.Source}\n{(layer.Visible?"Visible":"Hidden")}\nX {layer.X} · Y {layer.Y}\n{layer.Width} × {layer.Height} px\nCrop L/T/R/B\n{layer.Crop.Left} / {layer.Crop.Top} / {layer.Crop.Right} / {layer.Crop.Bottom}%";
        }else{StudioLayerName.Text="Select a source";StudioLayerDetails.Text="";}
    }
    private void RenderStudioLayout()
    {
        if(StudioSourceTree==null||StudioLayoutCanvas==null||StudioSceneChoices==null)return;
        var choice=StudioSceneChoices.SelectedItem as StudioSceneChoice;
        var saved=FindCustom(choice?.Id);
        var layout=(saved?.Layouts??(UseCustomLayout.IsChecked==true?layouts:SceneLayouts.Default())).For(studioVertical);
        StudioCanvasTitle.Text=$"LAYOUT · {layout.Width} × {layout.Height}";
        StudioLayoutCanvas.Width=layout.Width;StudioLayoutCanvas.Height=layout.Height;
        StudioLayoutCanvas.Children.Clear();StudioSourceTree.Items.Clear();
        StudioLayerName.Text="Select a source";StudioLayerDetails.Text="";
        // This is a structural preview, not a screenshot or a live media source.
        // Preserve the actual layer order in the tree, even when categories alternate.
        TreeViewItem? group=null;string? category=null;
        foreach(var layer in layout.Layers.Reverse()){
            string next=layer.Source switch{LayoutSource.Screen=>"Capture",LayoutSource.Camera=>"Camera",LayoutSource.Browser=>"Browser overlays",_=>"Media & text"};
            if(category!=next){
                category=next;group=new TreeViewItem{Header=next,IsExpanded=true};StudioSourceTree.Items.Add(group);
            }
            var label=new TextBlock{Text=(layer.Visible?"":"[Hidden] ")+layer.Name,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=170,ToolTip=layer.Name};
            group!.Items.Add(new TreeViewItem{Header=label,Tag=layer});
        }
        foreach(var layer in layout.Layers.Where(l=>l.Visible)){
            var edge=new SolidColorBrush(layer.Source switch{LayoutSource.Camera=>Color.FromRgb(16,185,129),LayoutSource.Browser=>Color.FromRgb(56,189,248),_=>Color.FromRgb(100,116,139)});
            var shape=new Border{Width=layer.Width,Height=layer.Height,BorderBrush=edge,BorderThickness=new Thickness(4),Background=new SolidColorBrush(layer.Source==LayoutSource.Screen?Color.FromRgb(22,34,49):Color.FromArgb(230,25,34,47)),ClipToBounds=true};
            shape.Child=new TextBlock{Text=layer.Name,FontSize=Math.Clamp(layer.Width/15d,18,42),Foreground=Brushes.White,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis};
            Canvas.SetLeft(shape,layer.X);Canvas.SetTop(shape,layer.Y);StudioLayoutCanvas.Children.Add(shape);
        }
    }
    private void StudioAddScene(object sender,RoutedEventArgs e){CreateCustomScene(sender,e);RefreshStudioSceneList();}
    private void StudioEditScene(object sender,RoutedEventArgs e)
    {
        if(!Config.IsEnabled||session!=null)return;
        var choice=StudioSceneChoices.SelectedItem as StudioSceneChoice;
        if(FindCustom(choice?.Id) is {} saved){RefreshCustomLibrary();CustomSceneList.SelectedItem=CustomSceneList.Items.Cast<CustomScene>().FirstOrDefault(s=>s.Id==saved.Id);EditCustomScene(sender,e);}
        else EditStreamLayout(sender,e);
        RefreshStudioSceneList();
    }
    private void StudioConfigPage(object sender,RoutedEventArgs e)
    {
        if(!Config.IsEnabled||session!=null||sender is not Button b||!int.TryParse(b.Tag?.ToString(),out int page)||page<0||page>=Config.Items.Count)return;
        workflowParents.Clear();routeBack=NetworkMode.SelectedIndex==2?0:13;
        if(page==33)LoadPlaybackOutputs();
        Config.SelectedIndex=page;RefreshWorkflow();
    }
    private void StudioOpenMixer(object sender,RoutedEventArgs e)
    {
        if(!monitoring||!mixerState.Installed||!mixerState.ShowInLiveControls)return;
        WorkflowMonitor.SelectedItem=MoreControlsPage;OpenLiveAudioMixerShortcut(sender,e);
    }
}

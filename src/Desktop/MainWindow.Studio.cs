using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamSys32.Studio;
using Canvas=System.Windows.Controls.Canvas;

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
        if(StudioHomeWorkspace==null||StudioLiveWorkspace==null||Config==null||WorkflowMonitor==null)return;
        bool home=!monitoring&&ReferenceEquals(Config.SelectedItem,StudioHomePage);
        bool workspace=home||monitoring&&WorkflowMonitor.SelectedIndex==0;
        StudioRoot.Margin=new Thickness(6);
        StudioHeader.Margin=new Thickness(0,0,0,3);
        StudioFooter.Margin=new Thickness(0,3,0,0);
        StudioFooter.Padding=new Thickness(6,3,6,3);
        RefreshStudioShell(home,workspace);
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
        if(studioRendering||studioUpdating||StudioLayerName==null)return;
        if(e.NewValue is TreeViewItem {Tag:LayoutLayer layer}){
            studioSelected=(layer.Source,layer.Name);
            StudioLayerName.Text=layer.Name;
            StudioLayerDetails.Text=$"{layer.Source} · {(layer.Visible?"Visible":"Hidden")} · Crop {layer.Crop.Left}/{layer.Crop.Top}/{layer.Crop.Right}/{layer.Crop.Bottom}%";
            LoadStudioInspector(layer);
        }else{studioSelected=null;StudioLayerName.Text="Select a source";StudioLayerDetails.Text="";LoadStudioInspector(null);}
        StudioHighlightSelection();
    }
    // The tree is rebuilt on every render; selection is ignored while that happens and then restored by name.
    private void RenderStudioLayout()
    {
        studioRendering=true;
        try{RenderStudioLayoutCore();}finally{studioRendering=false;}
        StudioRestoreSelection();
    }
    private void RenderStudioLayoutCore()
    {
        if(StudioSourceTree==null||StudioLayoutCanvas==null||StudioSceneChoices==null)return;
        var choice=StudioSceneChoices.SelectedItem as StudioSceneChoice;
        var saved=FindCustom(choice?.Id);
        var layout=(saved?.Layouts??(UseCustomLayout.IsChecked==true?layouts:studioDefaultLayouts)).For(studioVertical);
        studioStageLayout=layout;
        StudioCanvasTitle.Text=$"LAYOUT · {layout.Width} × {layout.Height}";
        StudioLayoutCanvas.Width=layout.Width;StudioLayoutCanvas.Height=layout.Height;
        StudioLayoutCanvas.Children.Clear();StudioSourceTree.Items.Clear();
        StudioLayerName.Text="Select a source";StudioLayerDetails.Text="";LoadStudioInspector(null);
        // This is a structural preview, not a screenshot or a live media source.
        // Preserve the actual layer order in the tree, even when categories alternate.
        TreeViewItem? group=null;string? category=null;
        foreach(var layer in layout.Layers.Reverse()){
            string next=layer.Source switch{LayoutSource.Screen=>"Capture",LayoutSource.Camera=>"Camera",LayoutSource.Browser=>"Browser overlays",_=>"Media & text"};
            if(category!=next){
                category=next;group=new TreeViewItem{Header=next,IsExpanded=true,Style=(Style)FindResource("StudioSourceTreeItem")};StudioSourceTree.Items.Add(group);
            }
            var label=new TextBlock{Text=(layer.Visible?"":"[Hidden] ")+layer.Name,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=170,ToolTip=layer.Name};
            group!.Items.Add(new TreeViewItem{Header=StudioSourceRow(label,layer),Tag=layer,Style=(Style)FindResource("StudioSourceTreeItem")});
        }
        foreach(var layer in layout.Layers.Where(l=>l.Visible)){
            var edge=new SolidColorBrush(StudioEdgeColor(layer.Source));
            var shape=new Border{Width=layer.Width,Height=layer.Height,BorderBrush=edge,BorderThickness=new Thickness(4),Background=new SolidColorBrush(layer.Source==LayoutSource.Screen?Color.FromRgb(22,34,49):Color.FromArgb(230,25,34,47)),ClipToBounds=true,Tag=layer,Cursor=System.Windows.Input.Cursors.SizeAll};
            shape.Child=new TextBlock{Text=layer.Name,FontSize=Math.Clamp(layer.Width/15d,18,42),Foreground=Brushes.White,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,IsHitTestVisible=false};
            Canvas.SetLeft(shape,layer.X);Canvas.SetTop(shape,layer.Y);StudioLayoutCanvas.Children.Add(shape);
        }
        DrawStudioGuides(layout);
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
    // Measure/arrange the real native workspace without starting capture or
    // publishing. Used by the disposable Windows installer validation.
    internal void VerifyStudioWorkspace()
    {
        void Check(Grid workspace,double width,double height)
        {
            StudioRoot.Measure(new Size(width,height));
            StudioRoot.Arrange(new Rect(0,0,width,height));StudioRoot.UpdateLayout();
            if(workspace.ActualWidth<=0||workspace.ActualHeight<=0)throw new InvalidOperationException("Studio workspace not arranged.");
            void Walk(DependencyObject item)
            {
                if(item is UIElement element&&element.Visibility!=Visibility.Visible)return;
                // Scrolling component lists are explicitly permitted.
                if(item is ScrollViewer||item is ListBox||item is TreeView)return;
                if(item is Button button){
                    var bounds=button.TransformToAncestor(workspace).TransformBounds(new Rect(new Point(),button.RenderSize));
                    if(bounds.Width<10||bounds.Height<20||bounds.Left<-.5||bounds.Top<-.5||bounds.Right>workspace.ActualWidth+.5||bounds.Bottom>workspace.ActualHeight+.5)
                        throw new InvalidOperationException("Studio control does not fit: "+button.Content+" at "+width+" × "+height+"; "+bounds);
                }
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)Walk(VisualTreeHelper.GetChild(item,i));
            }
            Walk(workspace);
        }
        // Exercise real WPF controls and the two extreme theme palettes.
        // Check both the normal list surface and the selected row surface.
        monitoring=false;WorkflowMonitor.Visibility=Visibility.Collapsed;Config.Visibility=Visibility.Visible;Config.SelectedItem=StudioHomePage;RefreshWorkflow();
        foreach(var theme in new[]{"studio","light","crimson","teal","midnight","graphite"}){
            ApplyTheme(theme);
            Check(StudioHomeWorkspace,1320,800);
            var expected=StudioPalette.Get(theme);
            void Match(Brush brush,string key){
                if(brush is not SolidColorBrush color||color.Color!=(Color)ColorConverter.ConvertFromString(expected[key]))
                    throw new InvalidOperationException("Scene theme mismatch: "+theme+" "+key);
            }
            Match(StudioSceneChoices.Background,"FieldBrush");Match(StudioSceneChoices.Foreground,"InkBrush");
            Match(StudioSourceTree.Background,"FieldBrush");Match(StudioSourceTree.Foreground,"InkBrush");
            var selected=StudioSceneChoices.ItemContainerGenerator.ContainerFromItem(StudioSceneChoices.SelectedItem) as ListBoxItem??throw new InvalidOperationException("Scene row not generated.");
            selected.ApplyTemplate();
            Match(selected.Foreground,"InkBrush");
            var row=selected.Template.FindName("SceneRow",selected) as Border??throw new InvalidOperationException("Scene row template missing.");
            Match(row.Background,"HoverBrush");Match(row.BorderBrush,"AccentBrush");
            if(StudioPalette.Contrast(expected["InkBrush"],expected["FieldBrush"])<4.5||StudioPalette.Contrast(expected["InkBrush"],expected["HoverBrush"])<4.5)
                throw new InvalidOperationException("Scene contrast below 4.5:1: "+theme);
            if(StudioSourceTree.Items[0] is TreeViewItem group&&group.Items[0] is TreeViewItem leaf){
                leaf.IsSelected=true;leaf.ApplyTemplate();Match(leaf.Foreground,"InkBrush");
                var sourceRow=leaf.Template.FindName("SourceRow",leaf) as Border??throw new InvalidOperationException("Source row template missing.");
                Match(sourceRow.Background,"HoverBrush");
                leaf.IsSelected=false;
            }
        }
        ApplyTheme(StudioPalette.DefaultId);
        // Exercise the actual header command and every configuration surface.
        StudioShellCommand(new Button{Tag="destinations"},new RoutedEventArgs());
        if(Config.SelectedIndex!=2||StudioPageHeader.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Destination command did not open the Studio page host.");
        Check(StudioRoot,1280,680);
        ReturnStudio();
        if(!ReferenceEquals(Config.SelectedItem,StudioHomePage)||StudioPageHeader.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Destination page did not return to the Studio workspace.");
        foreach(var page in Config.Items.OfType<TabItem>().ToArray()){
            Config.SelectedItem=page;RefreshWorkflow();
            if(StudioPageHeader.Visibility!=(ReferenceEquals(page,StudioHomePage)?Visibility.Collapsed:Visibility.Visible))
                throw new InvalidOperationException("Inconsistent Studio page host: "+page.Header);
        }
        foreach(var size in new[]{new Size(1280,680),new Size(1920,1040),new Size(3840,2120),new Size(1000,580)}){
            monitoring=false;WorkflowMonitor.Visibility=Visibility.Collapsed;Config.Visibility=Visibility.Visible;Config.SelectedItem=StudioHomePage;RefreshWorkflow();
            Check(StudioHomeWorkspace,size.Width,size.Height);Check(StudioRoot,size.Width,size.Height);
            monitoring=true;Config.Visibility=Visibility.Collapsed;WorkflowMonitor.Visibility=Visibility.Visible;WorkflowMonitor.SelectedIndex=0;RefreshWorkflow();
            Check(StudioLiveWorkspace,size.Width,size.Height);Check(StudioRoot,size.Width,size.Height);
            WebcamOrientationPanel.Visibility=Visibility.Visible;AppPrivacyPanel.Visibility=Visibility.Visible;
            Check(StudioLiveWorkspace,size.Width,size.Height);Check(StudioRoot,size.Width,size.Height);
            WebcamOrientationPanel.Visibility=Visibility.Collapsed;AppPrivacyPanel.Visibility=Visibility.Collapsed;
        }
    }
    private void StudioOpenMixer(object sender,RoutedEventArgs e)
    {
        if(!monitoring||!mixerState.Installed||!mixerState.ShowInLiveControls)return;
        WorkflowMonitor.SelectedItem=MoreControlsPage;OpenLiveAudioMixerShortcut(sender,e);
    }
}

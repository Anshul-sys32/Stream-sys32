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
        RefreshStudioShell(home,workspace);
        if(home&&!studioWasHome)RefreshStudioSceneList();
        studioWasHome=home;
        if(!home)return;
        StudioSetupSummary.Text=$"{SelectedOutputHeight}p · {FpsValue.Text} fps · {Bitrate.Text} kbps";
        StudioCaptureSummary.Text=CaptureSourceSummary();
        StudioMicSummary.Text=string.IsNullOrWhiteSpace(MicrophoneDevice.Text)?"Off":MicrophoneDevice.Text.Trim();
        int count=rows.Count(row=>row.Enabled.IsChecked==true);
        StudioOutputSummary.Text=(RelayStressTest.IsChecked==true?"Local stress test":count==1?"1 destination":$"{count} destinations")+
            (Record.IsChecked==true?" · Recording on":"");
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
    private void StudioSceneSelected(object sender,SelectionChangedEventArgs e){if(!studioUpdating){studioSelected=null;RenderStudioLayout();}}
    private void StudioHorizontal(object sender,RoutedEventArgs e){if(studioVertical){studioVertical=false;RenderStudioLayout();}}
    private void StudioVertical(object sender,RoutedEventArgs e){if(!studioVertical){studioVertical=true;RenderStudioLayout();}}
    private void StudioSourceSelected(object sender,RoutedPropertyChangedEventArgs<object> e)
    {
        if(studioRendering||studioUpdating||StudioLayerName==null)return;
        if(e.NewValue is TreeViewItem {Tag:LayoutLayer layer}){
            studioSelected=(layer.Source,layer.Name);
            StudioLayerName.Text=layer.Name;
            StudioLayerDetails.Text=$"{layer.Source} · {(layer.Visible?"Visible":"Hidden")} · {layer.Width} × {layer.Height}";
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
        StudioOverviewName.Text=choice?.Name??"Main gameplay";
        StudioLayerCount.Text=$"{layout.Layers.Count(l=>l.Visible)} of {layout.Layers.Count()} sources visible";
        StudioCanvasTitle.Text=$"Layout · {layout.Width} × {layout.Height}";
        StudioShortsMenu.IsEnabled=!studioVertical;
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
            var label=new TextBlock{Text=layer.Name,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap,ToolTip=layer.Name};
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
        void CheckToolbar(StackPanel? expected)
        {
            if(StudioSetupTools.Visibility!=StudioVisible(expected==StudioSetupTools)||
               StudioLiveTools.Visibility!=StudioVisible(expected==StudioLiveTools)||
               StudioPageHeader.Visibility!=StudioVisible(expected==null)||
               StudioReview.Visibility!=StudioVisible(expected==StudioSetupTools))
                throw new InvalidOperationException("Studio toolbar does not match the active page.");
        }
        // Exercise the real WPF controls across all six palettes.
        // Check both the normal list surface and the selected row surface.
        monitoring=false;WorkflowMonitor.Visibility=Visibility.Collapsed;Config.Visibility=Visibility.Visible;Config.SelectedItem=StudioHomePage;RefreshWorkflow();
        SetStudioRightHidden(false);
        CheckToolbar(StudioSetupTools);
        if(StudioOverview.Visibility!=Visibility.Visible||StudioInspector.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Source tools exposed before selection.");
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
                if(studioInspected is not {} selectedLayer||StudioInspector.Visibility!=Visibility.Visible||
                   StudioOverview.Visibility!=Visibility.Collapsed||StudioOrderTools.Visibility!=Visibility.Visible||
                   StudioRadiusField.Visibility!=StudioVisible(selectedLayer.Source==LayoutSource.Camera))
                    throw new InvalidOperationException("Incorrect properties for selected source.");
                Check(StudioRoot,1000,580);
                StudioInspectorSection.SelectedIndex=1;
                if(StudioTransformFields.Visibility!=Visibility.Collapsed||StudioCropFields.Visibility!=Visibility.Visible)
                    throw new InvalidOperationException("Crop section visibility mismatch.");
                StudioInspectorSection.SelectedIndex=0;
                ClearStudioSelection(this,new RoutedEventArgs());
                if(StudioOverview.Visibility!=Visibility.Visible||StudioOrderTools.Visibility!=Visibility.Collapsed)
                    throw new InvalidOperationException("Source tools still visible after deselection.");
            }
        }
        ApplyTheme(StudioPalette.DefaultId);
        // Lock state is local to this window. Do not modify saved scenes in the installer test.
        var firstLayer=(LayoutLayer)StudioSourceLeaves().First().Tag;
        StudioSelectLayer(firstLayer);
        StudioChangeLayer(firstLayer,"lock");
        Check(StudioRoot,1280,680);
        if(StudioUnlock.Visibility!=Visibility.Visible||StudioProperties.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Locked source exposes editing tools.");
        StudioShellCommand(StudioUnlock,new RoutedEventArgs());
        Check(StudioRoot,1280,680);
        if(StudioLayerLocked(firstLayer)||StudioProperties.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Source did not unlock.");
        StudioSelectLayer(null);
        var editorWidth=StudioRightWidth.Width;var liveWidth=StudioLiveRightWidth.Width;
        SetStudioRightHidden(true);
        Check(StudioRoot,1000,580);
        if(StudioRightWidth.ActualWidth>0||StudioRightGap.ActualWidth>0||StudioRightSplitter.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Hidden inspector still reserves space.");
        SetStudioRightHidden(false);
        if(StudioRightWidth.Width!=editorWidth||StudioLiveRightWidth.Width!=liveWidth)
            throw new InvalidOperationException("Panel widths lost when restoring right panel.");
        // Exercise header shortcuts, nested Settings, and the actual preflight gate.
        StudioShellCommand(StudioDestinations,new RoutedEventArgs());
        CheckToolbar(null);
        if(Config.SelectedIndex!=2||StudioPageHeader.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Destination command did not open the Studio page host.");
        Check(StudioRoot,1280,680);
        OpenStudioSettings();OpenStudioCard(10);OpenStudioSettings();OpenStudioSettings();
        WorkflowBackClick(this,new RoutedEventArgs());
        if(Config.SelectedIndex!=2||workflowParents.Count!=0)
            throw new InvalidOperationException("Settings added a duplicate Back entry.");
        OpenStudioLog();WorkflowBackClick(this,new RoutedEventArgs());
        if(monitoring||Config.SelectedIndex!=2)
            throw new InvalidOperationException("Idle log lost the previous setup page.");
        ReturnStudio();
        StudioShellCommand(StudioReview,new RoutedEventArgs());CheckToolbar(null);
        if(Config.SelectedIndex!=4||StartButton.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Review stream did not reach preflight.");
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
            CheckToolbar(StudioSetupTools);
            Check(StudioHomeWorkspace,size.Width,size.Height);Check(StudioRoot,size.Width,size.Height);
            monitoring=true;Config.Visibility=Visibility.Collapsed;WorkflowMonitor.Visibility=Visibility.Visible;WorkflowMonitor.SelectedIndex=0;RefreshWorkflow();
            CheckToolbar(StudioLiveTools);
            Check(StudioLiveWorkspace,size.Width,size.Height);Check(StudioRoot,size.Width,size.Height);
            ShowStudioChat(true);
            if(StudioChatDock.Visibility!=Visibility.Visible||LiveDestinationCard.Visibility!=Visibility.Collapsed)
                throw new InvalidOperationException("Live right panel did not switch to chat.");
            Check(StudioRoot,size.Width,size.Height);
            ShowStudioChat(false);
            OpenMonitorPage(StudioHealth,new RoutedEventArgs());CheckToolbar(null);
            WorkflowBackClick(this,new RoutedEventArgs());CheckToolbar(StudioLiveTools);
            WebcamOrientationPanel.Visibility=Visibility.Visible;AppPrivacyPanel.Visibility=Visibility.Visible;
            Check(StudioLiveWorkspace,size.Width,size.Height);Check(StudioRoot,size.Width,size.Height);
            WebcamOrientationPanel.Visibility=Visibility.Collapsed;AppPrivacyPanel.Visibility=Visibility.Collapsed;
        }
    }
    private void StudioOpenMixer(object sender,RoutedEventArgs e)
    {
        if(!monitoring||!mixerState.Installed||!mixerState.ShowInLiveControls)return;
        NavigateLiveDetail(AudioMixerExtensionPage);
    }
}

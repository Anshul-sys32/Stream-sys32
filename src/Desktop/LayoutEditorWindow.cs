using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Canvas=System.Windows.Controls.Canvas;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed class LayoutEditorWindow : Window
{
    private readonly List<LayoutLayer>[] scenes;
    private readonly Canvas canvas=new(){ClipToBounds=true,Background=Brushes.Black};
    private readonly ListBox sources=new(){MinHeight=0};
    private readonly ComboBox orientation=new();
    private readonly TextBlock sizeLabel=new(),message=new(),selectionLabel=new();
    private readonly TextBox[] values=Enumerable.Range(0,8).Select(_=>new TextBox{MinWidth=68,Margin=new Thickness(0,3,8,6)}).ToArray();
    private readonly TextBox cameraRoundness=new(){MinWidth=68,Margin=new Thickness(0,3,8,6)};
    private readonly StackPanel cameraShapePanel=new();
    private readonly CheckBox visible=new(){Content="Show layer in composed scene"};
    private readonly Dictionary<string,BitmapSource> media=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<BrowserSceneSource,BitmapSource> browserPreview=new();
    private CancellationTokenSource? browserPreviewStop;
    private readonly Brush accent,ink,muted,field;
    private readonly string ffmpeg;
    private readonly DisplayCapture? display;
    private readonly bool appPrivacy;
    private readonly bool staticScene;
    private readonly bool cameraEnabled;
    private BitmapSource? screenPreview;
    private int sceneIndex,selected;
    private bool updating,dirty,dragging,resizing,cleanPreview;
    private Point start;
    private LayoutLayer? original;
    private Border? activeBorder;
    private CancellationTokenSource? previewStop;
    public SceneLayouts? Result {get;private set;}
    private List<LayoutLayer> Layers=>scenes[sceneIndex];
    private int W=>sceneIndex==0?1920:1080;
    private int H=>sceneIndex==0?1080:1920;
    public LayoutEditorWindow(Window owner,SceneLayouts layouts,string ffmpeg,DisplayCapture? display,bool cameraEnabled,bool appPrivacy=false,bool staticScene=false,string? initialSource=null)
    {
        Owner=owner;Title=staticScene?"Stream-sys32 · Scene editor":"Stream-sys32 · Layout editor";Width=1160;Height=780;MinWidth=760;MinHeight=520;MaxWidth=SystemParameters.WorkArea.Width;MaxHeight=SystemParameters.WorkArea.Height;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        MainWindow.ApplySecondaryTheme(this,owner);
        ink=(Brush)owner.FindResource("InkBrush");
        accent=(Brush)owner.FindResource("AccentBrush");muted=(Brush)owner.FindResource("MutedBrush");field=(Brush)owner.FindResource("FieldBrush");
        this.ffmpeg=ffmpeg;this.display=display;this.cameraEnabled=cameraEnabled;this.appPrivacy=appPrivacy;this.staticScene=staticScene;
        scenes=new[]{layouts.Horizontal.Layers.ToList(),layouts.Vertical.Layers.ToList()};
        if(staticScene)for(int i=0;i<2;i++)scenes[i]=scenes[i].Select(l=>l.Source is LayoutSource.Screen or LayoutSource.Camera?l with {Visible=false}:l).ToList();
        var root=new DockPanel{Margin=new Thickness(8)};
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        footer.Children.Add(Button("Cancel",()=>Close()));
        var saveButton=Button("Save both layouts",Save);
        saveButton.SetResourceReference(Control.BackgroundProperty,"PrimaryBrush");saveButton.SetResourceReference(Control.ForegroundProperty,"OnPrimaryBrush");
        saveButton.SetResourceReference(Control.BorderBrushProperty,"PrimaryBrush");footer.Children.Add(saveButton);
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var toolbar=new WrapPanel{Margin=new Thickness(0,0,0,4)};
        orientation.Items.Add("Horizontal · 16:9");orientation.Items.Add("Vertical · 9:16");orientation.Width=190;
        orientation.SelectionChanged+=(_,_)=>{if(updating)return;if(dirty&&!ApplyFields()){updating=true;orientation.SelectedIndex=sceneIndex;updating=false;return;}sceneIndex=Math.Max(0,orientation.SelectedIndex);selected=0;Refresh();};
        toolbar.Children.Add(orientation);
        if(!appPrivacy&&!staticScene)toolbar.Children.Add(Button("Capture screen sample",()=>_ = CaptureSample()));
        var clean=new CheckBox{Content="Hide guides",Foreground=ink,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,8,0)};
        clean.Checked+=(_,_)=>{if(ApplyFields()){cleanPreview=true;Refresh();}else clean.IsChecked=false;};clean.Unchecked+=(_,_)=>{if(!ApplyFields())return;cleanPreview=false;Refresh();};toolbar.Children.Add(clean);
        toolbar.Children.Add(Button("Reset this layout",()=>{if(MessageBox.Show(this,"Restore the default layers for this orientation?","Reset layout",MessageBoxButton.YesNo)==MessageBoxResult.Yes){scenes[sceneIndex]=SceneLayout.Default(sceneIndex==1).Layers.Select(l=>staticScene?l with {Visible=false}:l).ToList();selected=0;Refresh();}}));
        DockPanel.SetDock(toolbar,Dock.Top);root.Children.Add(toolbar);
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(190),MinWidth=145});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=220});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(270),MinWidth=215});
        var left=new DockPanel{Margin=new Thickness(4,0,4,0)};Grid.SetColumn(left,2);
        sizeLabel.Foreground=muted;sizeLabel.Margin=new Thickness(0,0,0,8);DockPanel.SetDock(sizeLabel,Dock.Top);left.Children.Add(sizeLabel);
        var note=Label("Drag a layer to move it. Drag its bottom-right handle to resize. Black canvas stays fixed below every layer. "+(staticScene?"Custom scene: images, GIFs, text and browser overlays; live capture sources are excluded.":appPrivacy?"Selected-app mode uses a safe source placeholder; desktop samples are disabled.":"Screen sample and GIF first-frame preview are local; camera is a placeholder."),muted);
        note.Margin=new Thickness(0,4,0,0);note.FontSize=11;DockPanel.SetDock(note,Dock.Bottom);left.Children.Add(note);
        var view=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both,Child=canvas,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        left.Children.Add(view);grid.Children.Add(left);
        // Fixed source dock: only the source list is allowed to scroll.
        var sourceDock=new DockPanel{Margin=new Thickness(3)};
        var sourceHeading=Label("Sources · bottom to top",ink,14);DockPanel.SetDock(sourceHeading,Dock.Top);sourceDock.Children.Add(sourceHeading);
        sources.Style=(Style)FindResource("StudioSceneList");
        ScrollViewer.SetVerticalScrollBarVisibility(sources,ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(sources,ScrollBarVisibility.Disabled);
        sources.SelectionChanged+=(_,_)=>{
            if(updating||sources.SelectedIndex<0)return;
            int next=sources.SelectedIndex;
            if(dirty&&!ApplyFields()){updating=true;sources.SelectedIndex=selected;updating=false;return;}
            selected=next;Refresh();
        };
        Button MenuButton(string title,IEnumerable<(string Text,Action Run)> items)
        {
            var menu=new ContextMenu();
            foreach(var item in items){var command=new MenuItem{Header=item.Text};command.Click+=(_,_)=>item.Run();menu.Items.Add(command);}
            var button=new Button{Content=title,ContextMenu=menu,MinHeight=30,Margin=new Thickness(1,2,1,2),Padding=new Thickness(5,3,5,3)};
            button.Click+=(_,_)=>{menu.PlacementTarget=button;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;};
            return button;
        }
        var addItems=new List<(string Text,Action Run)>{("Image / GIF",AddMedia),("Text",AddText),("Valorant stats",AddValorantStats),("Dynamic image",AddBoundImage)};
        if(owner is MainWindow {BrowserSourceInstalled:true}){addItems.Add(("CEF browser source",AddBrowserSource));if(owner is MainWindow {ValorantWidget:not null})addItems.Add(("Tracker.gg overlay",AddTrackerOverlay));}
        var dockActions=new StackPanel();
        dockActions.Children.Add(MenuButton("+ Add source",addItems));
        dockActions.Children.Add(MenuButton("Source actions",new (string,Action)[]{("Edit browser source",EditBrowserSource),("Preview browser",()=>_ = PreviewBrowser()),("Edit text",EditText),("Edit image binding",EditBoundImage),("Remove source",Remove)}));
        var order=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        var up=Button("Move up",()=>Reorder(1));var down=Button("Move down",()=>Reorder(-1));
        up.ClearValue(StudioIcon.DataProperty);down.ClearValue(StudioIcon.DataProperty);up.Padding=down.Padding=new Thickness(2,4,2,4);up.FontSize=down.FontSize=11;
        order.Children.Add(up);order.Children.Add(down);dockActions.Children.Add(order);
        DockPanel.SetDock(dockActions,Dock.Bottom);sourceDock.Children.Add(dockActions);sourceDock.Children.Add(sources);grid.Children.Add(sourceDock);
        foreach(int column in new[]{1,3}){
            var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Background=field,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
            Grid.SetColumn(splitter,column);grid.Children.Add(splitter);
        }
        var inspector=new DockPanel{Margin=new Thickness(4)};Grid.SetColumn(inspector,4);
        var top=new StackPanel();
        top.Children.Add(Label("Source properties",ink,14));
        selectionLabel.FontSize=14;selectionLabel.FontWeight=FontWeights.SemiBold;selectionLabel.Margin=new Thickness(0,4,0,4);selectionLabel.MaxHeight=38;selectionLabel.TextTrimming=TextTrimming.CharacterEllipsis;top.Children.Add(selectionLabel);
        visible.Foreground=ink;visible.Checked+=(_,_)=>VisibilityChanged();visible.Unchecked+=(_,_)=>VisibilityChanged();top.Children.Add(visible);
        var section=new ComboBox{Margin=new Thickness(0,4,0,4)};section.Items.Add("Position and size");section.Items.Add("Crop");section.Items.Add("Camera shape");top.Children.Add(section);
        DockPanel.SetDock(top,Dock.Top);inspector.Children.Add(top);
        var footerFields=new StackPanel();
        footerFields.Children.Add(Button("Apply transform",()=>{if(ApplyFields())Refresh();}));
        message.Foreground=muted;message.TextWrapping=TextWrapping.Wrap;message.Margin=new Thickness(0,4,0,0);message.MaxHeight=46;message.TextTrimming=TextTrimming.CharacterEllipsis;message.SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=message});
        footerFields.Children.Add(message);DockPanel.SetDock(footerFields,Dock.Bottom);inspector.Children.Add(footerFields);
        var propHost=new Grid();
        Grid NewProps(){
            var p=new Grid();
            p.ColumnDefinitions.Add(new ColumnDefinition());p.ColumnDefinitions.Add(new ColumnDefinition());
            p.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});p.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});return p;
        }
        var transform=NewProps();var crop=NewProps();
        string[] labels={"X","Y","Width","Height","Crop left (%)","Crop top (%)","Crop right (%)","Crop bottom (%)"};
        for(int i=0;i<values.Length;i++){
            var p=new StackPanel();p.Children.Add(Label(labels[i],muted));values[i].Background=field;values[i].Foreground=ink;
            values[i].MinWidth=0;values[i].MinHeight=30;values[i].Padding=new Thickness(5,3,5,3);values[i].Margin=new Thickness(0,2,4,4);
            values[i].TextChanged+=(_,_)=>{if(!updating)dirty=true;};p.Children.Add(values[i]);Grid.SetRow(p,(i%4)/2);Grid.SetColumn(p,i%2);(i<4?transform:crop).Children.Add(p);
        }
        cameraShapePanel.Children.Add(Label("Camera corner rounding (0–50% of shorter side)",muted));cameraRoundness.Background=field;cameraRoundness.Foreground=ink;cameraRoundness.TextChanged+=(_,_)=>{if(!updating)dirty=true;};cameraShapePanel.Children.Add(cameraRoundness);cameraShapePanel.Children.Add(Label("0 = square corners; 50 = fully rounded. Use a square crop for a circular camera.",muted));
        // Keep the native camera-only visibility gate intact; the section
        // wrapper determines which inspector group is displayed.
        var shape=new StackPanel();shape.Children.Add(Label("Available for camera layers only.",muted));shape.Children.Add(cameraShapePanel);
        propHost.Children.Add(transform);propHost.Children.Add(crop);propHost.Children.Add(shape);
        section.SelectionChanged+=(_,_)=>{transform.Visibility=section.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;crop.Visibility=section.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;shape.Visibility=section.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;};
        section.SelectedIndex=0;inspector.Children.Add(propHost);grid.Children.Add(inspector);
        root.Children.Add(grid);Content=root;
        updating=true;orientation.SelectedIndex=0;updating=false;Refresh();
        Closed+=(_,_)=>{previewStop?.Cancel();browserPreviewStop?.Cancel();};
        if(initialSource!=null)Loaded+=(_,_)=>Dispatcher.BeginInvoke(new Action(()=>{switch(initialSource){case "media":AddMedia();break;case "text":AddText();break;case "dynamic":AddBoundImage();break;case "stats":AddValorantStats();break;case "browser":AddBrowserSource();break;case "tracker":AddTrackerOverlay();break;}}));
    }
    private TextBlock Label(string text,Brush color,double size=13)=>new(){Text=text,Foreground=color,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,3)};
    private Button Button(string text,Action action)
    {
        var b=new Button{Content=text,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,3,6,3),Background=field,Foreground=ink};
        StudioIcon.Apply(b,text switch{"Cancel"=>StudioIcon.Close,"Save both layouts"=>StudioIcon.Save,"Capture screen sample"=>StudioIcon.Monitor,"Reset this layout"=>StudioIcon.Refresh,"Add image / GIF"=>StudioIcon.Image,"Remove"=>StudioIcon.Trash,"Move up"=>StudioIcon.Up,"Move down"=>StudioIcon.Down,_=>StudioIcon.Crop});
        b.Click+=(_,_)=>action();return b;
    }
    private static int Even(int value)=>value&~1;
    private void Refresh()
    {
        updating=true;
        try
        {
            selected=Math.Clamp(selected,0,Layers.Count-1);
            sizeLabel.Text=$"Fixed canvas · {W} × {H} px · "+(sceneIndex==0?"16:9":"9:16");
            canvas.Width=W;canvas.Height=H;
            sources.ItemsSource=Layers.Select((l,i)=>(l.Visible?"":"[Hidden] ")+l.Name+(i==0?" · bottom":"")).ToArray();sources.SelectedIndex=selected;
            RenderCanvas();LoadFields();
        }
        finally{updating=false;dirty=false;}
    }
    private void LoadFields()
    {
        bool was=updating;updating=true;
        var layer=Layers[selected];selectionLabel.Text=layer.Name;
        visible.IsEnabled=!staticScene||layer.Source is LayoutSource.Image or LayoutSource.Gif or LayoutSource.Text or LayoutSource.DynamicImage or LayoutSource.Browser;
        visible.IsChecked=layer.Visible;
        cameraShapePanel.Visibility=layer.Source==LayoutSource.Camera&&!staticScene?Visibility.Visible:Visibility.Collapsed;
        cameraRoundness.Text=layer.CameraRoundness.ToString(CultureInfo.InvariantCulture);
        int[] v={layer.X,layer.Y,layer.Width,layer.Height,layer.Crop.Left,layer.Crop.Top,layer.Crop.Right,layer.Crop.Bottom};
        for(int i=0;i<v.Length;i++)values[i].Text=v[i].ToString(CultureInfo.InvariantCulture);
        updating=was;dirty=false;
    }
    private bool ApplyFields()
    {
        if(!dirty)return true;
        var n=new int[8];
        for(int i=0;i<n.Length;i++)if(!int.TryParse(values[i].Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out n[i])){message.Text="Enter whole numbers in each transform field.";return false;}
        int rounding=0;if(Layers[selected].Source==LayoutSource.Camera&&!int.TryParse(cameraRoundness.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out rounding)){message.Text="Enter camera rounding from 0 to 50.";return false;}
        var l=Layers[selected] with {CameraRoundness=rounding,X=n[0],Y=n[1],Width=n[2],Height=n[3],Crop=new(n[4],n[5],n[6],n[7])};
        try{l.Validate(W,H);Layers[selected]=l;dirty=false;message.Text="Transform applied.";return true;}
        catch(ArgumentException ex){message.Text=ex.Message;return false;}
    }
    private void VisibilityChanged()
    {
        if(updating||staticScene&&(Layers[selected].Source is LayoutSource.Screen or LayoutSource.Camera))return;
        if(!ApplyFields()){updating=true;visible.IsChecked=Layers[selected].Visible;updating=false;return;}
        if(Layers[selected].Source==LayoutSource.Gif&&visible.IsChecked==true&&Layers.Count(x=>x.Source==LayoutSource.Gif&&x.Visible)>=2&&!Layers[selected].Visible)
        {message.Text="At most two visible GIFs per orientation.";Refresh();return;}
        Layers[selected]=Layers[selected] with {Visible=visible.IsChecked==true};Refresh();
    }
    private void AddMedia()
    {
        if(!ApplyFields())return;
        if(Layers.Count>=10){message.Text="Maximum eight media layers per orientation.";return;}
        var picker=new OpenFileDialog{Title="Add local media layer",Filter="Images and GIFs|*.png;*.jpg;*.jpeg;*.gif"};
        if(picker.ShowDialog(this)!=true)return;
        var kind=Path.GetExtension(picker.FileName).Equals(".gif",StringComparison.OrdinalIgnoreCase)?LayoutSource.Gif:LayoutSource.Image;
        try
        {
            if(staticScene&&kind==LayoutSource.Gif)using(NativeSceneMedia.DecodeGif(picker.FileName)){}
            var image=LayoutMedia.Preview(picker.FileName,kind);media[picker.FileName]=image;
            int w=Even(Math.Min(W/2,480)),h=Even(Math.Clamp((int)(w*image.PixelHeight/(double)image.PixelWidth),32,H/2));
            string name=Path.GetFileName(picker.FileName);if(name.Length>100)name=name[..100];
            bool show=kind!=LayoutSource.Gif||Layers.Count(x=>x.Source==LayoutSource.Gif&&x.Visible)<2;
            Layers.Add(new(kind,name,(W-w)/2,(H-h)/2,w,h,new(),picker.FileName,show));selected=Layers.Count-1;message.Text=show?"Media added.":"Media added hidden; only two GIFs may be visible.";Refresh();
        }
        catch(Exception ex){message.Text=ex is ArgumentException?ex.Message:"Could not decode this local media file.";}
    }
    private void AddBrowserSource()
    {
        if(!ApplyFields()||Layers.Count>=10)return;
        var source=BrowserDialog(null);if(source==null)return;
        int width=Even(Math.Clamp(source.ViewportWidth,32,W)),height=Even(Math.Clamp((int)Math.Round(width*source.ViewportHeight/(double)source.ViewportWidth),32,H));
        Layers.Add(new(LayoutSource.Browser,"Browser source",0,0,width,height,new(),Browser:source));selected=Layers.Count-1;message.Text="Browser source added. Select Preview browser for an explicit local snapshot.";Refresh();
    }
    private void AddTrackerOverlay()
    {
        if(Owner is not MainWindow {BrowserSourceInstalled:true,ValorantWidget: {} widget}||!ApplyFields()||Layers.Count>=10)return;
        var source=BrowserDialog(null,widget);if(source==null)return;
        int width=Even(Math.Clamp(source.ViewportWidth,32,W)),height=Even(Math.Clamp((int)Math.Round(width*source.ViewportHeight/(double)source.ViewportWidth),32,H));
        Layers.Add(new(LayoutSource.Browser,"Tracker.gg overlay",0,0,width,height,new(),Browser:source));selected=Layers.Count-1;
        message.Text="Official widget added. Use Preview browser to check the layout before streaming.";Refresh();
    }
    private void EditBrowserSource()
    {
        if(!ApplyFields()||Layers[selected].Browser is not {} existing){message.Text="Select a browser source first.";return;}
        var source=BrowserDialog(existing);if(source!=null){Layers[selected]=Layers[selected] with {Browser=source};browserPreview.Remove(existing);Refresh();}
    }
    private BrowserSceneSource? BrowserDialog(BrowserSceneSource? initial,TrackerWidgetConfiguration? widget=null)
    {
        bool tracker=widget!=null;
        var dialog=new Window{Owner=this,Title=tracker?"Tracker.gg overlay":"Browser source",Width=530,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        MainWindow.ApplySecondaryTheme(dialog,this);
        var panel=new StackPanel{Margin=new Thickness(16)};
        TextBox Field(string label,string value,int limit){panel.Children.Add(Label(label,ink));var input=new TextBox{Text=value,MaxLength=limit};panel.Children.Add(input);return input;}
        if(tracker)
        {
            panel.Children.Add(Label("Create a Valorant widget for your own opted-in profile. Select the available rank, rating and match-result options, save, then paste the generated widget URL. Do not paste your account or profile page.",muted));
            panel.Children.Add(Button("Open Tracker.gg overlay editor",()=>{try{Process.Start(new ProcessStartInfo(widget!.EditorUrl){UseShellExecute=true});}catch{message.Text="Could not open overlay editor.";}}));
        }
        var url=Field(tracker?"Official widget URL":"Overlay URL (HTTPS, or explicitly trusted localhost HTTP)",initial?.Url??"",2048);
        var width=Field("Browser viewport width", (initial?.ViewportWidth??widget?.ViewportWidth??800).ToString(CultureInfo.InvariantCulture),4);
        var height=Field("Browser viewport height", (initial?.ViewportHeight??widget?.ViewportHeight??450).ToString(CultureInfo.InvariantCulture),4);
        var fps=Field("Refresh rate (1–5 FPS)",(initial?.RefreshFps??widget?.RefreshFps??5).ToString(CultureInfo.InvariantCulture),1);
        var hint=Label("Use only trusted overlay URLs. The URL is saved locally, may contain a private token, and will be loaded only on explicit preview or a confirmed native stream. Browser audio and logins are not supported.",muted);
        panel.Children.Add(hint);BrowserSceneSource? result=null;
        panel.Children.Add(Button("Save browser source",()=>{try
        {
            int N(TextBox field)=>int.Parse(field.Text,NumberStyles.None,CultureInfo.InvariantCulture);
            var candidate=new BrowserSceneSource(url.Text.Trim(),N(width),N(height),N(fps));candidate.Validate();if(tracker&&!TrackerOverlayUrl.IsAllowed(candidate.Url))throw new ArgumentException();result=candidate;dialog.DialogResult=true;
        }catch{hint.Text=tracker?"Use an HTTPS Tracker.gg widget URL (not a profile or login page), valid viewport and 1–5 FPS. Other trusted widgets can use Add browser source.":"Invalid URL, viewport or refresh rate. Maximum viewport area: 1920 × 1080; 1–5 FPS.";} }));
        dialog.Content=panel;return dialog.ShowDialog()==true?result:null;
    }
    private async Task PreviewBrowser()
    {
        if(Owner is not MainWindow {BrowserSourceInstalled:true}){message.Text="Install Browser Source first.";return;}
        if(browserPreviewStop!=null||!ApplyFields()||Layers[selected].Browser is not {} source){message.Text="Select a browser source; only one preview may run at a time.";return;}
        if(MessageBox.Show(this,"Load this trusted overlay URL in an isolated, muted browser session (selected CEF resource policy) for a local snapshot?","Preview browser",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(65));browserPreviewStop=stop;
        message.Text="Loading browser preview…";
        string browserStatus="";
        try
        {
            await using var frames=new BrowserSceneFrames(new[]{source},value=>Interlocked.Exchange(ref browserStatus,value),(Owner as MainWindow)?.BrowserRendererMode??"Compatibility");
            while(!stop.IsCancellationRequested)
            {
                if(frames.Read(source) is {} frame){if(IsLoaded){browserPreview[source]=frame.Bitmap;message.Text="Browser snapshot captured. Preview again to refresh.";Refresh();}return;}
                await Task.Delay(200,stop.Token);
            }
        }
        catch(OperationCanceledException){}
        catch{}
        finally{browserPreviewStop=null;}
        if(IsLoaded){string diagnostic=Volatile.Read(ref browserStatus);message.Text=string.IsNullOrEmpty(diagnostic)?"Browser preview unavailable. Check browser runtime, URL and connection.":diagnostic;}
    }
    private void AddBoundImage()
    {
        if(!ApplyFields()||Layers.Count>=10)return;
        var binding=ImageBindingDialog(null);if(binding==null)return;
        Layers.Add(new(LayoutSource.DynamicImage,"Dynamic image",32,32,256,256,new(),ImageBinding:binding));selected=Layers.Count-1;Refresh();
    }
    private void EditBoundImage()
    {
        if(!ApplyFields()||Layers[selected].ImageBinding is not {} existing){message.Text="Select a dynamic image layer first.";return;}
        var binding=ImageBindingDialog(existing);if(binding!=null){Layers[selected]=Layers[selected] with {ImageBinding=binding};Refresh();}
    }
    private SceneImageBinding? ImageBindingDialog(SceneImageBinding? initial)
    {
        var dialog=new Window{Owner=this,Title="Dynamic image binding",Width=580,Height=570,WindowStartupLocation=WindowStartupLocation.CenterOwner};MainWindow.ApplySecondaryTheme(dialog,this);
        var panel=new StackPanel{Margin=new Thickness(16)};panel.Children.Add(Label("Binding key (e.g. valorant.rank_icon)",ink));
        var key=new TextBox{Text=initial?.Key??"valorant.rank_icon",MaxLength=64};panel.Children.Add(key);
        var assets=initial==null?new Dictionary<string,string>(StringComparer.Ordinal):new Dictionary<string,string>(initial.Assets,StringComparer.Ordinal);
        var list=new ListBox{Height=160,Style=(Style)FindResource("StudioSceneList")};panel.Children.Add(list);
        var fallback=new ComboBox();panel.Children.Add(Label("Fallback asset (empty = transparent)",ink));panel.Children.Add(fallback);
        void RefreshMap(string? preferred){list.ItemsSource=assets.Keys.OrderBy(x=>x).ToArray();fallback.ItemsSource=new[]{""}.Concat(assets.Keys.OrderBy(x=>x)).ToArray();fallback.SelectedItem=preferred!=null&&assets.ContainsKey(preferred)?preferred:"";}
        RefreshMap(initial?.Fallback);
        var id=new TextBox{MaxLength=64};panel.Children.Add(Label("Asset ID (e.g. diamond_2)",ink));panel.Children.Add(id);
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is string selectedId)id.Text=selectedId;};
        var hint=Label("Choose local PNG/JPEG images up to 512 × 512. Providers only send asset IDs.",muted);
        var row=new WrapPanel();panel.Children.Add(row);
        row.Children.Add(Button("Choose / replace image",()=>{try{
            if(!SceneImageBinding.ValidId(id.Text)||assets.Count>=32&&!assets.ContainsKey(id.Text))throw new ArgumentException();
            var picker=new OpenFileDialog{Filter="PNG or JPEG|*.png;*.jpg;*.jpeg"};if(picker.ShowDialog(dialog)!=true)return;
            BoundImageMedia.Load(picker.FileName);assets[id.Text]=picker.FileName;RefreshMap(fallback.SelectedItem as string);hint.Text="Asset mapped.";
        }catch{hint.Text="Invalid image or ID; maximum 32 assets.";}}));
        row.Children.Add(Button("Remove selected",()=>{if(list.SelectedItem is string selectedId){assets.Remove(selectedId);RefreshMap(fallback.SelectedItem as string);}}));
        row.Children.Add(Button("Import asset map",()=>{try{var picker=new OpenFileDialog{Filter="Image asset map (*.json)|*.json"};if(picker.ShowDialog(dialog)!=true)return;var imported=BoundImageMedia.ImportMap(picker.FileName);key.Text=imported.Key;assets=new Dictionary<string,string>(imported.Assets,StringComparer.Ordinal);RefreshMap(imported.Fallback);hint.Text="Map imported; review before saving.";}catch{hint.Text="Asset map rejected.";}}));
        panel.Children.Add(hint);SceneImageBinding? result=null;
        panel.Children.Add(Button("Save binding",()=>{try{var selected=fallback.SelectedItem as string;var candidate=new SceneImageBinding(key.Text,new Dictionary<string,string>(assets,StringComparer.Ordinal),string.IsNullOrEmpty(selected)?null:selected);candidate.Validate();result=candidate;dialog.DialogResult=true;}catch(ArgumentException ex){hint.Text=ex.Message;}}));
        dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};return dialog.ShowDialog()==true?result:null;
    }
    private void AddText()
    {
        if(!ApplyFields()||Layers.Count>=10)return;
        var style=TextDialog(new SceneText("Text"));if(style==null)return;
        Layers.Add(new(LayoutSource.Text,"Text",32,32,Math.Min(W-32,640),160,new(),Text:style));selected=Layers.Count-1;Refresh();
    }
    private void AddValorantStats()
    {
        if(!ApplyFields()||Layers.Count>=10)return;
        var style=TextDialog(new SceneText("{{valorant.rank}} · {{valorant.rr}} RR\nW {{valorant.wins}} / L {{valorant.losses}} · {{valorant.winrate}}\nK/D/A {{valorant.kda}}",36,"#FFFFFF",true,"left"));
        if(style==null)return;
        Layers.Add(new(LayoutSource.Text,"Valorant Tracker",32,32,Math.Min(W-32,880),220,new(),Text:style));selected=Layers.Count-1;Refresh();
    }
    private void EditText()
    {
        if(!ApplyFields()||Layers[selected].Text is not {} existing){message.Text="Select a text layer first.";return;}
        var style=TextDialog(existing);if(style!=null){Layers[selected]=Layers[selected] with {Text=style};Refresh();}
    }
    private SceneText? TextDialog(SceneText initial)
    {
        var dialog=new Window{Owner=this,Title="Text layer",Width=520,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};MainWindow.ApplySecondaryTheme(dialog,this);
        var panel=new StackPanel{Margin=new Thickness(16)};
        TextBox Field(string label,string text,int max,bool multi=false){panel.Children.Add(Label(label,ink));var b=new TextBox{Text=text,MaxLength=max,AcceptsReturn=multi,TextWrapping=TextWrapping.Wrap,MinHeight=multi?90:28};panel.Children.Add(b);return b;}
        var value=Field("Text / template (e.g. Wins: {{valorant.wins}})",initial.Template,512,true);
        var size=Field("Font size (12–200 px)",initial.FontSize.ToString(CultureInfo.InvariantCulture),3);
        var color=Field("Text color (#RRGGBB)",initial.Color,7);
        var bold=new CheckBox{Content="Bold",IsChecked=initial.Bold};panel.Children.Add(bold);
        var align=new ComboBox{ItemsSource=new[]{"left","center","right"},SelectedItem=initial.Alignment};panel.Children.Add(Label("Alignment",ink));panel.Children.Add(align);
        var hint=Label("Missing bindings show —. Native supports live values; FFmpeg text is baked at startup.",muted);panel.Children.Add(hint);
        SceneText? result=null;var save=Button("Save text",()=>{try{if(!int.TryParse(size.Text,out int n))throw new ArgumentException("Enter a font size.");var candidate=new SceneText(value.Text.Replace("\r\n","\n").Replace("\r","\n"),n,color.Text,bold.IsChecked==true,(string?)align.SelectedItem??"center");candidate.Validate();result=candidate;dialog.DialogResult=true;}catch(ArgumentException ex){hint.Text=ex.Message;}});panel.Children.Add(save);dialog.Content=panel;return dialog.ShowDialog()==true?result:null;
    }
    private void Remove()
    {
        if(!ApplyFields())return;
        if(Layers[selected].Source is LayoutSource.Screen or LayoutSource.Camera){message.Text="Hide the screen or camera using its visibility checkbox.";return;}
        Layers.RemoveAt(selected);selected=Math.Min(selected,Layers.Count-1);Refresh();
    }
    private void Reorder(int delta)
    {
        if(!ApplyFields())return;
        int to=selected+delta;if(to<0||to>=Layers.Count)return;
        (Layers[selected],Layers[to])=(Layers[to],Layers[selected]);selected=to;Refresh();
    }
    private BitmapSource? Thumbnail(LayoutLayer layer)
    {
        BitmapSource? source=null;
        if(layer.Source==LayoutSource.Screen)source=screenPreview;
        if(layer.Browser is {} browser&&browserPreview.TryGetValue(browser,out var preview))source=preview;
        if(layer.ImageBinding is {} binding){try{source=BoundImageMedia.Load(binding.Assets[binding.Fallback??binding.Assets.Keys.First()]);}catch{return null;}}
        if(layer.Source is LayoutSource.Image or LayoutSource.Gif&&layer.Path!=null)
        {
            if(!media.TryGetValue(layer.Path,out source))
            {try{source=LayoutMedia.Preview(layer.Path,layer.Source);media[layer.Path]=source;}catch{return null;}}
        }
        if(source==null)return null;
        try
        {
            var c=layer.Crop;int w=source.PixelWidth,h=source.PixelHeight;
            int x=(int)(w*c.Left/100.0),y=(int)(h*c.Top/100.0);
            int cw=Math.Clamp((int)(w*(100-c.Left-c.Right)/100.0),1,w-x),ch=Math.Clamp((int)(h*(100-c.Top-c.Bottom)/100.0),1,h-y);
            return new CroppedBitmap(source,new Int32Rect(x,y,cw,ch));
        }
        catch{return source;}
    }
    private void RenderCanvas()
    {
        canvas.Children.Clear();
        for(int i=0;i<Layers.Count;i++)
        {
            var l=Layers[i];int index=i;
            if(staticScene&&(l.Source is LayoutSource.Screen or LayoutSource.Camera))continue;
            if(cleanPreview&&(!l.Visible||l.Source==LayoutSource.Camera&&!cameraEnabled))continue;
            var content=new Grid{ClipToBounds=true,Background=l.Source==LayoutSource.Screen?new SolidColorBrush(Color.FromRgb(31,48,65)):l.Source==LayoutSource.Camera?new SolidColorBrush(Color.FromRgb(63,52,91)):Brushes.Transparent};
            if(l.Source==LayoutSource.Camera&&l.CameraRoundness>0){double radius=Math.Min(l.Width,l.Height)*l.CameraRoundness/100.0;content.Clip=new RectangleGeometry(new Rect(0,0,l.Width,l.Height),radius,radius);}
            var img=Thumbnail(l);
            if(img!=null&&l.Source==LayoutSource.Screen)content.Background=Brushes.Transparent;
            if(img!=null)content.Children.Add(new Image{Source=img,Stretch=Stretch.Uniform,IsHitTestVisible=false});
            if(l.Source==LayoutSource.Text&&l.Text!=null)content.Children.Add(new Image{Source=SceneTextRaster.Bitmap(l,new Dictionary<string,string>()),Stretch=Stretch.Fill,IsHitTestVisible=false});
            var tag=new TextBlock{Text=l.Name+(l.Visible?"":" · hidden")+(l.Source==LayoutSource.Camera&&!cameraEnabled?" · enable camera in Scenes":""),Foreground=Brushes.White,Background=new SolidColorBrush(Color.FromArgb(190,12,18,28)),FontSize=Math.Max(18,Math.Min(32,l.Height/5)),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false};
            if(!cleanPreview)content.Children.Add(tag);
            var handle=new Border{Width=32,Height=32,Background=accent,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Cursor=Cursors.SizeNWSE};
            if(!cleanPreview)content.Children.Add(handle);
            var box=new Border{Tag=index,Width=l.Width,Height=l.Height,BorderBrush=i==selected?accent:Brushes.Gray,BorderThickness=new Thickness(cleanPreview?0:i==selected?4:2),Child=content,Opacity=l.Visible?1:0.35,Cursor=Cursors.SizeAll};
            Canvas.SetLeft(box,l.X);Canvas.SetTop(box,l.Y);canvas.Children.Add(box);
            box.MouseLeftButtonDown+=(_,e)=>{
                if(cleanPreview||!ApplyFields())return;
                selected=index;updating=true;sources.SelectedIndex=index;updating=false;LoadFields();
                for(int j=0;j<canvas.Children.Count;j++)if(canvas.Children[j] is Border b){bool chosen=b.Tag is int layerIndex&&layerIndex==selected;b.BorderBrush=chosen?accent:Brushes.Gray;b.BorderThickness=new Thickness(chosen?4:2);}
                start=e.GetPosition(canvas);original=Layers[index];resizing=handle.IsMouseOver;dragging=true;activeBorder=box;box.CaptureMouse();e.Handled=true;
            };
            box.MouseMove+=(_,e)=>{
                if(!dragging||activeBorder!=box||original==null)return;
                var p=e.GetPosition(canvas);int dx=(int)Math.Round(p.X-start.X),dy=(int)Math.Round(p.Y-start.Y);
                var o=original;
                var next=resizing?o with{Width=Even(Math.Clamp(o.Width+dx,32,W-o.X)),Height=Even(Math.Clamp(o.Height+dy,32,H-o.Y))}:
                    o with{X=Math.Clamp(o.X+dx,0,W-o.Width),Y=Math.Clamp(o.Y+dy,0,H-o.Height)};
                Layers[index]=next;if(next.Source==LayoutSource.Camera&&next.CameraRoundness>0){double radius=Math.Min(next.Width,next.Height)*next.CameraRoundness/100.0;content.Clip=new RectangleGeometry(new Rect(0,0,next.Width,next.Height),radius,radius);}box.Width=next.Width;box.Height=next.Height;Canvas.SetLeft(box,next.X);Canvas.SetTop(box,next.Y);LoadFields();
            };
            box.MouseLeftButtonUp+=(_,e)=>{if(activeBorder!=box)return;dragging=false;activeBorder=null;box.ReleaseMouseCapture();Refresh();e.Handled=true;};
            box.LostMouseCapture+=(_,_)=>{if(activeBorder==box){dragging=false;activeBorder=null;LoadFields();}};
        }
    }
    private async Task CaptureSample()
    {
        if(appPrivacy||previewStop!=null)return;
        if(!ApplyFields())return;
        if(MessageBox.Show(this,"Capture one local screenshot from the selected display? It will be used only in this editor and not sent anywhere. Close private content first.","Screen sample",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10));previewStop=stop;
        string path=Path.Combine(Path.GetTempPath(),"ss32-sample-"+Guid.NewGuid().ToString("N")+".png");
        try
        {
            message.Text="Capturing local screen sample…";
            // Minimize the editor so it does not obscure the selected source.
            WindowState=WindowState.Minimized;
            await Task.Delay(350,stop.Token);
            var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error","-f","gdigrab","-framerate","1"};
            if(display!=null)args.AddRange(display.Arguments());
            args.AddRange(new[]{"-i","desktop","-frames:v","1","-vf","scale=960:960:force_original_aspect_ratio=decrease","-f","image2","-y",path});
            foreach(var arg in args)info.ArgumentList.Add(arg);
            using var process=Process.Start(info)??throw new IOException();
            using var cancel=stop.Token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch{}});
            var error=process.StandardError.ReadToEndAsync(stop.Token);
            await process.WaitForExitAsync(stop.Token);await error;
            if(process.ExitCode!=0)throw new IOException();
            if(stop.IsCancellationRequested)return;
            screenPreview=LayoutMedia.Preview(path,LayoutSource.Image);
            message.Text="Local screen sample captured. Refresh it when content changes.";
            if(IsLoaded)Refresh();
        }
        catch{if(IsLoaded)message.Text="Screen sample unavailable. Check capture engine and display.";}
        finally{previewStop=null;try{File.Delete(path);}catch{}if(IsLoaded){WindowState=WindowState.Normal;Activate();}}
    }
    private void Save()
    {
        if(!ApplyFields())return;
        try
        {
            var result=new SceneLayouts(new(false,scenes[0].ToArray()),new(true,scenes[1].ToArray()));result.Validate();
            if(staticScene)CustomSceneLibrary.ValidateLayouts(result);
            Result=result;DialogResult=true;
        }
        catch(ArgumentException ex){message.Text=ex.Message;}
    }
}

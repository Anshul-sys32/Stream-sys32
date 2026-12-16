using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using StreamSys32.Studio;
using Canvas=System.Windows.Controls.Canvas;

namespace StreamSys32.Desktop;

// Interactive main stage: select, drag, resize (bottom-right handle), snap and nudge layers directly on the
// layout canvas. Every committed change goes through StudioChangeLayer("rect"), so it uses the same
// validation, persistence and lock checks as the inspector fields. Nothing here touches an active encoder.
public partial class MainWindow
{
    private const double StudioSnapDistance=14,StudioHandleSize=48;
    private enum StageDrag{None,Move,Resize}
    private StageDrag stageDrag;
    private LayoutLayer? stageLayer;
    private Border? stageShape;
    private Rectangle? stageHandle;
    private Point stageStart;
    private Rect stageOrigin,stageCurrent;
    private SceneLayout? studioStageLayout;
    private List<double> stageXTargets=new(),stageYTargets=new();
    private (int X,int Y,int Width,int Height)? studioPendingRect;
    private (LayoutSource Source,string Name)? studioSelected;
    private bool studioRendering;

    private static Color StudioEdgeColor(LayoutSource source)=>source switch{LayoutSource.Camera=>Color.FromRgb(16,185,129),LayoutSource.Browser=>Color.FromRgb(56,189,248),_=>Color.FromRgb(100,116,139)};
    private static int StudioEven(int value)=>value&~1;
    private IEnumerable<TreeViewItem> StudioSourceLeaves()=>StudioSourceTree.Items.OfType<TreeViewItem>().SelectMany(group=>group.Items.OfType<TreeViewItem>());

    // Selecting from the stage selects the same row in the source tree; the tree's handler loads the inspector.
    private void StudioSelectLayer(LayoutLayer? layer)
    {
        if(layer==null){foreach(var leaf in StudioSourceLeaves())leaf.IsSelected=false;return;}
        var target=StudioSourceLeaves().FirstOrDefault(leaf=>ReferenceEquals(leaf.Tag,layer));
        if(target!=null)target.IsSelected=true;
    }
    // Rendering rebuilds the tree, so reselect the previously chosen source by identity (type + name).
    private void StudioRestoreSelection()
    {
        if(studioSelected is {} key){
            var leaf=StudioSourceLeaves().FirstOrDefault(item=>item.Tag is LayoutLayer layer&&layer.Source==key.Source&&layer.Name==key.Name);
            if(leaf!=null){leaf.IsSelected=true;return;}
            studioSelected=null;
        }
        StudioHighlightSelection();
    }
    private void StudioHighlightSelection()
    {
        if(StudioLayoutCanvas==null)return;
        if(stageHandle!=null){StudioLayoutCanvas.Children.Remove(stageHandle);stageHandle=null;}
        var accent=(Brush)FindResource("AccentBrush");
        foreach(var shape in StudioLayoutCanvas.Children.OfType<Border>().ToArray())
        {
            if(shape.Tag is not LayoutLayer layer)continue;
            bool chosen=ReferenceEquals(layer,studioInspected);
            shape.BorderBrush=chosen?accent:new SolidColorBrush(StudioEdgeColor(layer.Source));
            shape.BorderThickness=new Thickness(chosen?8:4);
            if(chosen&&!StudioLayerLocked(layer)){
                stageHandle=new Rectangle{Width=StudioHandleSize,Height=StudioHandleSize,RadiusX=10,RadiusY=10,Fill=accent,Opacity=.92,Cursor=Cursors.SizeNWSE,Tag="stage-handle",ToolTip="Drag to resize · Shift keeps proportions · Ctrl disables snapping"};
                Canvas.SetLeft(stageHandle,layer.X+layer.Width-StudioHandleSize);Canvas.SetTop(stageHandle,layer.Y+layer.Height-StudioHandleSize);
                StudioLayoutCanvas.Children.Add(stageHandle);
            }
        }
    }
    private static (LayoutLayer? Layer,bool Handle) StudioStageHit(DependencyObject? source)
    {
        while(source!=null)
        {
            if(source is FrameworkElement element){
                if(element.Tag is string tag&&tag=="stage-handle")return (null,true);
                if(element.Tag is LayoutLayer layer)return (layer,false);
            }
            source=source is Visual||source is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(source):LogicalTreeHelper.GetParent(source);
        }
        return (null,false);
    }
    private void StudioStageDown(object sender,MouseButtonEventArgs e)
    {
        StudioLayoutCanvas.Focus();
        if(studioStageLayout==null)return;
        var hit=StudioStageHit(e.OriginalSource as DependencyObject);
        var layer=hit.Handle?studioInspected:hit.Layer;
        if(layer==null){StudioSelectLayer(null);return;}
        if(!hit.Handle)StudioSelectLayer(layer);
        if(!SceneEditIdle){StudioEditStatus.Text="Layout editing is unavailable while a session is active.";return;}
        if(StudioLayerLocked(layer)){StudioEditStatus.Text="Source locked in Studio dock.";return;}
        stageLayer=layer;stageOrigin=stageCurrent=new Rect(layer.X,layer.Y,layer.Width,layer.Height);
        stageStart=e.GetPosition(StudioLayoutCanvas);
        stageShape=StudioLayoutCanvas.Children.OfType<Border>().FirstOrDefault(border=>ReferenceEquals(border.Tag,layer));
        if(stageShape==null){stageLayer=null;return;}
        var layout=studioStageLayout;
        stageXTargets=new List<double>{0,layout.Width/2d,layout.Width};stageYTargets=new List<double>{0,layout.Height/2d,layout.Height};
        foreach(var other in layout.Layers.Where(o=>o.Visible&&!ReferenceEquals(o,layer))){
            stageXTargets.AddRange(new[]{(double)other.X,other.X+other.Width/2d,other.X+other.Width});
            stageYTargets.AddRange(new[]{(double)other.Y,other.Y+other.Height/2d,other.Y+other.Height});
        }
        stageDrag=hit.Handle?StageDrag.Resize:StageDrag.Move;
        StudioLayoutCanvas.CaptureMouse();e.Handled=true;
    }
    private static double StudioSnap(double start,double[] edges,IReadOnlyList<double> targets,out double? guide)
    {
        guide=null;double best=StudioSnapDistance+1,shift=0;
        foreach(var edge in edges)foreach(var target in targets){
            double delta=target-(start+edge);
            if(Math.Abs(delta)<best){best=Math.Abs(delta);shift=delta;guide=target;}
        }
        if(best>StudioSnapDistance){guide=null;return start;}
        return start+shift;
    }
    private void StudioStageMove(object sender,MouseEventArgs e)
    {
        if(stageDrag==StageDrag.None||stageLayer==null||stageShape==null||studioStageLayout==null)return;
        var position=e.GetPosition(StudioLayoutCanvas);
        double dx=position.X-stageStart.X,dy=position.Y-stageStart.Y;
        int width=studioStageLayout.Width,height=studioStageLayout.Height;
        bool snap=!Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        double? guideX=null,guideY=null;
        if(stageDrag==StageDrag.Move)
        {
            double x=stageOrigin.X+dx,y=stageOrigin.Y+dy;
            if(snap){
                x=StudioSnap(x,new[]{0,stageOrigin.Width/2,stageOrigin.Width},stageXTargets,out guideX);
                y=StudioSnap(y,new[]{0,stageOrigin.Height/2,stageOrigin.Height},stageYTargets,out guideY);
            }
            x=Math.Clamp(Math.Round(x/2)*2,0,width-stageOrigin.Width);y=Math.Clamp(Math.Round(y/2)*2,0,height-stageOrigin.Height);
            stageCurrent=new Rect(x,y,stageOrigin.Width,stageOrigin.Height);
        }
        else
        {
            double w=Math.Max(32,stageOrigin.Width+dx),h=Math.Max(32,stageOrigin.Height+dy);
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                double factor=Math.Max(w/stageOrigin.Width,h/stageOrigin.Height);
                double smallest=32/Math.Min(stageOrigin.Width,stageOrigin.Height);
                double largest=Math.Min((width-stageOrigin.X)/stageOrigin.Width,(height-stageOrigin.Y)/stageOrigin.Height);
                factor=Math.Max(smallest,Math.Min(factor,largest));
                w=stageOrigin.Width*factor;h=stageOrigin.Height*factor;
            }
            else if(snap)
            {
                w=StudioSnap(stageOrigin.X+w,new[]{0d},stageXTargets,out guideX)-stageOrigin.X;
                h=StudioSnap(stageOrigin.Y+h,new[]{0d},stageYTargets,out guideY)-stageOrigin.Y;
            }
            w=Math.Clamp(w,32,width-stageOrigin.X);h=Math.Clamp(h,32,height-stageOrigin.Y);
            stageCurrent=new Rect(stageOrigin.X,stageOrigin.Y,Math.Max(32,StudioEven((int)Math.Floor(w))),Math.Max(32,StudioEven((int)Math.Floor(h))));
        }
        Canvas.SetLeft(stageShape,stageCurrent.X);Canvas.SetTop(stageShape,stageCurrent.Y);stageShape.Width=stageCurrent.Width;stageShape.Height=stageCurrent.Height;
        if(stageHandle!=null){Canvas.SetLeft(stageHandle,stageCurrent.Right-StudioHandleSize);Canvas.SetTop(stageHandle,stageCurrent.Bottom-StudioHandleSize);}
        DrawStageSnapGuides(guideX,guideY,width,height);
        StudioEditStatus.Text=$"X {stageCurrent.X:0} · Y {stageCurrent.Y:0} · {stageCurrent.Width:0} × {stageCurrent.Height:0}";
    }
    private void ClearStageSnapGuides()
    {
        foreach(var guide in StudioLayoutCanvas.Children.OfType<Line>().Where(line=>line.Tag is "stage-guide").ToArray())StudioLayoutCanvas.Children.Remove(guide);
    }
    private void DrawStageSnapGuides(double? x,double? y,int width,int height)
    {
        ClearStageSnapGuides();
        var accent=(Brush)FindResource("AccentBrush");
        void Add(double x1,double y1,double x2,double y2)=>StudioLayoutCanvas.Children.Add(new Line{X1=x1,Y1=y1,X2=x2,Y2=y2,Stroke=accent,StrokeThickness=3,StrokeDashArray=new DoubleCollection{5,4},IsHitTestVisible=false,Tag="stage-guide"});
        if(x is {} gx)Add(gx,0,gx,height);
        if(y is {} gy)Add(0,gy,width,gy);
    }
    private void StudioStageUp(object sender,MouseButtonEventArgs e){if(stageDrag!=StageDrag.None){StudioStageFinish(true);e.Handled=true;}}
    private void StudioStageLostCapture(object sender,MouseEventArgs e){if(stageDrag!=StageDrag.None)StudioStageFinish(false);}
    private void StudioStageFinish(bool commit)
    {
        var layer=stageLayer;var origin=stageOrigin;var rect=stageCurrent;
        stageDrag=StageDrag.None;stageLayer=null;stageShape=null;
        ClearStageSnapGuides();
        if(StudioLayoutCanvas.IsMouseCaptured)StudioLayoutCanvas.ReleaseMouseCapture();
        if(layer==null||rect==origin)return;
        if(!commit){RenderStudioLayout();return;}
        StudioCommitRect(layer,(int)rect.X,(int)rect.Y,(int)rect.Width,(int)rect.Height);
    }
    // Commits through the validated model path; if validation rejects it, the visual is rebuilt from the model.
    private void StudioCommitRect(LayoutLayer layer,int x,int y,int width,int height)
    {
        StudioEditStatus.Text="";
        studioPendingRect=(x,y,width,height);
        try{StudioChangeLayer(layer,"rect");}finally{studioPendingRect=null;}
        if(StudioEditStatus.Text!="Layout updated."){
            string message=StudioEditStatus.Text;
            RenderStudioLayout();StudioEditStatus.Text=message;
        }
    }
    // Arrow keys nudge the selected source by 2 px (20 px with Shift) while the stage has focus.
    private void StudioStageKeyDown(object sender,KeyEventArgs e)
    {
        if(studioInspected is not {} layer||studioStageLayout==null||stageDrag!=StageDrag.None)return;
        int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?20:2;
        var (dx,dy)=e.Key switch{Key.Left=>(-step,0),Key.Right=>(step,0),Key.Up=>(0,-step),Key.Down=>(0,step),_=>(0,0)};
        if(dx==0&&dy==0)return;
        e.Handled=true;
        int x=Math.Clamp(layer.X+dx,0,studioStageLayout.Width-layer.Width),y=Math.Clamp(layer.Y+dy,0,studioStageLayout.Height-layer.Height);
        if(x==layer.X&&y==layer.Y)return;
        StudioCommitRect(layer,x,y,layer.Width,layer.Height);
        StudioLayoutCanvas.Focus();
    }
}

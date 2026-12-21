using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Luma;
public partial class Editor
{
    readonly ComboBox layerPicker=new(){Margin=new(3),MinHeight=26,ToolTip="Layers at playhead"};
    readonly StackPanel geom=new();
    readonly StackPanel mediaTools=new();
    readonly CheckBox circle=new(){Content="Circular webcam crop",Foreground=Brushes.White,Margin=new(4)};
    readonly List<TextBox> nums=new();
    readonly CheckBox safeCheck=new(){Content="Safe area",Margin=new(4),Foreground=Brushes.White};
    readonly CheckBox ratioCheck=new(){Content="Lock aspect",Margin=new(4),Foreground=Brushes.White,IsChecked=true};
    readonly CheckBox fillCheck=new(){Content="Cover frame",Margin=new(4),Foreground=Brushes.White};
    string layerSignature="";
    bool updatingLayers;
    Clip? moving;
    TransformSpec? proposal;
    int corner;
    Point dragAnchor;
    double? guideX,guideY;

    void SetupCanvasTools(){
        SetupContextBar();
        Handles.Focusable=true; Handles.ClipToBounds=true; Handles.Background=Brushes.Transparent;
        Handles.MouseLeftButtonDown+=BeginBox;
        Handles.MouseMove+=MoveBox;
        Handles.MouseLeftButtonUp+=(_,_)=>EndBox(true);
        Handles.LostMouseCapture+=(_,_)=>EndBox(false);
        SizeChanged+=(_,_)=>Dispatcher.InvokeAsync(()=>Outline());
        TransformPanel.Children.Add(new TextBlock{Text="Layers",Style=(Style)FindResource("Section")});
        TransformPanel.Children.Add(layerPicker);
        layerPicker.SelectionChanged+=(_,_)=>{
            if(!updatingLayers && layerPicker.SelectedItem is ComboBoxItem item)Pick((int)item.Tag);
        };
        TransformPanel.Children.Add(safeCheck);
        safeCheck.Click+=(_,_)=>Outline();
        TransformPanel.Children.Add(geom);
        void Row(params (string,Action)[] items){
            var row=new UniformGrid{Rows=1};
            geom.Children.Add(row);
            foreach(var (title,action) in items){
                var button=new Button{Content=title,Padding=new(1,6,1,6),FontSize=12};
                button.Click+=(_,_)=>action();
                row.Children.Add(button);
            }
        }
        UniformGrid Fields(params string[] titles){
            var row=new UniformGrid{Columns=2};
            foreach(string title in titles){
                var col=new StackPanel();row.Children.Add(col);
                col.Children.Add(new TextBlock{Text=title,Style=(Style)FindResource("Note")});
                var input=new TextBox{Margin=new(3,0,3,3),Padding=new(4),ToolTip=title,
                    Foreground=Brushes.White,CaretBrush=Brushes.White,Background=ColorOf("#10212B"),BorderBrush=ColorOf("#415965")};
                System.Windows.Automation.AutomationProperties.SetName(input,title);
                col.Children.Add(input);nums.Add(input);
                input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){ApplyBox();e.Handled=true;}};
            }
            return row;
        }
        Row(("↓ Lower",()=>Level(-1)),("↑ Raise",()=>Level(1)));
        geom.Children.Add(mediaTools);
        AddAction(mediaTools,"Effects and filters…",EffectsDialog);
        mediaTools.Children.Add(circle);
        circle.Click+=(_,_)=>ToggleCircle();
        AddAction(mediaTools,"Place webcam in corner",WebcamInset).ToolTip="Make a small circular inset at the bottom right";
        geom.Children.Add(Fields("X","Y","Width","Height","Angle °","Opacity %"));
        geom.Children.Add(ratioCheck);geom.Children.Add(fillCheck);
        geom.Children.Add(new Expander{Header="Source crop (%)",Foreground=Brushes.White,Margin=new(3,5,3,3),Content=Fields("Left","Top","Width","Height")});
        Row(("Apply",ApplyBox),("Reset",()=>{if(Current is Clip c && !Locked(c)){Handles.Focus();ModifyCurrent(c with{Box=null});}}));
        geom.Children.Add(new TextBlock{Text="Align to canvas",Style=(Style)FindResource("Note")});
        Row(("Left",()=>AlignBox(true,0)),("Center",()=>AlignBox(true,.5)),("Right",()=>AlignBox(true,1)));
        Row(("Top",()=>AlignBox(false,0)),("Middle",()=>AlignBox(false,.5)),("Bottom",()=>AlignBox(false,1)));
        UpdateCanvasTools();
    }

    bool VisibleBox(Clip c)=>c.Track>=0 && c.Kind!="Audio" && c.At<=PreviewTime && c.Until>PreviewTime && tracks.Any(t=>t.Id==c.Track && !t.Hidden);
    IEnumerable<int> VisibleIndices()=>Enumerable.Range(0,clips.Count).Where(i=>VisibleBox(clips[i])).OrderByDescending(i=>clips[i].Track);
    void UpdateCanvasTools(){
        if(nums.Count==0 || moving!=null)return;
        updatingLayers=true;
        var list=VisibleIndices().ToList();
        var names=list.Select(i=>(Locked(clips[i])?"Locked · ":"")+TrackBy(clips[i].Track).Name+" · "+clips[i].Name).ToArray();
        string key=string.Join("|",list.Zip(names,(i,s)=>i+" "+s));
        if(layerSignature!=key){
            layerPicker.Items.Clear();
            for(int j=0;j<list.Count;j++)layerPicker.Items.Add(new ComboBoxItem{Content=names[j],Tag=list[j]});
            layerSignature=key;
        }
        layerPicker.SelectedIndex=list.IndexOf(Index);
        updatingLayers=false;
        bool show=Current is Clip c && c.Track>=0 && c.Kind is not ("Audio" or "Background");
        geom.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        geom.IsEnabled=show && selection.Count==1 && !Locked(Current!) && !TrackBy(Current!.Track).Hidden;
        fillCheck.Visibility=Current?.SourceFile==true?Visibility.Visible:Visibility.Collapsed;
        mediaTools.Visibility=fillCheck.Visibility;
        circle.IsChecked=Current?.CircleCrop==true;
        fillCheck.IsEnabled=!circle.IsChecked.Value;
        foreach(var crop in geom.Children.OfType<Expander>())crop.Visibility=fillCheck.Visibility;
        if(show && !nums.Any(n=>n.IsKeyboardFocused))WriteBox(Current!.Bounds(projectWidth,projectHeight));
        Outline();
    }
    void WriteBox(TransformSpec b){
        double[] values=[b.X,b.Y,b.W,b.H,b.Rotation,b.Opacity*100,b.CropX*100,b.CropY*100,b.CropW*100,b.CropH*100];
        for(int i=0;i<values.Length;i++)nums[i].Text=Sec(values[i]);
        fillCheck.IsChecked=b.Cover;
    }
    void ApplyBox(){
        if(Current is not Clip c || !CanEdit())return;
        var v=new double[10];
        for(int i=0;i<v.Length;i++){
            if(!double.TryParse(nums[i].Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v[i]) || !double.IsFinite(v[i])){
                Status.Text="Enter numbers in transform fields";nums[i].Focus();return;
            }
        }
        var b=c.Bounds(projectWidth,projectHeight);
        if(ratioCheck.IsChecked==true){
            if(Math.Abs(v[2]-b.W)>Eps && Math.Abs(v[3]-b.H)<=Eps)v[3]=v[2]*b.H/b.W;
            else if(Math.Abs(v[3]-b.H)>Eps && Math.Abs(v[2]-b.W)<=Eps)v[2]=v[3]*b.W/b.H;
        }
        if(v[2] is <1 or >8192 || v[3] is <1 or >8192 || v[6]<0 || v[7]<0 || v[8]<=0 || v[9]<=0 || v[6]+v[8]>100+Eps || v[7]+v[9]>100+Eps){
            Status.Text="Use 1–8192 pixels and keep crop inside 0–100%";return;
        }
        var next=new TransformSpec(v[0],v[1],v[2],v[3],v[4]%360,Math.Clamp(v[5]/100,0,1),fillCheck.IsChecked==true,v[6]/100,v[7]/100,v[8]/100,v[9]/100);
        Handles.Focus();ModifyCurrent(c with{Box=next});
    }
    void Level(int delta){
        if(!CanEdit() || Current is not Clip c)return;
        var order=tracks.Where(t=>t.Id>=0 && !clips.Any(x=>x.Track==t.Id && x.Kind=="Caption")).OrderBy(t=>t.Id).ToList();
        int j=order.FindIndex(t=>t.Id==c.Track)+delta;
        if(c.Kind=="Caption" || j<0 || j>=order.Count){Status.Text="No adjacent visual track";return;}
        var target=order[j];
        if(target.Locked || target.Hidden){Status.Text="Show and unlock the adjacent track first";return;}
        var changes=clips.ToList();
        changes[Index]=c with{Track=target.Id};
        var overlap=clips.Where(x=>x.Track==target.Id && x.At<c.Until-Eps && x.Until>c.At+Eps).ToList();
        if(overlap.Count>0){Status.Text="The adjacent track has a clip at this time";return;}
        if(!Valid(changes)){Status.Text="Moving this layer would overlap another clip";return;}
        Remember();Pause();
        for(int i=0;i<changes.Count;i++)if(changes[i]!=clips[i])clips[i]=changes[i];
        Pick(Index);ProjectChanged();
    }
    static Point CenterOf(TransformSpec b)=>new(b.X+b.W/2,b.Y+b.H/2);
    static Vector Turn(Vector v,double degrees){
        double a=degrees*Math.PI/180;
        return new(v.X*Math.Cos(a)-v.Y*Math.Sin(a),v.X*Math.Sin(a)+v.Y*Math.Cos(a));
    }
    static Point[] Corners(TransformSpec b)=>new Vector[]{new(-1,-1),new(1,-1),new(1,1),new(-1,1)}
        .Select(s=>CenterOf(b)+Turn(new Vector(s.X*b.W/2,s.Y*b.H/2),b.Rotation)).ToArray();
    static Rect Envelope(TransformSpec b){
        var r=Rect.Empty;
        foreach(var p in Corners(b))r.Union(p);
        return r;
    }
    void AlignBox(bool horizontal,double f){
        if(!CanEdit() || Current is not Clip c)return;
        var b=c.Bounds(projectWidth,projectHeight);
        var r=Envelope(b);
        var next=horizontal?b with{X=b.X-r.X+(projectWidth-r.Width)*f}:b with{Y=b.Y-r.Y+(projectHeight-r.Height)*f};
        ModifyCurrent(c with{Box=next});
    }
    double ScreenUnit(){
        if(!Handles.IsLoaded || !IsAncestorOf(Handles))return 1;
        var t=Handles.TransformToAncestor(this);
        return 1/Math.Max(.01,(t.Transform(new Point(1,0))-t.Transform(new Point())).Length);
    }
    Point RotationPoint(TransformSpec b){
        double d=24*ScreenUnit();
        var p=CenterOf(b)+Turn(new Vector(0,-b.H/2-d),b.Rotation);
        if(p.X>=0 && p.Y>=0 && p.X<=projectWidth && p.Y<=projectHeight)return p;
        return CenterOf(b)+Turn(new Vector(0,-b.H/2+Math.Min(d,b.H*.33)),b.Rotation);
    }
    void Outline(){
        RefreshContextBar();
        Handles.Children.Clear();
        if(playing)return;
        double u=ScreenUnit();
        var mint=ColorOf("#82EDD1");
        void Add(Shape s,double x=0,double y=0){
            s.IsHitTestVisible=false;
            Handles.Children.Add(s);Canvas.SetLeft(s,x);Canvas.SetTop(s,y);
        }
        void Mark(Point a,Point b)=>Add(new Line{X1=a.X,Y1=a.Y,X2=b.X,Y2=b.Y,Stroke=ColorOf("#FF917F"),StrokeThickness=u*1.5});
        if(safeCheck.IsChecked==true)Add(new Rectangle{Width=.8*projectWidth,Height=.8*projectHeight,Stroke=Brushes.White,StrokeThickness=u,StrokeDashArray=new(){5,4}},.1*projectWidth,.1*projectHeight);
        if(guideX is double x)Mark(new(x,0),new(x,projectHeight));
        if(guideY is double y)Mark(new(0,y),new(projectWidth,y));
        if(Current is not Clip c || !VisibleBox(c) || c.Kind=="Background" || selection.Count!=1)return;
        var b=proposal??c.Bounds(projectWidth,projectHeight);
        var corners=Corners(b);
        Add(new Polygon{Points=new PointCollection(corners),Stroke=Locked(c)?Brushes.SlateGray:mint,StrokeThickness=u*1.6});
        if(Locked(c))return;
        void Dot(Point p)=>Add(new Ellipse{Width=11*u,Height=11*u,Fill=mint,Stroke=Brushes.Black,StrokeThickness=u},p.X-5.5*u,p.Y-5.5*u);
        foreach(var p in corners)Dot(p);
        var top=corners[0]+(corners[1]-corners[0])*.5;
        var rot=RotationPoint(b);
        Add(new Line{X1=top.X,Y1=top.Y,X2=rot.X,Y2=rot.Y,Stroke=mint,StrokeThickness=u});
        Dot(rot);
    }
    int Grip(Point p){
        if(Current is not Clip c || !VisibleBox(c) || Locked(c) || c.Kind=="Background" || selection.Count!=1)return -1;
        var b=c.Bounds(projectWidth,projectHeight);
        return Array.FindIndex(Corners(b).Append(RotationPoint(b)).ToArray(),pt=>(pt-p).Length<=10*ScreenUnit());
    }
    int HitLayer(Point p,bool includeLocked=false){
        foreach(int i in VisibleIndices()){
            var c=clips[i];
            if((!includeLocked && Locked(c)) || c.Kind=="Background")continue;
            var b=c.Bounds(projectWidth,projectHeight);
            var v=Turn(p-CenterOf(b),-b.Rotation);
            if(c.CircleCrop && v.Length>Math.Min(b.W,b.H)/2)continue;
            if(Math.Abs(v.X)<=b.W/2 && Math.Abs(v.Y)<=b.H/2)return i;
        }
        return -1;
    }
    void BeginBox(object sender,MouseButtonEventArgs e){
        Pause();Handles.Focus();
        dragAnchor=e.GetPosition(Handles);
        corner=Grip(dragAnchor);
        if(corner<0)Pick(HitLayer(dragAnchor));
        if(Current is not Clip c || Locked(c) || !VisibleBox(c) || c.Kind=="Background")return;
        if(e.ClickCount==2 && c.Kind is "Text" or "Caption"){EditTitle();e.Handled=true;return;}
        moving=c;
        Handles.CaptureMouse();e.Handled=true;
    }
    void MoveBox(object sender,MouseEventArgs e){
        var p=e.GetPosition(Handles);
        if(moving==null){
            Handles.Cursor=Grip(p) switch{4=>Cursors.Hand,0 or 2=>Cursors.SizeNWSE,1 or 3=>Cursors.SizeNESW,_=>HitLayer(p)<0?Cursors.Arrow:Cursors.SizeAll};
            return;
        }
        var b=moving.Bounds(projectWidth,projectHeight);
        if((p-dragAnchor).Length<ScreenUnit() && proposal==null)return;
        var center=CenterOf(b);
        var delta=p-dragAnchor;
        TransformSpec next;
        if(corner==4){
            double angle=b.Rotation+Vector.AngleBetween(dragAnchor-center,p-center);
            if(!double.IsFinite(angle))return;
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))angle=15*Math.Round(angle/15);
            next=b with{Rotation=angle%360};
        }else if(corner>=0){
            var local=Turn(delta,-b.Rotation);
            int sx=corner is 1 or 2?1:-1,sy=corner>=2?1:-1;
            double w=Math.Clamp(b.W+sx*local.X,1,8192),h=Math.Clamp(b.H+sy*local.Y,1,8192);
            if(ratioCheck.IsChecked==true){
                double factor=Math.Clamp((b.W*w+b.H*h)/(b.W*b.W+b.H*b.H),Math.Max(1/b.W,1/b.H),Math.Min(8192/b.W,8192/b.H));
                w=b.W*factor;h=b.H*factor;
            }
            center+=Turn(new Vector(sx*(w-b.W)/2,sy*(h-b.H)/2),b.Rotation);
            next=b with{X=center.X-w/2,Y=center.Y-h/2,W=w,H=h};
        }else next=SnapBox(b with{X=b.X+delta.X,Y=b.Y+delta.Y});
        proposal=next;
        if(layers.TryGetValue(moving.Track,out var layer) && layer.View!=null)Composition.Position(layer.View,next);
        WriteBox(next);
        Outline();
    }
    TransformSpec SnapBox(TransformSpec b){
        guideX=guideY=null;
        if(Snap.IsChecked!=true)return b;
        var r=Envelope(b);
        var targets=new List<Rect>{new(0,0,projectWidth,projectHeight)};
        targets.AddRange(VisibleIndices().Where(i=>i!=Index).Select(i=>Envelope(clips[i].Bounds(projectWidth,projectHeight))));
        double limit=8*ScreenUnit(),dx=limit,dy=limit;
        foreach(var target in targets){
            foreach(double x in new[]{target.Left,target.Right,target.X+target.Width/2})
                foreach(double edge in new[]{r.Left,r.Right,r.X+r.Width/2})
                    if(Math.Abs(x-edge)<Math.Abs(dx)){dx=x-edge;guideX=x;}
            foreach(double y in new[]{target.Top,target.Bottom,target.Y+target.Height/2})
                foreach(double edge in new[]{r.Top,r.Bottom,r.Y+r.Height/2})
                    if(Math.Abs(y-edge)<Math.Abs(dy)){dy=y-edge;guideY=y;}
        }
        return b with{X=b.X+(guideX.HasValue?dx:0),Y=b.Y+(guideY.HasValue?dy:0)};
    }
    void EndBox(bool commit){
        if(moving is not Clip c)return;
        var next=proposal;
        moving=null;proposal=null;guideX=guideY=null;
        Handles.ReleaseMouseCapture();
        if(commit && next!=null && ReferenceEquals(Current,c) && !Locked(c))ModifyCurrent(c with{Box=next});
        else if(layers.TryGetValue(c.Track,out var layer) && layer.View!=null && ReferenceEquals(layer.Clip,c))
            Composition.Position(layer.View,c.Bounds(projectWidth,projectHeight));
        UpdateCanvasTools();
    }
    bool CanvasKey(KeyEventArgs e){
        if(!Handles.IsKeyboardFocusWithin)return false;
        if(moving!=null){if(e.Key==Key.Escape)EndBox(false);return true;}
        if(Current is not Clip c || c.Kind is "Audio" or "Background" || Locked(c))return false;
        int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
        var b=c.Bounds(projectWidth,projectHeight);
        var next=e.Key switch{Key.Left=>b with{X=b.X-step},Key.Right=>b with{X=b.X+step},Key.Up=>b with{Y=b.Y-step},Key.Down=>b with{Y=b.Y+step},_=>null};
        if(next==null)return false;
        ModifyCurrent(c with{Box=next});
        return true;
    }
}

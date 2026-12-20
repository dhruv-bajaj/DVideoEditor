using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Luma;

public partial class Editor
{
    const double Pad=12;
    double Scale => 30*Math.Pow(2,Zoom.Value);
    double[] cuts=[0];
    double Duration => cuts[^1];
    double ProjectTime => Current is Clip c ? cuts[Index]+sourceTime-c.Start : 0;
    double X(double seconds)=>Pad+seconds*Scale;
    double Seconds(double x)=>Math.Clamp((x-Pad)/Scale,0,Duration);
    static string Clock(double seconds){
        long t=(long)Math.Round(seconds*10);
        return $"{t/600}:{t/10%60:00}.{t%10}";
    }
    readonly Border head=new(){Background=ColorOf("#86E8CE"),Width=2,Height=114,IsHitTestVisible=false};
    readonly Polygon cap=new(){Fill=ColorOf("#86E8CE"),Points=new PointCollection{new(0,0),new(14,0),new(14,4),new(7,11),new(0,4)},IsHitTestVisible=false};
    readonly Border guide=new(){Width=3,Height=92,Background=ColorOf("#FF917F"),Visibility=Visibility.Hidden};
    static SolidColorBrush ColorOf(string value)=>new((Color)ColorConverter.ConvertFromString(value));

    void SetupTimeline()
    {
        clips.CollectionChanged+=(_,_)=>{
            cuts=new double[clips.Count+1];
            for(int i=0;i<clips.Count;i++)cuts[i+1]=cuts[i]+clips[i].Length;
            Total.Text=Clock(Duration);
            if(!restoring && !testing)ProjectChanged();
            DrawLane();
        };
        Rail.ScrollChanged+=(_,e)=>{if(e.HorizontalChange!=0 || e.ViewportWidthChange!=0)DrawLane();};
        Zoom.ValueChanged+=(_,e)=>{
            double before=Pad+ProjectTime*30*Math.Pow(2,e.OldValue)-Rail.HorizontalOffset;
            DrawLane();
            Rail.ScrollToHorizontalOffset(X(ProjectTime)-Math.Clamp(before,0,Rail.ViewportWidth));
        };
        Rail.PreviewMouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))Zoom.Value+=Math.Sign(e.Delta)*.25;
            else Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset-e.Delta);
            e.Handled=true;
        };
        Lane.MouseLeftButtonDown+=BeginDrag;
        Lane.MouseMove+=Drag;
        Lane.MouseLeftButtonUp+=FinishDrag;
        Lane.LostMouseCapture+=(_,_)=>{guide.Visibility=Visibility.Hidden;mode=ActionMode.None;};
        Loaded+=(_,_)=>DrawLane();
    }
    void More(object sender,RoutedEventArgs e)=>Zoom.Value+=.5;
    void Less(object sender,RoutedEventArgs e)=>Zoom.Value-=.5;
    void Fit(object sender,RoutedEventArgs e){
        Zoom.Minimum=Math.Min(-6,Math.Log2(Math.Max(1,Rail.ViewportWidth-100)/Math.Max(1,Duration)/30));
        Zoom.Value=Duration>0?Math.Log2(Math.Max(1,Rail.ViewportWidth-100)/Duration/30):0;
        Rail.ScrollToLeftEnd();
    }

    void Put(UIElement item,double x,double y){
        Lane.Children.Add(item);
        Canvas.SetLeft(item,x);
        Canvas.SetTop(item,y);
    }
    void DrawLane()
    {
        Lane.Children.Clear();
        double left=Rail.HorizontalOffset, right=left+Rail.ViewportWidth;
        Lane.Width=Math.Max(Rail.ViewportWidth,X(Duration)+84);
        Put(new Border{Width=Lane.Width-Pad,Height=78,CornerRadius=new(9),Background=ColorOf("#253847")},Pad,44);
        double unit=Math.Pow(10,Math.Floor(Math.Log10(110/Scale)));
        double major=new[]{1,2,5,10}.First(n=>n*unit*Scale>=110)*unit;
        double step=major/5;
        for(long n=Math.Max(0,(long)(left/Scale/step)-5);X(n*step)<right+10;n++){
            double x=X(n*step);
            Put(new Border{Width=1,Height=n%5==0?14:7,Background=ColorOf("#AEB4C6")},x,n%5==0?21:28);
            if(n%5==0)Put(new TextBlock{Text=$"{n*step:0.##}s",Foreground=ColorOf("#BDCFDA"),FontSize=12},x+4,14);
        }
        for(int i=0;i<clips.Count;i++){
            double start=X(cuts[i]),end=X(cuts[i+1]);
            if(end<left || start>right)continue;
            Clip c=clips[i];
            double width=end-start;
            var strip=new Grid{ClipToBounds=true};
            if(c.Poster!=null){
                strip.Background=new ImageBrush(c.Poster){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,125,70),Stretch=Stretch.UniformToFill};
            }
            if(width>48)strip.Children.Add(new TextBlock{
                Text=$"{c.Length:0.##}s   {c.Name}",TextTrimming=TextTrimming.CharacterEllipsis,
                Margin=new Thickness(9,0,9,4),Padding=new Thickness(5,2,5,2),FontSize=12,
                Foreground=Brushes.White,Background=ColorOf("#B0131728"),VerticalAlignment=VerticalAlignment.Bottom});
            bool selected=i==Index;
            var mint=ColorOf("#82EDD1");
            if(selected && width>22){
                foreach(var align in new[]{HorizontalAlignment.Left,HorizontalAlignment.Right})
                    strip.Children.Add(new Border{Background=mint,Width=8,HorizontalAlignment=align,
                        Child=new Border{Background=ColorOf("#11202B"),Width=2,Height=21,CornerRadius=new(1)}});
            }
            Put(new Border{Width=width,Height=78,Background=ColorOf(c.Missing?"#833F48":c.Kind=="Background"?background:c.Kind=="Audio"?"#245E57":"#33374C"),Child=strip,
                BorderThickness=new(selected?3:1),BorderBrush=selected?mint:ColorOf("#58707B"),
                CornerRadius=new(7),ToolTip=c.Name+"  ·  "+c.Label},start,44);
        }
        double add=X(Duration)+9;
        Put(new Border{Width=54,Height=54,Background=ColorOf("#405866"),CornerRadius=new(9),
            Child=new TextBlock{Text="＋",FontSize=26,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}},add,56);
        if(clips.Count==0)Put(new TextBlock{Text="Import media or drop files here",FontWeight=FontWeights.SemiBold,Foreground=ColorOf("#CADDE6")},add+66,73);
        Put(guide,marker,35);
        Put(head,0,10);
        Put(cap,0,3);
        ShowHead(false);
    }

    void ShowHead(bool follow){
        double x=X(ProjectTime);
        Canvas.SetLeft(head,x-1);
        Canvas.SetLeft(cap,x-7);
        Time.Text=Clock(ProjectTime);
        if(follow && (x<Rail.HorizontalOffset+6 || x>Rail.HorizontalOffset+Rail.ViewportWidth-6))
            Rail.ScrollToHorizontalOffset(Math.Max(0,x-48));
    }
    int At(double t){
        int i=Array.BinarySearch(cuts,t);
        return Math.Min(clips.Count-1,i<0 ? ~i-1 : i);
    }
    void SeekProject(double t)
    {
        if(clips.Count==0)return;
        Pause();
        t=Math.Clamp(t,0,Duration);
        int i=At(t);
        if(i!=Index){ Select(i,t-cuts[i]);return; }
        sourceTime=clips[i].Start+t-cuts[i];
        if(ready && !staticFrame)Screen.Position=TimeSpan.FromSeconds(sourceTime);
        ShowHead(true);
    }

    enum ActionMode { None, Seek, Move, Start, End }
    ActionMode mode;
    double origin,marker;
    int slot;
    Clip? pending;

    ActionMode Hit(Point p){
        if(p.Y<44 || p.Y>122 || p.X>=X(Duration) || clips.Count==0)return ActionMode.Seek;
        int i=At(Seconds(p.X));
        if(i==Index && clips[i].Length*Scale>22){
            if(p.X-X(cuts[i])<10)return ActionMode.Start;
            if(X(cuts[i+1])-p.X<10)return ActionMode.End;
        }
        return ActionMode.Move;
    }
    void BeginDrag(object sender,MouseButtonEventArgs e){
        Point p=e.GetPosition(Lane);
        if(p.Y>=44 && p.Y<=122 && p.X>=X(Duration) && (clips.Count==0 || p.X<X(Duration)+70)){
            Import(sender,e);return;
        }
        if(clips.Count==0)return;
        origin=p.X;
        pending=null;
        mode=Hit(p);
        Pause();
        if(mode==ActionMode.Seek || mode==ActionMode.Move)SeekProject(Seconds(origin));
        slot=Index;
        Lane.CaptureMouse();
        e.Handled=true;
    }
    void Drag(object sender,MouseEventArgs e){
        var p=e.GetPosition(Lane);
        if(!Lane.IsMouseCaptured){
            Lane.Cursor=Hit(p) switch{ActionMode.Start or ActionMode.End=>Cursors.SizeWE,ActionMode.Move=>Cursors.Hand,_=>Cursors.Arrow};
            return;
        }
        if(mode==ActionMode.Seek){SeekProject(Seconds(p.X));return;}
        if(Current is not Clip c)return;
        double delta=(p.X-origin)/Scale;
        if(mode==ActionMode.Move){
            if(Math.Abs(p.X-origin)<4){slot=Index;guide.Visibility=Visibility.Hidden;return;}
            double t=Seconds(p.X);
            int i=At(t);
            slot=i+(t>(cuts[i]+cuts[i+1])/2?1:0);
            marker=X(cuts[slot]);
        }else{
            bool start=mode==ActionMode.Start;
            pending=Trim(c,delta,start);
            marker=X(start?cuts[Index]+pending.Start-c.Start:cuts[Index]+pending.Length);
            Status.Text=$"Trim   {pending.Start:0.00} – {pending.End:0.00} s    ·    {pending.Length:0.00} s";
            if(ready && !staticFrame)Screen.Position=TimeSpan.FromSeconds(start?pending.Start:pending.End);
        }
        Canvas.SetLeft(guide,Math.Max(0,marker));
        guide.Visibility=Visibility.Visible;
        double local=e.GetPosition(Rail).X;
        if(local<15 || local>Rail.ViewportWidth-15)Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset+(local<15?-18:18));
    }
    static Clip Trim(Clip c,double delta,bool start){
        double min=Math.Min(.05,c.Length);
        return start ? c with {Start=Math.Clamp(c.Start+delta,0,Math.Max(0,c.End-min))}
                     : c with {End=Math.Clamp(c.End+delta,Math.Min(c.Duration,c.Start+min),c.Duration)};
    }

    // Run in the existing preview smoke test with a two-second sample.
    bool CheckTimeline(){
        if(clips.Count!=2 || Index!=1 || Math.Abs(ProjectTime-.5)>.001)return false;
        double original=Duration;
        SeekProject(.25);
        if(Index!=0 || Math.Abs(sourceTime-.25)>.001)return false;
        SeekProject(.5);
        if(Index!=1 || Math.Abs(sourceTime-.5)>.001)return false;
        MoveTo(0);
        if(clips[0].Start!=.5 || ProjectTime!=0)return false;
        Replace(Trim(clips[0],.1,true));
        Replace(Trim(clips[0],-.1,false));
        if(Math.Abs(Duration-original+.2)>.001)return false;
        Zoom.Value=2;
        if(Hit(new Point(X(0)+4,70))!=ActionMode.Start ||
           Hit(new Point(X(cuts[1])-4,70))!=ActionMode.End)return false;
        Fit(this,new RoutedEventArgs());
        SeekProject(Duration+10);
        return Index==1 && Math.Abs(ProjectTime-Duration)<.001 && Math.Abs(Seconds(X(.4))-.4)<.001;
    }

    void FinishDrag(object sender,MouseButtonEventArgs e){
        if(!Lane.IsMouseCaptured)return;
        var action=mode;
        Lane.ReleaseMouseCapture();
        if(action==ActionMode.Move)MoveTo(slot>Index?slot-1:slot);
        else if(pending is Clip trimmed){
            Replace(trimmed);
            Status.Text=$"Trimmed to {trimmed.Length:0.00} s";
        }
    }
}

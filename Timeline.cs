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
    const double Pad=10, Row=54, Ruler=32;
    double Scale=>45*Math.Pow(2,Zoom.Value);
    double X(double seconds)=>Pad+seconds*Scale;
    double Seconds(double x)=>Math.Max(0,(x-Pad)/Scale);
    static string Clock(double seconds){
        int frames=(int)Math.Round(30*seconds);
        return $"{frames/1800}:{frames/30%60:00}.{frames%30:00}";
    }
    TrackInfo[] Rows=>tracks.OrderByDescending(t=>t.Id).ToArray();
    int? RowAt(double y)=>Rows.ElementAtOrDefault((int)Math.Floor((y-Ruler)/Row))?.Id;
    static SolidColorBrush ColorOf(string value)=>new((Color)ColorConverter.ConvertFromString(value));
    readonly Border head=new(){Width=2,Background=ColorOf("#9CEFD5"),IsHitTestVisible=false};
    readonly Polygon cap=new(){Fill=ColorOf("#9CEFD5"),Points=new PointCollection{new(0,0),new(14,0),new(7,10)},IsHitTestVisible=false};
    readonly Border ghost=new(){Height=Row-4,Background=ColorOf("#688BFAD9"),BorderBrush=Brushes.White,
        BorderThickness=new(2),CornerRadius=new(6),Visibility=Visibility.Hidden,IsHitTestVisible=false};

    void SetupTimeline(){
        Rate.ItemsSource=new[]{"0.5×","1×","1.5×","2×"};
        Rate.SelectedIndex=1;
        Rail.ScrollChanged+=(_,_)=>DrawLane();
        Zoom.ValueChanged+=(_,e)=>{
            double old=Pad+cursor*45*Math.Pow(2,e.OldValue)-Rail.HorizontalOffset;
            DrawLane();
            Rail.ScrollToHorizontalOffset(X(cursor)-Math.Clamp(old,0,Rail.ViewportWidth));
        };
        Rail.PreviewMouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))Zoom.Value+=Math.Sign(e.Delta)*.25;
            else if(Rail.ScrollableHeight>0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                Rail.ScrollToVerticalOffset(Rail.VerticalOffset-Math.Sign(e.Delta)*Row);
            else Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset-e.Delta);
            e.Handled=true;
        };
        Lane.MouseLeftButtonDown+=BeginDrag;
        Lane.MouseMove+=Drag;
        Lane.MouseLeftButtonUp+=FinishDrag;
        Lane.LostMouseCapture+=(_,_)=>{ghost.Visibility=Visibility.Hidden;mode=ActionMode.None;};
        Loaded+=(_,_)=>{UpdateInspector();DrawLane();};
    }
    void More(object s,RoutedEventArgs e)=>Zoom.Value+=.5;
    void Less(object s,RoutedEventArgs e)=>Zoom.Value-=.5;
    void Fit(object s,RoutedEventArgs e){
        double level=Math.Log2(Math.Max(1,Rail.ViewportWidth-80)/Math.Max(1,Duration)/45);
        Zoom.Minimum=Math.Min(-6,level);
        Zoom.Value=Duration>0?level:0;
        Rail.ScrollToLeftEnd();
    }
    void Put(UIElement child,double x,double y){
        Lane.Children.Add(child);
        Canvas.SetLeft(child,x);Canvas.SetTop(child,y);
    }
    void DrawLane(){
        Lane.Children.Clear();Labels.Children.Clear();
        var rows=Rows;
        double left=Rail.HorizontalOffset,right=left+Rail.ViewportWidth,top=Rail.VerticalOffset;
        Lane.Height=Ruler+Row*rows.Length;
        Lane.Width=Math.Max(Rail.ViewportWidth,X(Duration)+70);
        Total.Text=Clock(Duration);
        for(int r=0;r<rows.Length;r++){
            var track=rows[r];
            double y=Ruler+r*Row;
            string flags=(track.Locked?"Locked ":"")+(track.Hidden?"Hidden ":"")+(track.Muted?"Muted":"");
            var b=new Button{Width=145,Height=Row-5,Padding=new(5,2,5,2),
                ToolTip="Rename, lock, mute or arrange track",Content=new TextBlock{
                    Text=track.Name+"   ⋯"+(flags.Length>0?"\n"+flags:""),Width=124,
                    TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12}};
            b.Click+=(_,_)=>TrackMenu(track,b);
            Labels.Children.Add(b);Canvas.SetTop(b,y-top);
            Put(new Border{Width=Lane.Width-Pad,Height=Row-4,Background=ColorOf(track.Id<0?"#1E393F":"#203643"),CornerRadius=new(6)},Pad,y+2);
            if(!clips.Any(c=>c.Track==track.Id))
                Put(new TextBlock{Foreground=ColorOf("#AEC6D0"),Text=track.Id<0?"Drop audio here":track.Id==0?"Import media or drop a clip here":"Drop a video or image here"},left+24,y+18);
        }
        for(int i=0;i<clips.Count;i++){
            var c=clips[i];
            double start=X(c.At),width=c.Length*Scale;
            if(start+width<left || start>right)continue;
            int r=Array.FindIndex(rows,t=>t.Id==c.Track);
            if(r<0)continue;
            var strip=new Grid{ClipToBounds=true};
            if(c.Poster!=null)strip.Background=new ImageBrush(c.Poster){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                Viewport=new Rect(0,0,93,52),Stretch=Stretch.UniformToFill};
            bool active=selection.Contains(i);
            var accent=ColorOf(active?"#9CEFD5":c.Track<0?"#449B95":"#678799");
            string label=c.Graphic?$"{c.Name}   {c.Length:0.##}s":$"{(c.Muted?"Muted · ":"")}{c.Speed:0.#}×   {c.Length:0.##}s   {c.Name}";
            string tint=c.Kind switch{
                "Background"=>background,"Caption"=>"#32605F","Shape"=>"#774A39","Text"=>"#554782",_=>"#254558"};
            if(width>32)strip.Children.Add(new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis,
                Background=ColorOf("#C00B1721"),Foreground=Brushes.White,FontSize=11,
                Padding=new(4,1,4,1),VerticalAlignment=VerticalAlignment.Bottom,Margin=new(7,0,7,2)});
            if(active && width>24)
                foreach(var side in new[]{HorizontalAlignment.Left,HorizontalAlignment.Right})
                    strip.Children.Add(new Border{Width=7,HorizontalAlignment=side,Background=accent,
                        Child=new Border{Width=2,Height=15,Background=ColorOf("#1C333B")}});
            Put(new Border{Width=Math.Max(1,width),Height=Row-4,CornerRadius=new(5),BorderBrush=accent,BorderThickness=new(active?2:1),
                Opacity=rows[r].Hidden?.5:1,Background=ColorOf(c.Missing?"#883344":tint),
                Child=strip,ToolTip=label+"   "+Clock(c.At)+" – "+Clock(c.Until)},start,Ruler+r*Row+2);
        }
        Put(ghost,ghostX,ghostY);
        var corner=new Border{Background=ColorOf("#182F3C"),Width=151,Height=Ruler,
            Child=new TextBlock{Text="TRACKS    ·    "+tracks.Count,FontSize=11,Foreground=ColorOf("#9EBAC5"),Margin=new(12,8,0,0)}};
        Labels.Children.Add(corner);
        Put(new Border{Width=Lane.Width,Height=Ruler,Background=ColorOf("#10212B")},0,top);
        double unit=Math.Pow(10,Math.Floor(Math.Log10(96/Scale)));
        double step=new[]{1,2,5,10}.First(n=>n*unit*Scale>=96)*unit/5;
        for(long n=Math.Max(0,(long)(left/Scale/step)-5);X(n*step)<right+10;n++){
            double x=X(n*step);
            Put(new Border{Width=1,Height=n%5==0?13:6,Background=ColorOf("#7995A2")},x,top+(n%5==0?16:23));
            if(n%5==0)Put(new TextBlock{Text=$"{n*step:0.###}s",Foreground=ColorOf("#BDCFDA"),FontSize=11},x+3,top+9);
        }
        head.Height=Math.Max(1,Lane.Height-top-9);
        Put(head,0,top+9);Put(cap,0,top);
        ShowHead(false);
    }
    void ShowHead(bool follow){
        double x=X(cursor);
        Canvas.SetLeft(head,x-1);Canvas.SetLeft(cap,x-7);
        Time.Text=Clock(cursor);
        if(follow && (x<Rail.HorizontalOffset+5 || x>Rail.HorizontalOffset+Rail.ViewportWidth-5))
            Rail.ScrollToHorizontalOffset(Math.Max(0,x-48));
    }
    void SeekProject(double time){
        Pause();
        cursor=Math.Clamp(Frame(time),0,Duration);
        ShowHead(true);RefreshPreview(true);
    }

    enum ActionMode {None,Seek,Move,Start,End}
    ActionMode mode;
    double origin,ghostX,ghostY;
    Clip? pending;
    int Hit(Point p){
        if(p.Y<Rail.VerticalOffset+Ruler)return -1;
        int? track=RowAt(p.Y);
        return Enumerable.Range(0,clips.Count).FirstOrDefault(i=>clips[i].Track==track && p.X>=X(clips[i].At) && p.X<X(clips[i].Until),-1);
    }
    ActionMode Handle(Point p,int i){
        if(i<0)return ActionMode.Seek;
        if(i==Index && selection.Count==1 && clips[i].Length*Scale>24){
            if(p.X-X(clips[i].At)<10)return ActionMode.Start;
            if(X(clips[i].Until)-p.X<10)return ActionMode.End;
        }
        return ActionMode.Move;
    }
    void BeginDrag(object sender,MouseButtonEventArgs e){
        Keyboard.Focus(Rail);
        Pause();
        var p=e.GetPosition(Lane);
        int i=Hit(p);
        origin=p.X;
        pending=null;
        if(i>=0 && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){
            if(!selection.Add(i))selection.Remove(i);
            Index=selection.Contains(i)?i:selection.FirstOrDefault(-1);
            DrawLane();UpdateInspector();return;
        }
        mode=Handle(p,i);
        if(i<0)SeekProject(Seconds(p.X));
        else{
            if(!selection.Contains(i))selection.Clear();
            selection.Add(i);Index=i;
            DrawLane();UpdateInspector();
            if(mode==ActionMode.Move)SeekProject(Seconds(p.X));
            if(!CanEdit(false)){mode=ActionMode.None;return;}
        }
        Lane.CaptureMouse();e.Handled=true;
    }
    double Magnet(double t,double width=0){
        if(Snap.IsChecked!=true)return Frame(t);
        var edges=clips.Where((_,i)=>!selection.Contains(i)).SelectMany(c=>new[]{c.At,c.Until}).Append(0).Append(cursor);
        double best=edges.SelectMany(x=>new[]{x,x-width}).MinBy(x=>Math.Abs(x-t));
        return Math.Abs(best-t)*Scale<=8?best:Frame(t);
    }
    void Drag(object sender,MouseEventArgs e){
        var p=e.GetPosition(Lane);
        if(!Lane.IsMouseCaptured){
            Lane.Cursor=Handle(p,Hit(p)) switch{ActionMode.Start or ActionMode.End=>Cursors.SizeWE,ActionMode.Move=>Cursors.Hand,_=>Cursors.Arrow};
            return;
        }
        if(mode==ActionMode.Seek){SeekProject(Seconds(p.X));return;}
        if(Current is not Clip c)return;
        double delta=(p.X-origin)/Scale;
        if(Math.Abs(p.X-origin)<3 && RowAt(p.Y)==c.Track){pending=null;ghost.Visibility=Visibility.Hidden;return;}
        int track=RowAt(p.Y)??c.Track;
        if(mode==ActionMode.Start){
            var t=Math.Clamp(Magnet(c.At+delta),Math.Max(0,c.At-c.Start/c.Speed),Math.Max(c.At,c.Until-1d/30));
            pending=c with{At=t,Start=Math.Max(0,c.Start+(t-c.At)*c.Speed)};
        }else if(mode==ActionMode.End){
            double end=c.Start+(Magnet(c.Until+delta)-c.At)*c.Speed;
            if(c.Graphic || c.Kind is "Image" or "Background")c=c with{Duration=Math.Max(c.Duration,end)};
            pending=c with{End=Math.Min(c.Duration,Math.Max(c.Start+c.Speed/30,end))};
        }else pending=c with{At=Math.Max(0,Magnet(c.At+delta,c.Length)),Track=track};
        ghostX=X(pending.At);
        ghostY=Ruler+Row*Array.FindIndex(Rows,t=>t.Id==pending.Track)+2;
        ghost.Width=Math.Max(1,pending.Length*Scale);ghost.Visibility=Visibility.Visible;
        Canvas.SetLeft(ghost,ghostX);Canvas.SetTop(ghost,ghostY);
        Status.Text=$"{Clock(pending.At)} – {Clock(pending.Until)}   ·   {pending.Length:0.###} s   ·   {TrackBy(pending.Track).Name}";
        double local=e.GetPosition(Rail).X;
        if(local<15 || local>Rail.ViewportWidth-15)Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset+(local<15?-18:18));
    }
    void FinishDrag(object sender,MouseButtonEventArgs e){
        if(!Lane.IsMouseCaptured)return;
        var action=mode;
        Lane.ReleaseMouseCapture();
        if(pending is not Clip next || Current is not Clip c)return;
        if(action!=ActionMode.Move){Replace(next);return;}
        var edits=clips.ToList();
        int rowShift=Array.FindIndex(Rows,t=>t.Id==next.Track)-Array.FindIndex(Rows,t=>t.Id==c.Track);
        foreach(int i in selection){
            var old=clips[i];
            var dest=Rows.ElementAtOrDefault(Array.FindIndex(Rows,t=>t.Id==old.Track)+rowShift);
            if(dest==null || dest.Locked || (rowShift!=0 && !Compatible(old,dest.Id))){
                Status.Text="Choose an unlocked track of the same type";return;
            }
            edits[i]=old with{At=old.At+(next.At-c.At),Track=dest.Id};
        }
        Commit(edits,Index,true);
    }
}

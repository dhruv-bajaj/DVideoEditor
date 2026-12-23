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
        return $"{frames/108000:00}:{frames/1800%60:00}:{frames/30%60:00}:{frames%30:00}";
    }
    TrackInfo[] Rows=>tracks.OrderByDescending(t=>t.Id).ToArray();
    int? RowAt(double y)=>Rows.ElementAtOrDefault((int)Math.Floor((y-Ruler)/Row))?.Id;
    static SolidColorBrush ColorOf(string value)=>new((Color)ColorConverter.ConvertFromString(value));
    readonly Border head=new(){Width=2,Background=ColorOf("#9CEFD5"),IsHitTestVisible=false};
    readonly Polygon cap=new(){Fill=ColorOf("#9CEFD5"),Points=new PointCollection{new(0,0),new(14,0),new(7,10)},IsHitTestVisible=false};
    readonly Border ghost=new(){Height=Row-4,Background=ColorOf("#688BFAD9"),BorderBrush=Brushes.White,
        BorderThickness=new(2),CornerRadius=new(6),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    readonly Border marquee=new(){Background=ColorOf("#339CEFD5"),BorderBrush=ColorOf("#9CEFD5"),
        BorderThickness=new(1),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    readonly Border snapLine=new(){Width=2,Background=ColorOf("#FFCE79"),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    Point boxOrigin;
    double? snappedTime,zoomAnchor;

    void SetupTimeline(){
        Rate.ItemsSource=new[]{"0.5×","1×","1.5×","2×"};
        Rate.SelectedIndex=1;
        Rail.ScrollChanged+=(_,_)=>DrawLane();
        Zoom.ValueChanged+=(_,e)=>{
            double anchor=zoomAnchor??cursor;
            double old=Pad+anchor*45*Math.Pow(2,e.OldValue)-Rail.HorizontalOffset;
            DrawLane();
            Rail.ScrollToHorizontalOffset(X(anchor)-Math.Clamp(old,0,Rail.ViewportWidth));
        };
        Rail.PreviewMouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){
                if(!Lane.IsMouseCaptured){
                    zoomAnchor=Seconds(e.GetPosition(Lane).X);
                    Zoom.Value+=Math.Sign(e.Delta)*.25;
                    zoomAnchor=null;
                }
            }
            else if(Rail.ScrollableHeight>0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                Rail.ScrollToVerticalOffset(Rail.VerticalOffset-Math.Sign(e.Delta)*Row);
            else Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset-e.Delta);
            e.Handled=true;
        };
        Lane.MouseLeftButtonDown+=BeginDrag;
        Lane.MouseMove+=Drag;
        Lane.MouseLeftButtonUp+=FinishDrag;
        Lane.LostMouseCapture+=(_,_)=>{
            ghost.Visibility=marquee.Visibility=snapLine.Visibility=Visibility.Hidden;
            mode=ActionMode.None;
        };
        Zoom.ToolTip="Timeline zoom  ·  Ctrl + mouse wheel";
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
    async void PaintStrip(Grid strip,Clip c,double trim){
        var poster=c.Poster as ImageSource;
        if(c.Kind=="Video" && c.Start>0){
            // Avoid launching decoders for strips discarded during fast scrolling.
            await System.Threading.Tasks.Task.Delay(80);
            if(!strip.IsLoaded)return;
            poster=await PictureAtStart(c);
        }
        if(poster!=null)strip.Background=new ImageBrush(poster){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
            Viewport=new Rect(-(trim%93),0,93,52),Stretch=Stretch.UniformToFill};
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
            string flags=(track.Locked?"Locked ":"")+(track.Hidden?"Hidden ":"")+(track.Muted?"Muted ":"")+(track.Solo?"Solo":"");
            var b=new Button{Width=145,Height=Row-5,Padding=new(5,2,5,2),
                ToolTip="Rename, lock, mute, solo or arrange track",Content=new TextBlock{
                    Text=track.Name+"   ⋯"+(flags.Length>0?"\n"+flags:""),Width=124,
                    TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12}};
            b.Click+=(_,_)=>TrackMenu(track,b);
            Labels.Children.Add(b);Canvas.SetTop(b,y-top);
            Put(new Border{Width=Rail.ViewportWidth+20,Height=Row-4,Background=ColorOf(track.Id<0?"#1E393F":"#203643"),
                ToolTip="Drag to select clips  ·  Shift for range  ·  Ctrl to toggle  ·  Right-click for options",CornerRadius=new(6)},Math.Max(Pad,left-10),y+2);
            if(!TimelineIndex.Has(track.Id))
                Put(new TextBlock{Foreground=ColorOf("#AEC6D0"),Text=track.Id<0?"Drop audio here":track.Id==0?"Import media or drop a clip here":"Drop a video or image here"},left+24,y+18);
        }
        System.Collections.Generic.List<(int Index,double X,double Y)> joins=[];
        // At project-fit zoom several very short clips can share the same screen pixel.
        // Keep selected clips individually visible. Hit testing still uses source times.
        var lastPixel=Enumerable.Repeat(-1,rows.Length).ToArray();
        foreach(int i in TimelineIndex.Visible((left-12-Pad)/Scale,Seconds(right))){
            var c=clips[i];
            double start=X(c.At),width=c.Length*Scale;
            if(start+width<left-11 || start>right)continue;
            int r=Array.FindIndex(rows,t=>t.Id==c.Track);
            if(r<0)continue;
            if(Ruler+(r+1)*Row<top || Ruler+r*Row>top+Math.Max(Row,Rail.ViewportHeight))continue;
            if(width<1 && !selection.Contains(i)){
                if((int)start==lastPixel[r])continue;
                lastPixel[r]=(int)start;
            }
            double trim=Math.Max(0,left-start-12);
            double displayWidth=Math.Min(width-trim,right-start-trim+12);
            var strip=new Grid{ClipToBounds=true};
            if(c.Poster!=null)PaintStrip(strip,c,trim);
            bool active=selection.Contains(i);
            if((width>=22 || active) && start+width<=right+11 && CanTransition(i))joins.Add((i,start+width,Ruler+r*Row));
            bool sound=c.Kind=="Audio" || (c.Kind=="Video" && c.Audio);
            if(sound && !c.Missing && width>6 && start+width>left)
                DrawWaveform(strip,c with{Start=c.Start+trim/Scale*c.Speed,End=c.Start+(trim+displayWidth)/Scale*c.Speed},
                    displayWidth,0,displayWidth);
            var color=c.LabelColor is { Length:7 } hex && hex[0]=='#' && hex.Skip(1).All(Uri.IsHexDigit)?ColorOf(hex):null;
            var accent=active?ColorOf("#9CEFD5"):color??ColorOf(c.Track<0?"#449B95":"#678799");
            if(color!=null)strip.Children.Add(new Border{Height=5,VerticalAlignment=VerticalAlignment.Top,Background=color});
            string label=c.Graphic?$"{c.Name}   {c.Length:0.##}s":$"{(c.Muted?"Muted · ":"")}{c.Speed:0.#}×   {c.Length:0.##}s   {c.Name}";
            if(c.IsLocked)label="Locked · "+label;
            string tint=c.Kind switch{
                "Background"=>background,"Caption"=>"#32605F","Shape"=>"#774A39","Text"=>"#554782",_=>"#254558"};
            if(width>32)strip.Children.Add(new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis,
                Background=ColorOf("#C00B1721"),Foreground=Brushes.White,FontSize=11,
                Padding=new(4,1,4,1),VerticalAlignment=VerticalAlignment.Bottom,Margin=new(7,0,7,2)});
            if(active && width>24)
                foreach(var side in new[]{HorizontalAlignment.Left,HorizontalAlignment.Right})
                    strip.Children.Add(new Border{Width=7,HorizontalAlignment=side,Background=accent,
                        Child=new Border{Width=2,Height=15,Background=ColorOf("#1C333B")}});
            Put(new Border{Width=Math.Max(1,displayWidth),Height=Row-4,CornerRadius=new(5),BorderBrush=accent,BorderThickness=new(active?2:1),
                Opacity=(rows[r].Hidden || c.LayerHidden)?.5:1,Background=ColorOf(c.Missing?"#883344":tint),
                Child=strip,ToolTip=label+"   "+Clock(c.At)+" – "+Clock(c.Until)+"\n"+
                (Locked(c)?"Unlock to edit":"S  Split   ·   Ctrl+D  Duplicate   ·   Delete  Remove"+
                    (sound?"   ·   M  Mute":""))+"\nRight-click for options"},start+trim,Ruler+r*Row+2);
        }
        foreach(var (index,x,y) in joins){
            var c=clips[index];
            bool applied=c.Transition!="None";
            var transition=new Button{
                Content=applied?"◩":"+",Width=22,Height=22,FontSize=15,Padding=new(0),Margin=new(0),
                Background=ColorOf(applied?"#9CEFD5":"#10212B"),Foreground=ColorOf(applied?"#10212B":"#C9FFEB"),
                ToolTip=(applied?$"{c.Transition}  ·  {c.TransitionSeconds:0.##} s":"Add transition")+"  ·  Ctrl+T"
            };
            transition.Click+=(_,_)=>EditTransition(index);
            Put(transition,x-11,y+10);
        }
        Put(ghost,ghostX,ghostY);
        snapLine.Height=Lane.Height-Ruler;
        Put(snapLine,X(snappedTime??0)-1,Ruler);
        Put(marquee,Canvas.GetLeft(marquee),Canvas.GetTop(marquee));
        var corner=new Border{Background=ColorOf("#182F3C"),Width=151,Height=Ruler,
            Child=new TextBlock{Text="TRACKS    ·    "+tracks.Count,FontSize=11,Foreground=ColorOf("#9EBAC5"),Margin=new(12,8,0,0)}};
        Labels.Children.Add(corner);
        Put(new Border{Width=Rail.ViewportWidth+10,Height=Ruler,Background=ColorOf("#10212B")},left,top);
        double unit=Math.Pow(10,Math.Floor(Math.Log10(96/Scale)));
        double step=new[]{1,2,5,10}.First(n=>n*unit*Scale>=96)*unit/5;
        for(long n=Math.Max(0,(long)(left/Scale/step)-5);X(n*step)<right+10;n++){
            double x=X(n*step);
            Put(new Border{Width=1,Height=n%5==0?13:6,Background=ColorOf("#7995A2")},x,top+(n%5==0?16:23));
            if(n%5==0)Put(new TextBlock{Text=n*step>=60?Clock(n*step):$"{n*step:0.###}s",Foreground=ColorOf("#BDCFDA"),FontSize=11},x+3,top+9);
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

    enum ActionMode {None,Seek,Move,Start,End,Marquee}
    ActionMode mode;
    double origin,ghostX,ghostY;
    Clip? pending;
    int Hit(Point p){
        if(p.Y<Rail.VerticalOffset+Ruler)return -1;
        int? track=RowAt(p.Y);
        return track is int id && p.X>=Pad?TimelineIndex.Hit(id,Seconds(p.X)):-1;
    }
    ActionMode Handle(Point p,int i){
        if(i<0)return p.Y<Rail.VerticalOffset+Ruler?ActionMode.Seek:ActionMode.Marquee;
        if(i==Index && selection.Count==1 && clips[i].Length*Scale>24){
            if(p.X-X(clips[i].At)<10)return ActionMode.Start;
            if(X(clips[i].Until)-p.X<10)return ActionMode.End;
        }
        return ActionMode.Move;
    }
    Clip? rangeAnchor;
    bool ExtendSelection(int i,ModifierKeys keys){
        if(i<0 || (keys & (ModifierKeys.Shift|ModifierKeys.Control))==0)return false;
        Pause();
        bool ctrl=keys.HasFlag(ModifierKeys.Control);
        if(keys.HasFlag(ModifierKeys.Shift) && Current is {} current){
            var anchor=rangeAnchor!=null && selection.Any(k=>ReferenceEquals(clips[k],rangeAnchor))?rangeAnchor:current;
            rangeAnchor=anchor;
            var hit=clips[i];
            if(anchor.Track==hit.Track){
                if(!ctrl)selection.Clear();
                double from=Math.Min(anchor.At,hit.At),to=Math.Max(anchor.At,hit.At);
                for(int j=0;j<clips.Count;j++){
                    var item=clips[j];
                    if(item.Track==hit.Track && item.At>=from && item.At<=to &&
                       (anchor.Kind is not ("Text" or "Caption") || hit.Kind is not ("Text" or "Caption") ||
                        item.Kind is "Text" or "Caption"))selection.Add(j);
                }
            }else selection.Add(i);
        }else{
            rangeAnchor=null;
            if(!selection.Add(i))selection.Remove(i);
        }
        Index=selection.Contains(i)?i:selection.FirstOrDefault(-1);
        DrawLane();UpdateInspector();UpdateCanvasTools();
        return true;
    }
    void BeginDrag(object sender,MouseButtonEventArgs e){
        Keyboard.Focus(Rail);
        Pause();
        var p=e.GetPosition(Lane);
        int i=Hit(p);
        origin=p.X;
        pending=null;
        if(ExtendSelection(i,Keyboard.Modifiers)){mode=ActionMode.None;e.Handled=true;return;}
        rangeAnchor=null;
        mode=Handle(p,i);
        if(mode==ActionMode.Marquee)boxOrigin=p;
        else if(i<0)SeekProject(Seconds(p.X));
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
        snappedTime=null;
        if(Snap.IsChecked!=true)return Frame(t);
        var edges=clips.Where((_,i)=>!selection.Contains(i)).SelectMany(c=>new[]{c.At,c.Until}).Append(0).Append(cursor);
        var best=edges.SelectMany(x=>new[]{(Time:x,Edge:x),(Time:x-width,Edge:x)}).MinBy(p=>Math.Abs(p.Time-t));
        if(Math.Abs(best.Time-t)*Scale>8)return Frame(t);
        snappedTime=best.Edge;
        return best.Time;
    }
    void SelectInBox(Rect bounds,bool extend){
        if(!extend)selection.Clear();
        var rows=Rows;
        for(int i=0;i<clips.Count;i++){
            var c=clips[i];
            var y=Ruler+Row*Array.FindIndex(rows,t=>t.Id==c.Track);
            if(bounds.IntersectsWith(new Rect(X(c.At),y+2,c.Length*Scale,Row-4)))selection.Add(i);
        }
        Index=selection.FirstOrDefault(-1);
        DrawLane();UpdateInspector();RefreshPreview(true);
        Status.Text=selection.Count+" selected";
    }
    void Drag(object sender,MouseEventArgs e){
        var p=e.GetPosition(Lane);
        if(!Lane.IsMouseCaptured){
            Lane.Cursor=Handle(p,Hit(p)) switch{ActionMode.Start or ActionMode.End=>Cursors.SizeWE,ActionMode.Move=>Cursors.Hand,_=>Cursors.Arrow};
            return;
        }
        if(mode==ActionMode.Seek){SeekProject(Seconds(p.X));return;}
        if(mode==ActionMode.Marquee){
            var bounds=new Rect(boxOrigin,p);
            if(bounds.Width<3 && bounds.Height<3 && !marquee.IsVisible)return;
            marquee.Visibility=Visibility.Visible;
            Canvas.SetLeft(marquee,bounds.Left);Canvas.SetTop(marquee,bounds.Top);
            marquee.Width=bounds.Width;marquee.Height=bounds.Height;
            var localPoint=e.GetPosition(Rail);
            if(localPoint.Y<Ruler || localPoint.Y>Rail.ViewportHeight-10)
                Rail.ScrollToVerticalOffset(Rail.VerticalOffset+(localPoint.Y<Ruler?-12:12));
            if(localPoint.X<15 || localPoint.X>Rail.ViewportWidth-15)
                Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset+(localPoint.X<15?-18:18));
            return;
        }
        if(Current is not Clip c)return;
        snapLine.Visibility=Visibility.Hidden;
        double delta=(p.X-origin)/Scale;
        if(Math.Abs(p.X-origin)<3 && RowAt(p.Y)==c.Track){pending=null;ghost.Visibility=Visibility.Hidden;return;}
        int track=RowAt(p.Y)??c.Track;
        if(mode==ActionMode.Start){
            var t=Math.Clamp(Magnet(c.At+delta),c.Kind=="Image"?0:Math.Max(0,c.At-c.Start/c.Speed),Math.Max(c.At,c.Until-1d/30));
            pending=c.Kind=="Image"?StillStart(c,t):c with{At=t,Start=Math.Max(0,c.Start+(t-c.At)*c.Speed)};
        }else if(mode==ActionMode.End){
            double end=c.Start+(Magnet(c.Until+delta)-c.At)*c.Speed;
            if(c.Graphic || c.Kind is "Image" or "Background")c=c with{Duration=Math.Max(c.Duration,end)};
            pending=c with{End=Math.Min(c.Duration,Math.Max(c.Start+c.Speed/30,end))};
        }else pending=c with{At=Math.Max(0,Magnet(c.At+delta,c.Length)),Track=track};
        ghostX=X(pending.At);
        ghostY=Ruler+Row*Array.FindIndex(Rows,t=>t.Id==pending.Track)+2;
        ghost.Width=Math.Max(1,pending.Length*Scale);ghost.Visibility=Visibility.Visible;
        Canvas.SetLeft(ghost,ghostX);Canvas.SetTop(ghost,ghostY);
        if(snappedTime is double edge && (Math.Abs(edge-pending.At)<Eps || Math.Abs(edge-pending.Until)<Eps)){
            Canvas.SetLeft(snapLine,X(edge)-1);
            snapLine.Visibility=Visibility.Visible;
        }
        Status.Text=$"{Clock(pending.At)} – {Clock(pending.Until)}   ·   {pending.Length:0.###} s   ·   {TrackBy(pending.Track).Name}";
        double local=e.GetPosition(Rail).X;
        if(local<15 || local>Rail.ViewportWidth-15)Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset+(local<15?-18:18));
    }
    void FinishDrag(object sender,MouseButtonEventArgs e){
        if(!Lane.IsMouseCaptured)return;
        var action=mode;
        bool boxed=marquee.IsVisible;
        Lane.ReleaseMouseCapture();
        if(action==ActionMode.Marquee){
            if(boxed)SelectInBox(new Rect(boxOrigin,e.GetPosition(Lane)),Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            else SeekProject(Seconds(boxOrigin.X));
            return;
        }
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

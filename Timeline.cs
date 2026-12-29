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
    const double Pad=10, Ruler=32;
    double Row=54;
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
    readonly Border ghost=new(){Background=ColorOf("#688BFAD9"),BorderBrush=Brushes.White,
        BorderThickness=new(2),CornerRadius=new(6),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    readonly Border marquee=new(){Background=ColorOf("#339CEFD5"),BorderBrush=ColorOf("#9CEFD5"),
        BorderThickness=new(1),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    readonly Border snapLine=new(){Width=2,Background=ColorOf("#FFCE79"),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    Point boxOrigin;
    double? snappedTime,zoomAnchor;
    SolidColorBrush LaneColor(string dark,string light)=>ColorOf(LightTheme?light:dark);
    TrackInfo[] drawnTracks=[];
    bool drawnLight;
    double drawnHeight;

    void SetTrackHeight(double height){
        double offset=Rail.VerticalOffset/Row;
        Row=height;DrawLane();Rail.ScrollToVerticalOffset(offset*Row);
    }

    void CheckTimeline105(Action<bool,string> check){
        var cue=new Clip("",2,false,0,2){Kind="Caption",Art=new ArtSpec("Beyond the ridge"),Track=1};
        ApplyProject([],[cue],[new(0,"Video"),new(1,"Captions"),new(-1,"Music")]);
        void Click(int row,string action){
            var header=(StackPanel)Labels.Children[row];
            var tools=(StackPanel)header.Children[1];
            var button=tools.Children.OfType<Button>().Single(b=>
                System.Windows.Automation.AutomationProperties.GetName(b)==action+" "+Rows[row].Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Click(0,"Lock");Click(0,"Hide");Click(2,"Mute");Click(1,"Solo");
        check(TrackBy(1) is {Locked:true,Hidden:true} && TrackBy(-1).Muted && TrackBy(0).Solo,"track header toggles");
        for(int i=0;i<4;i++)Undo(this,new());
        check(tracks.All(t=>!t.Hidden && !t.Locked && !t.Muted && !t.Solo),"undo track controls");
        foreach(double h in new[]{42,72,54}){
            SetTrackHeight(h);
            var header=Labels.Children[0];
            DrawLane();
            check(RowAt(Ruler+h/2)==1 && RowAt(Ruler+2.5*h)==-1 && Lane.Height==Ruler+3*h
                && header==Labels.Children[0],"track height, hit testing and header reuse "+h);
        }
    }

    void TrackHeaders(TrackInfo[] rows,double top){
        // Keep header buttons alive during scrolling, selection changes and waveform refresh.
        if(drawnHeight!=Row || drawnLight!=LightTheme || !drawnTracks.SequenceEqual(rows)){
            drawnHeight=Row;drawnLight=LightTheme;drawnTracks=rows;
            Labels.Children.Clear();
            Labels.Background=LaneColor("#171F2C","#F7F8FE");
            foreach(var track in rows)Labels.Children.Add(TrackHeader(track));
            var corner=new DockPanel{Width=151,Height=Ruler,Background=LaneColor("#111823","#F1F2FA")};
            var ink=LaneColor("#CAD7E5","#38495D");
            var heightLabel=Row switch{42=>"Compact",72=>"Tall",_=>"Normal"};
            var size=new Button{Content=new StackPanel{Orientation=Orientation.Horizontal,Children={
                new TextBlock{Text=heightLabel},new StudioIcon{Symbol="Down",Width=12,Height=12,Margin=new(2,0,0,0)}}},
                FontSize=11,Foreground=ink,Background=Brushes.Transparent,Margin=new(0,2,3,2),Padding=new(4,0,4,0),ToolTip="Change track height"};
            System.Windows.Automation.AutomationProperties.SetName(size,"Track height · "+heightLabel);
            size.Click+=(_,_)=>{
                var menu=new ContextMenu{PlacementTarget=size,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                foreach(var (title,height) in new[]{("Compact",42),("Normal",54),("Tall",72)}){
                    var item=new MenuItem{Header=title,IsChecked=Row==height};
                    item.Click+=(_,_)=>SetTrackHeight(height);
                    menu.Items.Add(item);
                }
                menu.IsOpen=true;
            };
            DockPanel.SetDock(size,Dock.Right);
            corner.Children.Add(size);
            corner.Children.Add(new TextBlock{Text="Tracks  "+tracks.Count,Foreground=ink,Margin=new(8,0,0,0),
                FontSize=12,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
            Labels.Children.Add(corner);
        }
        for(int r=0;r<rows.Length;r++)Canvas.SetTop(Labels.Children[r],Ruler+r*Row-top);
    }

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
            movingMarker=null;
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
        double tileWidth=Math.Round((Row-6)*16/9);
        if(poster!=null)strip.Background=new ImageBrush(poster){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
            Viewport=new Rect(-(trim%tileWidth),0,tileWidth,Row-6),Stretch=Stretch.UniformToFill};
    }
    void DrawLane(){
        Lane.Children.Clear();
        var rows=Rows;
        double left=Rail.HorizontalOffset,right=left+Rail.ViewportWidth,top=Rail.VerticalOffset;
        TrackHeaders(rows,top);
        ghost.Height=Row-4;
        head.Background=cap.Fill=LaneColor("#77F2C1","#4942CE");
        var ruler=LaneColor("#111823","#F1F2FA");
        var marks=LaneColor("#798EA3","#73839B");
        var numbers=LaneColor("#C5D2E2","#364559");
        Lane.Height=Ruler+Row*rows.Length;
        Lane.Width=Math.Max(Rail.ViewportWidth,X(Duration)+70);
        Total.Text=Clock(Duration);
        for(int r=0;r<rows.Length;r++){
            var track=rows[r];
            double y=Ruler+r*Row;
            Put(new Border{Width=Rail.ViewportWidth+20,Height=Row-4,Background=track.Id<0?LaneColor("#192D30","#E6F5F2"):LaneColor("#202B3A","#E2E6F4"),
                ToolTip="Drag to select clips  ·  Shift for range  ·  Ctrl to toggle  ·  Right-click for options",CornerRadius=new(6)},Math.Max(Pad,left-10),y+2);
            if(!TimelineIndex.Has(track.Id))
                Put(new TextBlock{Foreground=numbers,Text=track.Id<0?"Drop audio here":track.Id==0?"Import media or drop a clip here":"Drop a video or image here"},left+24,y+Row/2-9);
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
            if(c.Poster!=null && c.Kind!="Audio")PaintStrip(strip,c,trim);
            bool active=selection.Contains(i);
            if((width>=22 || active) && start+width<=right+11 && CanTransition(i))joins.Add((i,start+width,Ruler+r*Row));
            bool sound=c.Kind=="Audio" || (c.Kind=="Video" && c.Audio);
            if(sound && !c.Missing && width>6 && start+width>left)
                DrawWaveform(strip,c with{Start=c.Start+trim/Scale*c.Speed,End=c.Start+(trim+displayWidth)/Scale*c.Speed},
                    displayWidth,0,displayWidth);
            var color=c.LabelColor is { Length:7 } hex && hex[0]=='#' && hex.Skip(1).All(Uri.IsHexDigit)?ColorOf(hex):null;
            var accent=active?LaneColor("#77F2C1","#4942CE"):color??LaneColor("#445369","#A8B9CC");
            if(color!=null)strip.Children.Add(new Border{Height=5,VerticalAlignment=VerticalAlignment.Top,Background=color});
            string label=c.Graphic?$"{c.Name}   {c.Length:0.##}s":$"{(c.Muted?"Muted · ":"")}{c.Speed:0.#}×   {c.Length:0.##}s   {c.Name}";
            if(c.IsLocked)label="Locked · "+label;
            var tint=c.Kind switch{
                "Background"=>ColorOf(background),"Caption"=>LaneColor("#BDAAF4","#D6CCFF"),
                "Shape"=>LaneColor("#F9B68E","#FFDABA"),"Text"=>LaneColor("#8CC6FA","#BEE0FF"),
                "Audio"=>LaneColor("#113C33","#CEF1E9"),_=>LaneColor("#254558","#D7E5F4")};
            bool graphic=c.Graphic && !c.Missing;
            bool audio=c.Kind=="Audio" && !c.Missing;
            if(displayWidth>24){
                var text=graphic?(c.IsLocked?"Locked · ":"")+(c.Art?.Text is {Length:>0} words?words.ReplaceLineEndings(" "):c.Name):label;
                if(c.LinkId.HasValue)text="Linked · "+text;
                if(c.GroupId.HasValue)text="Group · "+text;
                strip.Children.Add(new TextBlock{Text=text,TextTrimming=TextTrimming.CharacterEllipsis,
                    TextAlignment=graphic?TextAlignment.Center:TextAlignment.Left,
                    Background=graphic || audio?Brushes.Transparent:ColorOf("#BF0A1019"),
                    Foreground=graphic?ColorOf("#1E1834"):audio?LaneColor("#DAFFF3","#10483A"):Brushes.White,
                    FontSize=graphic?12:11,FontWeight=graphic?FontWeights.SemiBold:FontWeights.Normal,
                    Padding=new(2,0,2,0),VerticalAlignment=graphic?VerticalAlignment.Center:VerticalAlignment.Bottom,Margin=new(active?8:3,0,active?8:3,1)});
            }
            if(active && width>24)
                foreach(var side in new[]{HorizontalAlignment.Left,HorizontalAlignment.Right})
                    strip.Children.Add(new Border{Width=7,HorizontalAlignment=side,Background=accent,
                        Child=new Border{Width=2,Height=15,Background=LaneColor("#1C333B","#FFFFFF")}});
            Put(new Border{Width=Math.Max(1,displayWidth),Height=Row-4,CornerRadius=new(5),BorderBrush=accent,BorderThickness=new(active?2:1),
                Opacity=(rows[r].Hidden || c.LayerHidden)?.5:1,Background=c.Missing?ColorOf("#883344"):tint,
                Child=strip,ToolTip=label+"   "+Clock(c.At)+" – "+Clock(c.Until)+"\n"+
                (Locked(c)?"Unlock to edit":"S  Split   ·   Ctrl+D  Duplicate   ·   Delete  Remove"+
                    (sound?"   ·   M  Mute":""))+"\nRight-click for options"},start+trim,Ruler+r*Row+2);
        }
        foreach(var (index,x,y) in joins){
            var c=clips[index];
            bool applied=c.Transition!="None";
            var transition=new Button{
                Content=applied?"◩":"+",Width=22,Height=22,FontSize=15,Padding=new(0),Margin=new(0),
                Background=applied?LaneColor("#9CEFD5","#4942CE"):ruler,Foreground=applied?LaneColor("#10212B","#FFFFFF"):numbers,
                ToolTip=(applied?$"{c.Transition}  ·  {c.TransitionSeconds:0.##} s":"Add transition")+"  ·  Ctrl+T"
            };
            transition.Click+=(_,_)=>EditTransition(index);
            Put(transition,x-11,y+Row/2-11);
        }
        Put(ghost,ghostX,ghostY);
        snapLine.Height=Lane.Height-Ruler;
        Put(snapLine,X(snappedTime??0)-1,Ruler);
        Put(marquee,Canvas.GetLeft(marquee),Canvas.GetTop(marquee));
        Put(new Border{Width=Rail.ViewportWidth+10,Height=Ruler,Background=ruler},left,top);
        double unit=Math.Pow(10,Math.Floor(Math.Log10(96/Scale)));
        double step=new[]{1,2,5,10}.First(n=>n*unit*Scale>=96)*unit/5;
        for(long n=Math.Max(0,(long)(left/Scale/step)-5);X(n*step)<right+10;n++){
            double x=X(n*step);
            Put(new Border{Width=1,Height=n%5==0?13:6,Background=marks},x,top+(n%5==0?16:23));
            if(n%5==0)Put(new TextBlock{Text=n*step>=60?Clock(n*step):$"{n*step:0.###}s",Foreground=numbers,FontSize=11},x+3,top+9);
        }
        DrawCacheBar(left,right,top);
        PaintMarkers(rows,left,right,top);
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

    enum ActionMode {None,Seek,Move,Start,End,Marquee,Marker}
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
            if(!selection.Add(i)){
                selection.Remove(i);
                if(!keys.HasFlag(ModifierKeys.Alt) && clips[i].GroupId is {} g)
                    selection.RemoveWhere(j=>clips[j].GroupId==g);
            }
        }
        if(!keys.HasFlag(ModifierKeys.Alt))ExpandGroupSelection();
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
            SelectMembership(i,Keyboard.Modifiers);
            if(selection.Count>1)mode=ActionMode.Move;
            DrawLane();UpdateInspector();
            if(mode==ActionMode.Move)SeekProject(Seconds(p.X));
            if(!CanEdit(false)){mode=ActionMode.None;return;}
        }
        Lane.CaptureMouse();e.Handled=true;
    }
    double Magnet(double t,double width=0){
        snappedTime=null;
        if(Snap.IsChecked!=true)return Frame(t);
        var edges=clips.Where((_,i)=>!selection.Contains(i)).SelectMany(c=>new[]{c.At,c.Until}).Append(0).Append(cursor)
            .Concat(AllMarkers().Where(m=>m.ClipIndex<0 || !selection.Contains(m.ClipIndex)).Select(m=>Frame(m.At)));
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
        ExpandGroupSelection();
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
        if(mode==ActionMode.Marker && movingMarker is {} marker){
            double at=MarkerDragTime(marker,p.X);
            Canvas.SetLeft(snapLine,X(at)-1);
            snapLine.Visibility=Visibility.Visible;
            Status.Text=marker.Data.Name+" · "+Clock(at);
            return;
        }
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
        var marker=movingMarker;
        bool boxed=marquee.IsVisible;
        Lane.ReleaseMouseCapture();
        if(action==ActionMode.Marker && marker!=null){
            EndMarkerDrag(marker,e.GetPosition(Lane).X);
            return;
        }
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
        if(SyncMoves(edits))Commit(edits,Index,true);
    }
}

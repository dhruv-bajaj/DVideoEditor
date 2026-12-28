using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Luma;

// Timeline marks store absolute project seconds. A clip mark stores a source timestamp,
// so changing its speed or trimming a few frames keeps it attached to the same content.
public sealed record EditMarker(double Time,string Name,string Color,string Description="",bool Done=false,bool Chapter=false);

public partial class Editor
{
    EditMarker[] timelineMarkers=[];
    sealed record Mark(int ClipIndex,int Slot,EditMarker Data,double At);
    Mark? movingMarker;
    static void ValidateMarkers(EditMarker[]? items,bool timeline){
        if(items==null)return;
        foreach(var m in items)
            if(m==null || !double.IsFinite(m.Time) || (timeline && (m.Time<0 || m.Time>MaxSeconds)) ||
               string.IsNullOrWhiteSpace(m.Name) || m.Name.Length>120 || m.Description is not {Length:<=2000} ||
               m.Color is not {Length:7} || m.Color[0]!='#' || !m.Color.Skip(1).All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid marker.");
    }

    static EditMarker[]? MarkersAtCut(Clip c,double sourceTime,bool right)=>
        c.Markers?.Where(m=>(m.Time>=sourceTime-Eps)==right).ToArray();
    static EditMarker[]? ReverseMarkers(Clip c)=>c.Markers?.Where(m=>InSource(c,m))
        .Select(m=>m with{Time=Math.Max(0,c.End-m.Time-c.Speed/30)}).ToArray();
    static EditMarker[]? RebaseStillMarkers(Clip c,double at)=>c.Markers?.Select(m=>
        m with{Time=m.Time-c.Start+(c.At-at)*c.Speed}).ToArray();
    static bool InSource(Clip c,EditMarker m)=>m.Time>=c.Start-Eps && m.Time<c.End-Eps;
    IEnumerable<Mark> AllMarkers(IEnumerable<int>? visible=null){
        for(int i=0;i<timelineMarkers.Length;i++){
            var m=timelineMarkers[i];
            yield return new(-1,i,m,m.Time);
        }
        foreach(int index in visible??Enumerable.Range(0,clips.Count)){
            var c=clips[index];
            if(c.Markers is not {} markers)continue;
            for(int i=0;i<markers.Length;i++){
                var m=markers[i];
                if(InSource(c,m))yield return new(index,i,m,c.At+Math.Max(0,(m.Time-c.Start)/c.Speed));
            }
        }
    }

    void WriteMarker(int index,int slot,EditMarker? value){
        Clip? old=index<0?null:clips[index];
        if(old!=null && Locked(old)){Status.Text="Unlock the clip or its track to change markers.";return;}
        var edits=(index<0?timelineMarkers:old!.Markers??[]).ToList();
        if(value==null)edits.RemoveAt(slot);
        else if(slot<0)edits.Add(value);
        else if(edits[slot]==value)return;
        else edits[slot]=value;
        Remember();
        if(old==null)timelineMarkers=edits.ToArray();
        else{
            var revised=old with{Markers=edits.Count==0?null:edits.ToArray()};
            clips[index]=revised;
            // Metadata-only edits during playback must not reopen a running decoder.
            if(layers.TryGetValue(old.Track,out var active) && ReferenceEquals(active.Clip,old))active.Clip=revised;
            if(upcoming.TryGetValue(old.Track,out var next) && ReferenceEquals(next.Clip,old))next.Clip=revised;
            if(ReferenceEquals(rangeAnchor,old))rangeAnchor=revised;
        }
        DrawLane();ProjectChanged();
        Status.Text=value==null?"Marker removed":value.Name+" · "+Clock(index<0?value.Time:old!.At+(value.Time-old.Start)/old.Speed);
    }
    void MarkSelectedClip(){
        if(Current==null){Status.Text="Select a clip under the playhead first.";return;}
        AddMarker(Index,cursor);
    }
    void AddMarker(int index,double time){
        if(Duration<=0){Status.Text="Add a clip before placing markers.";return;}
        double at=Math.Clamp(Frame(time),0,Duration);
        if(index>=0){
            var c=clips[index];
            if(time<c.At-Eps || time>=c.Until-Eps){Status.Text="Move the playhead inside the selected clip.";return;}
            at=Math.Clamp(at,c.At,Math.Max(c.At,c.Until-1d/30));
        }
        if(AllMarkers(index<0?Array.Empty<int>():[index]).Any(m=>m.ClipIndex==index && Math.Abs(m.At-at)<Eps)){
            Status.Text="There is already a marker here. Right-click it to edit.";return;
        }
        int count=index<0?timelineMarkers.Length:clips[index].Markers?.Length??0;
        double local=index<0?at:clips[index].Start+(at-clips[index].At)*clips[index].Speed;
        string label=index<0?"Marker":"Clip marker";
        WriteMarker(index,-1,new(local,$"{label} {count+1}",index<0?"#FFBB54":"#70BCFF"));
    }
    void JumpMarker(bool forward){
        var ordered=AllMarkers().Where(m=>m.At<=Duration+Eps).OrderBy(m=>m.At);
        var target=forward?ordered.FirstOrDefault(m=>Frame(m.At)>cursor+Eps):ordered.LastOrDefault(m=>Frame(m.At)<cursor-Eps);
        if(target==null){Status.Text=forward?"No later markers.":"No earlier markers.";return;}
        SeekMarker(target);
    }
    void SeekMarker(Mark mark){
        SeekProject(mark.At);
        if(mark.ClipIndex>=0){
            int row=Array.FindIndex(Rows,r=>r.Id==clips[mark.ClipIndex].Track);
            if(row*Row<Rail.VerticalOffset || (row+1)*Row+Ruler>Rail.VerticalOffset+Rail.ViewportHeight)
                Rail.ScrollToVerticalOffset(row*Row);
        }
        Status.Text=mark.Data.Name+" · "+Clock(mark.At);
    }
    double MarkerDragTime(Mark m,double x){
        double t=Frame(m.At+(x-origin)/Scale);
        if(m.ClipIndex<0)return Math.Clamp(t,0,Duration);
        var c=clips[m.ClipIndex];
        return Math.Clamp(t,c.At,Math.Max(c.At,c.Until-1d/30));
    }
    void EndMarkerDrag(Mark mark,double x){
        if(Math.Abs(x-origin)<3){SeekMarker(mark);return;}
        var at=MarkerDragTime(mark,x);
        var t=mark.ClipIndex<0?at:clips[mark.ClipIndex].Start+(at-clips[mark.ClipIndex].At)*clips[mark.ClipIndex].Speed;
        WriteMarker(mark.ClipIndex,mark.Slot,mark.Data with{Time=t});
    }

    void PaintMarkers(TrackInfo[] rows,double left,double right,double top){
        foreach(var m in AllMarkers(TimelineIndex.Visible(Seconds(left-10),Seconds(right+10)))){
            double x=X(m.At);
            if(x<left-10 || x>right+10 || m.At>Duration+Eps)continue;
            bool project=m.ClipIndex<0;
            double y=project?top+1:Ruler+Row*Array.FindIndex(rows,t=>t.Id==clips[m.ClipIndex].Track)+4;
            if(!project && (y<top+Ruler || y>top+Rail.ViewportHeight))continue;
            var data=m.Data;
            var badge=new Grid{Width=16,Height=15,Background=Brushes.Transparent,Cursor=Cursors.Hand,
                Opacity=data.Done?.65:1,ToolTip=$"{Clock(m.At)}   ·   {(project?"Timeline":"Clip")}   ·   {data.Name}"+
                    (data.Done?"   ✓":"")+(data.Chapter?"   ·   Chapter":"")+
                    (data.Description.Length>0?"\n"+data.Description:"")+"\nClick to jump · Drag to move · Right-click to edit"};
            badge.Children.Add(new Polygon{Fill=ColorOf(data.Color),Stroke=LaneColor("#101620","#333854"),StrokeThickness=1,
                Points=project?new(){new(1,0),new(15,0),new(15,9),new(8,15),new(1,9)}:
                    new(){new(8,0),new(15,7),new(8,14),new(1,7)}});
            if(data.Done)badge.Children.Add(new TextBlock{Text="✓",FontWeight=FontWeights.Bold,FontSize=10,
                Foreground=Brushes.Black,HorizontalAlignment=HorizontalAlignment.Center});
            badge.MouseLeftButtonDown+=(_,e)=>{
                e.Handled=true;
                if(Lane.IsMouseCaptured)return;
                Pause();Keyboard.Focus(Rail);
                if(e.ClickCount==2){EditMark(m);return;}
                origin=e.GetPosition(Lane).X;
                movingMarker=m;mode=ActionMode.Marker;Lane.CaptureMouse();
            };
            badge.MouseRightButtonUp+=(_,e)=>{
                e.Handled=true;
                Pause();
                bool unlocked=project || !Locked(clips[m.ClipIndex]);
                var menu=new ContextMenu{Placement=PlacementMode.MousePoint,PlacementTarget=Lane};
                MarkerItem(menu,"Jump to marker","",()=>SeekMarker(m));
                MarkerItem(menu,"Edit marker…","",()=>EditMark(m),unlocked);
                MarkerItem(menu,data.Done?"Mark incomplete":"Mark complete","",()=>WriteMarker(m.ClipIndex,m.Slot,data with{Done=!data.Done}),unlocked);
                MarkerItem(menu,"Delete marker","",()=>WriteMarker(m.ClipIndex,m.Slot,null),unlocked);
                menu.IsOpen=true;
            };
            Put(badge,x-8,y);
        }
    }
    static void MarkerItem(ContextMenu menu,string label,string shortcut,Action action,bool enabled=true){
        var item=new MenuItem{Header=label,InputGestureText=shortcut,IsEnabled=enabled};
        item.Click+=(_,_)=>action();menu.Items.Add(item);
    }
    void MarkerMenu(object sender,RoutedEventArgs e){
        var menu=new ContextMenu{PlacementTarget=(Button)sender,Placement=PlacementMode.Bottom};
        MarkerItem(menu,"Add timeline marker","B",()=>AddMarker(-1,cursor),Duration>0);
        MarkerItem(menu,"Add clip marker","Shift+B",MarkSelectedClip,Current is {} c && !Locked(c));
        MarkerItem(menu,"Find and edit markers…","Ctrl+Shift+B",ShowMarkers);
        menu.Items.Add(new Separator());
        MarkerItem(menu,"Previous marker","[",()=>JumpMarker(false));
        MarkerItem(menu,"Next marker","]",()=>JumpMarker(true));
        MarkerItem(menu,"Copy chapters","",()=>CopyChapters(this));
        menu.IsOpen=true;
    }
}

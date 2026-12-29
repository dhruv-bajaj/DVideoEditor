using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Luma;

public partial class Editor
{
    readonly List<Clip> assets=new();
    record HistoryEntry(string Name,string Color,Clip[] Media,Clip[] Sequence,int Selected,double Time,
        TrackInfo[] Tracks,int[] Selection,int Width,int Height,EditMarker[] Markers);
    readonly List<HistoryEntry> undoHistory=new(), redoHistory=new();
    bool restoring;

    HistoryEntry HistoryEntryNow()=>new(projectName,background,assets.ToArray(),clips.ToArray(),Index,cursor,
        tracks.ToArray(),selection.ToArray(),projectWidth,projectHeight,timelineMarkers);

    void Remember(){
        if(restoring)return;
        if(undoHistory.Count>=100)undoHistory.RemoveAt(0);
        undoHistory.Add(HistoryEntryNow());
        redoHistory.Clear();
    }

    void Undo(object sender,RoutedEventArgs e)=>Travel(undoHistory,redoHistory,"Undone");
    void Redo(object sender,RoutedEventArgs e)=>Travel(redoHistory,undoHistory,"Redone");
    void Travel(List<HistoryEntry> from,List<HistoryEntry> to,string status){
        if(from.Count==0){Status.Text="No more edits in this direction";return;}
        to.Add(HistoryEntryNow());
        var state=from[^1];
        from.RemoveAt(from.Count-1);
        projectName=state.Name;
        background=state.Color;
        projectWidth=state.Width;
        projectHeight=state.Height;
        timelineMarkers=state.Markers;
        RestoreEditor(state.Media,state.Sequence,state.Selected,state.Time,state.Tracks,state.Selection);
        if(!testing)ProjectChanged();
        Status.Text=status;
    }
    void ApplyProject(List<Clip> media,List<Clip> timeline,List<TrackInfo>? savedTracks=null,EditMarker[]? savedMarkers=null){
        if(performanceReady){StopProxies();ResetSection();}
        timelineMarkers=savedMarkers??[];
        copied=[];
        undoHistory.Clear();
        redoHistory.Clear();
        SearchBox.Clear();
        FilterBox.SelectedIndex=0;
        int first=timeline.FindIndex(c=>c.Track==0 && c.At==0);
        if(first<0)first=timeline.FindIndex(c=>c.At==0);
        RestoreEditor(media.ToArray(),timeline.ToArray(),first,0,
            savedTracks?.ToArray()??[new(0,"Main video")],first<0?[]:[first]);
        Zoom.Value=0;
        Rail.ScrollToLeftEnd();
        if(performanceReady){RenderCacheChanged();QueueAutoProxies();}
    }
    void RestoreEditor(Clip[] media,Clip[] sequence,int index,double time,TrackInfo[] savedTracks,int[] selected){
        restoring=true;
        try{
            Select(-1);
            selection.Clear();
            assets.Clear();
            assets.AddRange(media);
            clips.Clear();
            tracks.Clear();
            tracks.AddRange(savedTracks);
            foreach(var c in sequence)clips.Add(c);
            UpdateStage();
            RefreshMedia();
            if(index>=0 && index<clips.Count)Select(index,time-clips[index].At);
            cursor=time;
            selection.Clear();
            selection.UnionWith(selected.Where(i=>i>=0 && i<clips.Count));
            DrawLane();
            UpdateInspector();
            RefreshPreview(true);
        }finally{restoring=false;}
    }
    void UpdateStage(){
        Stage.Width=projectWidth;
        Stage.Height=projectHeight;
        CanvasRatio.Content=CanvasRatioLabel(projectWidth,projectHeight);
        CanvasRatio.ToolTip=$"Resize canvas · {projectWidth} × {projectHeight}";
        Stage.Background=ColorOf(background);
        ProjectName.Text=projectName;
        Title=$"{projectName} — DVideoEditor R{InstalledRelease}";
        SizeStage();
        DrawLane();
    }
    Clip BlankScene()=>new("",5,false,0,5){Kind="Background",DisplayName="Background"};
}

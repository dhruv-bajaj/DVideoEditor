using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Luma;

public partial class Editor
{
    readonly List<Clip> assets=new();
    record HistoryEntry(string Name,string Color,Clip[] Media,Clip[] Sequence,int Selected,double Time);
    readonly List<HistoryEntry> undoHistory=new(), redoHistory=new();
    bool restoring;

    HistoryEntry HistoryEntryNow()=>new(projectName,background,assets.ToArray(),clips.ToArray(),Index,sourceTime);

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
        RestoreEditor(state.Media,state.Sequence,state.Selected,state.Time);
        if(!testing)ProjectChanged();
        Status.Text=status;
    }
    void ApplyProject(List<Clip> media,List<Clip> timeline){
        undoHistory.Clear();
        redoHistory.Clear();
        SearchBox.Clear();
        FilterBox.SelectedIndex=0;
        RestoreEditor(media.ToArray(),timeline.ToArray(),timeline.Count==0?-1:0,0);
        Zoom.Value=0;
        Rail.ScrollToLeftEnd();
    }
    void RestoreEditor(Clip[] media,Clip[] sequence,int index,double time){
        restoring=true;
        try{
            Select(-1);
            assets.Clear();
            assets.AddRange(media);
            clips.Clear();
            foreach(var c in sequence)clips.Add(c);
            UpdateStage();
            RefreshMedia();
            if(index>=0 && index<clips.Count)Select(index,time-clips[index].Start);
        }finally{restoring=false;}
    }
    void UpdateStage(){
        Stage.Width=projectWidth;
        Stage.Height=projectHeight;
        Stage.Background=ColorOf(background);
        ProjectName.Text=projectName;
        Title=$"{projectName} — Luma Studio R1";
        DrawLane();
    }
    Clip BlankScene()=>new("",5,false,0,5){Kind="Background",DisplayName="Background"};
}

using System;
using System.Linq;
using System.Text.Json;

namespace Luma;
public partial class Editor
{
    void CheckMarkers11(Action<bool,string> check){
        var sample=BlankScene() with{Duration=60,End=60};
        ApplyProject([],[sample]);
        Select(0,6);
        StartPlayback();
        AddMarker(-1,5);
        MarkSelectedClip();
        check(playing && playbackClock.IsRunning,"both marker types keep playback running");
        Pause();
        check(AllMarkers().Count()==2 && clips[0].Markers?[0].Time==6,"timeline and clip marker creation");
        WriteMarker(-1,0,new(5,"First topic","#CE9A50","Description",Done:true,Chapter:true));
        WriteMarker(0,0,new(6,"Second topic","#8B84F1",Chapter:true));
        check(ChapterText()=="00:00 Intro"+Environment.NewLine+"00:05 First topic"+Environment.NewLine+"00:06 Second topic","copyable marker chapters");
        var options=new JsonSerializerOptions{IgnoreReadOnlyProperties=true};
        var doc=JsonSerializer.Deserialize<SavedProject>(JsonSerializer.Serialize(Snapshot(),options))!;
        ValidateTracks(doc);
        check(doc.Markers![0]==timelineMarkers[0] && doc.Timeline[0].Markers![0]==clips[0].Markers![0],"markers save and restore");
        Split(this,new());
        check(clips.Count==2 && clips[0].Markers!.Length==0 && clips[1].Markers![0].Time==6 && AllMarkers().Count()==2,"marker at split belongs to right clip");
        Replace(clips[1] with{At=10});
        check(AllMarkers().Select(m=>m.At).SequenceEqual(new double[]{5,10}),"only clip marker moves");
        SeekProject(0);JumpMarker(true);check(cursor==5,"next timeline marker");
        JumpMarker(true);check(cursor==10,"next clip marker");
        JumpMarker(false);check(cursor==5,"previous marker");
        bool? snap=Snap.IsChecked;
        Snap.IsChecked=true;SeekProject(0);
        check(Magnet(5.01)==5,"snap to timeline marker");
        Snap.IsChecked=snap;snappedTime=null;
        WriteMarker(1,0,null);check(AllMarkers().Count()==1,"delete clip marker");
        Undo(this,new());check(AllMarkers().Count()==2,"undo marker delete");
        Redo(this,new());check(AllMarkers().Count()==1,"redo marker delete");
        ApplyProject([],[sample with{Start=2,At=1,End=12,Speed=2,Markers=[new(6,"Cue","#FFAA22")]}]);
        Select(0);
        var cue=AllMarkers().Single();
        check(cue.At==3,"source marker follows trim and playback speed");
        origin=X(cue.At);
        EndMarkerDrag(cue,X(5));
        check(AllMarkers().Single().At==5 && clips[0].Markers![0].Time==10,"marker drag maps to source time");
        Replace(clips[0] with{End=9});
        check(!AllMarkers().Any(),"trim hides markers outside the cut");
        Undo(this,new());
        check(AllMarkers().Single().At==5,"restoring a cut restores its marker");
        ApplyProject([],[BlankScene()]);
        check(!AllMarkers().Any(),"new project clears markers");
    }
}

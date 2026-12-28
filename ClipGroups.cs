using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace Luma;
public partial class Editor
{
    // A group is a joint selection. A link synchronizes timing without coupling style edits.
    void SetAssociation(bool link,bool remove){
        if(!CanEdit(false))return;
        Guid? Id(Clip c)=>link?c.LinkId:c.GroupId;
        var joined=selection.Select(i=>Id(clips[i])).OfType<Guid>().ToHashSet();
        var members=Enumerable.Range(0,clips.Count)
            .Where(i=>Id(clips[i]) is {} id && joined.Contains(id)).ToHashSet();
        if(!remove)members.UnionWith(selection);
        if(members.Count<(remove?1:2)){Status.Text=remove?"Select an associated clip first":"Select at least two clips";return;}
        if(members.Any(i=>Locked(clips[i]))){Status.Text="Unlock all members first";return;}
        Guid? value=remove?null:Guid.NewGuid();
        Pause();Remember();
        foreach(int i in members)clips[i]=link?clips[i] with{LinkId=value}:clips[i] with{GroupId=value};
        if(!link && !remove)selection.UnionWith(members);
        TrackChanged();
        Status.Text=remove?(link?"Clips unlinked":"Group removed"):
            link?"Linked · drag a clip to move its partners in time":"Grouped · Alt+click a timeline clip to edit it alone";
    }

    void ExpandGroupSelection(){
        var groups=selection.Select(i=>clips[i].GroupId).OfType<Guid>().ToHashSet();
        if(groups.Count==0)return;
        for(int i=0;i<clips.Count;i++)if(clips[i].GroupId is {} id && groups.Contains(id))selection.Add(i);
    }
    void SelectMembership(int hit,ModifierKeys keys){
        if(keys.HasFlag(ModifierKeys.Alt) || !selection.Contains(hit))selection.Clear();
        selection.Add(hit);Index=hit;
        if(!keys.HasFlag(ModifierKeys.Alt))ExpandGroupSelection();
    }

    // Collect displacements before mutating partners, including ripple and gap edits.
    // A trim changes its in point independently of the other linked sources.
    bool SyncMoves(List<Clip> edits,int ignore=-1,IList<Clip>? original=null){
        original??=clips;
        var offsets=new Dictionary<Guid,double>();
        for(int i=0;i<edits.Count;i++){
            if(i==ignore || original[i].LinkId is not Guid id)continue;
            double delta=edits[i].At-original[i].At;
            if(Math.Abs(delta)<=Eps)continue;
            if(offsets.TryGetValue(id,out var old) && Math.Abs(old-delta)>Eps){
                Status.Text="The edit would break sync. Unlink the clips first.";return false;
            }
            offsets[id]=delta;
        }
        if(offsets.Count==0)return true;
        for(int i=0;i<edits.Count;i++){
            if(i==ignore || original[i].LinkId is not Guid id || !offsets.TryGetValue(id,out double delta))continue;
            double at=original[i].At+delta;
            if(at< -Eps){Status.Text="Linked clips cannot move before the start.";return false;}
            if(Math.Abs(edits[i].At-at)>Eps)edits[i]=edits[i] with{At=Math.Max(0,at)};
        }
        return true;
    }

    // Cloning a sequence keeps its internal relationships independent of the original.
    static Clip[] IndependentCopies(IEnumerable<Clip> source){
        var items=source.ToArray();
        var groups=items.Select(c=>c.GroupId).OfType<Guid>().GroupBy(id=>id)
            .Where(g=>g.Count()>1).ToDictionary(g=>g.Key,_=>Guid.NewGuid());
        var links=items.Select(c=>c.LinkId).OfType<Guid>().GroupBy(id=>id)
            .Where(g=>g.Count()>1).ToDictionary(g=>g.Key,_=>Guid.NewGuid());
        return items.Select(c=>c with{
            GroupId=c.GroupId is {} g && groups.TryGetValue(g,out var group)?group:null,
            LinkId=c.LinkId is {} l && links.TryGetValue(l,out var link)?link:null
        }).ToArray();
    }
    void DuplicateSelection(){
        if(!CanEdit(false))return;
        var previous=copied;
        try{
            copied=selection.Select(i=>clips[i]).OrderBy(c=>c.At).ToArray();
            var lanes=copied.Select(c=>c.Track).ToHashSet();
            Paste(clips.Where(c=>lanes.Contains(c.Track)).Max(c=>c.Until));
        }finally{copied=previous;}
    }
    void DuplicateTrack(TrackInfo track){
        if(tracks.Count>=20){Status.Text="20 track limit";return;}
        if(!tracks.Contains(track))return;
        var sequence=IndependentCopies(clips.Where(c=>c.Track==track.Id));
        Pause();Remember();
        int id=NewTrack(track.Id<0);
        tracks[^1]=track with{Id=id,Name=track.Name+" copy",Locked=false,Solo=false};
        int start=clips.Count;
        foreach(var c in sequence)clips.Add(c with{Track=id,Id=c.SourceFile?c.Id:Guid.NewGuid().ToString("N")});
        SelectTrackClips(id);ProjectChanged();
        if(id<0)Rail.ScrollToBottom();else Rail.ScrollToTop();
        Status.Text=$"Duplicated {track.Name} · {clips.Count-start} clips";
    }

    // The clicked member anchors a group drag on the canvas. Audio links affect time only.
    IEnumerable<int> VisualPartners(Clip anchor){
        if(anchor.GroupId is not Guid g)return [];
        return Enumerable.Range(0,clips.Count).Where(i=>i!=Index && clips[i].GroupId==g &&
            clips[i].Kind is not ("Audio" or "Background"));
    }
    bool CanMoveTogether(Clip anchor)=>!VisualPartners(anchor).Any(i=>
        Locked(clips[i]) || clips[i].PositionLocked || clips[i].LayerHidden || TrackBy(clips[i].Track).Hidden);
    TransformSpec TranslatePartner(int i,Clip anchor,TransformSpec next){
        var before=anchor.Bounds(projectWidth,projectHeight);
        var b=clips[i].Bounds(projectWidth,projectHeight);
        return b with{X=b.X+(next.X-before.X),Y=b.Y+(next.Y-before.Y)};
    }
    void MoveVisualGroup(Clip anchor,TransformSpec next){
        if(!CanMoveTogether(anchor)){Status.Text="Show and unlock all grouped layers to move them.";return;}
        Pause();Remember();
        foreach(int i in VisualPartners(anchor))clips[i]=clips[i] with{Box=TranslatePartner(i,anchor,next)};
        clips[Index]=anchor with{Box=next};
        TrackChanged();
    }
}

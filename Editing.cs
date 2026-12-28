using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Globalization;

namespace Luma;
public partial class Editor
{
    const double Eps=.000001;
    static double Frame(double t)=>Math.Round(t*30,MidpointRounding.AwayFromZero)/30;
    double Duration=>TimelineIndex.Duration;
    TrackInfo TrackBy(int id)=>tracks.First(t=>t.Id==id);
    bool Compatible(Clip c,int id){
        if(c.Kind=="Audio")return id<0;
        if(id<0)return false;
        if(c.Kind=="Caption")return id>0 && !clips.Any(x=>x.Track==id && x.Kind!="Caption");
        return !clips.Any(x=>x.Track==id && x.Kind=="Caption");
    }
    bool Locked(Clip c)=>c.IsLocked || TrackBy(c.Track).Locked;
    static bool Valid(IEnumerable<Clip> sequence){
        foreach(var group in sequence.GroupBy(c=>c.Track)){
            double end=0;
            foreach(var c in group.OrderBy(c=>c.At)){
                if(!double.IsFinite(c.Until) || c.At<0 || c.At<end-Eps || c.Start<0 ||
                   c.End>c.Duration+Eps || c.Length<1d/30-Eps)return false;
                end=c.Until;
            }
        }
        return true;
    }
    bool Commit(List<Clip> edits,int active,bool multi=false){
        if(edits.Any(c=>c.Until>MaxSeconds+Eps)){Status.Text="Projects can be up to four hours long";return false;}
        if(clips.Any(c=>Locked(c) && !edits.Contains(c))){Status.Text="Unlock the affected clip or track first";return false;}
        if(!Valid(edits)){Status.Text="Check source bounds and same-track overlaps.";return false;}
        Remember();
        Pause();
        var group=selection.ToArray();
        clips.Clear();
        foreach(var c in edits)clips.Add(c);
        Select(active);
        if(multi){selection.UnionWith(group);DrawLane();UpdateInspector();}
        ProjectChanged();
        Status.Text="Edit applied";
        return true;
    }
    bool CanEdit(bool single=true){
        if(Current==null || selection.Count==0){Status.Text="Select a clip first";return false;}
        if(selection.Any(i=>Locked(clips[i]))){Status.Text="Unlock the clip or track before editing";return false;}
        if(single && selection.Count>1){Status.Text="Select just one clip";return false;}
        return true;
    }
    bool Replace(Clip next){
        if(!CanEdit() || Current is not Clip old)return false;
        var edits=clips.ToList();
        if(Ripple.IsChecked==true && old.Track==0 && !(old.Kind=="Image" && old.At!=next.At && Math.Abs(old.Until-next.Until)<Eps)){
            double delta=next.Length-old.Length;
            if(next.Start!=old.Start && next.At!=old.At)next=next with{At=old.At};
            for(int i=0;i<edits.Count;i++)
                if(edits[i].Track==0 && edits[i].At>=old.Until-Eps)
                    edits[i]=edits[i] with{At=edits[i].At+delta};
        }
        edits[Index]=next;
        if(!SyncMoves(edits,old.Start!=next.Start?Index:-1))return false;
        return Commit(edits,Index);
    }
    void Remove(object sender,RoutedEventArgs e)=>DeleteSelection(Ripple.IsChecked==true);
    void DeleteSelection(bool ripple,bool allTracks=false){
        if(!CanEdit(false))return;
        var edits=new List<Clip>();
        for(int i=0;i<clips.Count;i++){
            if(selection.Contains(i))continue;
            var c=clips[i];
            double shift=ripple && (allTracks || c.Track==0)?
                selection.Select(k=>clips[k]).Where(x=>x.Track==c.Track && x.Until<=c.At+Eps).Sum(x=>x.Length):0;
            edits.Add(c with{At=Math.Max(0,c.At-shift)});
        }
        if(ripple && !SyncMoves(edits,original:clips.Where((_,i)=>!selection.Contains(i)).ToList()))return;
        Commit(edits,-1);
    }
    void Duplicate(object sender,RoutedEventArgs e){
        if(selection.Count>1){DuplicateSelection();return;}
        if(!CanEdit() || Current is not Clip c)return;
        var copy=c with{At=c.Until,GroupId=null,LinkId=null};
        foreach(var x in clips.Where(x=>x.Track==c.Track && x.At>=c.Until-Eps).OrderBy(x=>x.At)){
            if(x.At>=copy.Until-Eps)break;
            copy=copy with{At=x.Until};
        }
        Commit([..clips,copy],clips.Count);
    }
    void Split(object sender,RoutedEventArgs e){
        if(!CanEdit() || Current is not Clip c)return;
        double at=Frame(cursor);
        if(at-c.At<1d/30-Eps || c.Until-at<1d/30-Eps){Status.Text="Place the playhead inside the selected clip";return;}
        double t=c.Start+(at-c.At)*c.Speed;
        var edits=clips.ToList();
        edits[Index]=c with{End=t,Transition="None",FadeOut=0,Exit="None",Markers=MarkersAtCut(c,t,false)};
        edits.Insert(Index+1,c with{Start=t,At=at,FadeIn=0,Enter="None",Markers=MarkersAtCut(c,t,true)});
        // A live audio split only changes the edit list. Keep the clock and decoder running.
        if(playing && c.Kind=="Audio" && Valid(edits)){
            Remember();
            clips[Index]=edits[Index];
            clips.Insert(Index+1,edits[Index+1]);
            if(layers.TryGetValue(c.Track,out var layer) && ReferenceEquals(layer.Clip,c))
                layer.Clip=clips[cursor<at?Index:Index+1];
            Index++;
            selection.Clear();selection.Add(Index);
            DrawLane();UpdateInspector();ProjectChanged();
            Status.Text="Audio split";
            return;
        }
        Commit(edits,Index+1);
    }
    void TrimStart(object sender,RoutedEventArgs e){
        if(Current is {Kind:"Image"} still && cursor<still.Until){Replace(StillStart(still,Frame(cursor)));return;}
        if(Current is Clip c)Replace(c with{At=Frame(cursor),Start=c.Start+(Frame(cursor)-c.At)*c.Speed});
    }
    void TrimEnd(object sender,RoutedEventArgs e){
        if(Current is {Kind:"Image"}){ImageEnd(Frame(cursor));return;}
        if(Current is Clip c)Replace(c with{End=c.Start+(Frame(cursor)-c.At)*c.Speed});
    }
    void Reset(object sender,RoutedEventArgs e){
        if(Current is Clip c)Replace(c with{At=Math.Max(0,c.At-c.Start/c.Speed),Start=0,End=c.Duration});
    }
    void MuteClip(object sender,RoutedEventArgs e){
        ToggleMute();
    }
    static string Sec(double s)=>s.ToString("0.######",CultureInfo.InvariantCulture);
    void UpdateInspector(){
        UpdateTitles();
        var c=Current;
        StudioInspector(c);
        ReplaceButton.Visibility=c is {Slot.Length:>0}?Visibility.Visible:Visibility.Collapsed;
        MotionButton.Visibility=CanAnimate(c)?Visibility.Visible:Visibility.Collapsed;
        ReplaceButton.IsEnabled=c!=null && !Locked(c) && selection.Count==1;
        MotionButton.IsEnabled=ReplaceButton.IsEnabled || (TextSelection && selection.All(i=>!Locked(clips[i])));
        MotionButton.Content=c?.Animation!=null?"Text animation…":c!=null && (c.Enter!="None" || c.Exit!="None")?$"{c.Enter} → {c.Exit}…":"Animate…";
        Caption.Text=selection.Count>1?$"{selection.Count} clips selected":c?.Name??"Preview";
        Place.Text=c==null?"":Sec(c.At);
        Span.Text=c==null?"":Sec(c.Length);
        InBox.Text=c==null?"":Sec(c.Start);
        OutBox.Text=c==null?"":Sec(c.End);
        Rate.SelectedIndex=c?.Speed switch{.5=>0,1.5=>2,2=>3,_=>1};
        Rate.IsEnabled=InBox.IsEnabled=OutBox.IsEnabled=c?.Kind is "Video" or "Audio";
        MixButton.IsEnabled=ClipSound.IsEnabled=c!=null && HasSound(c) && !Locked(c);
        ClipSound.Content=c?.Muted==true?"Unmute clip":"Mute clip";
    }
    void ApplyTiming(object sender,RoutedEventArgs e){
        if(!CanEdit() || Current is not Clip c)return;
        static double Parse(TextBox box,double original){
            if(box.Text==Sec(original))return original;
            double n=0;
            foreach(var part in box.Text.Split(':'))n=n*60+double.Parse(part,NumberStyles.Float,CultureInfo.InvariantCulture);
            if(n<0 || !double.IsFinite(n))throw new FormatException();
            return Frame(n);
        }
        try{
            double speed=Rate.IsEnabled?new[]{.5,1,1.5,2}[Rate.SelectedIndex]:1;
            double start=Parse(InBox,c.Start),end=Parse(OutBox,c.End);
            if(Span.Text!=Sec(c.Length))end=start+Parse(Span,c.Length)*speed;
            Replace(c with{At=Parse(Place,c.At),Start=start,End=end,Speed=speed,
                Duration=c.Graphic || c.Kind is "Image" or "Background"?Math.Max(c.Duration,end):c.Duration});
        }catch(FormatException){Status.Text="Enter positive seconds or mm:ss.fff";}
    }
    void Swap(int direction){
        if(!CanEdit() || Current is not Clip c)return;
        var ordered=clips.Where(x=>x.Track==c.Track).OrderBy(x=>x.At).ToList();
        int k=ordered.IndexOf(c)+direction;
        if(k<0 || k>=ordered.Count)return;
        var other=ordered[k];
        var edits=clips.ToList();
        edits[Index]=c with{At=direction<0?other.At:other.Until-c.Length};
        edits[clips.IndexOf(other)]=other with{At=direction<0?c.Until-other.Length:c.At};
        if(SyncMoves(edits))Commit(edits,Index);
    }
    void LeftClip(object sender,RoutedEventArgs e)=>Swap(-1);
    void RightClip(object sender,RoutedEventArgs e)=>Swap(1);
    void PreviousFrame(object s,RoutedEventArgs e)=>SeekProject(cursor-1d/30);
    void NextFrame(object s,RoutedEventArgs e)=>SeekProject(cursor+1d/30);
}

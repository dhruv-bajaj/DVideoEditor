using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Luma;

public partial class Editor
{
    async Task<Clip?> PickBackdropMedia(bool video){
        var owner=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.IsActive)??this;
        var pick=new OpenFileDialog{
            Title=video?"Choose a background video":"Choose a background image",
            Filter=(video?"Video|*.mp4;*.mov;*.m4v;*.wmv;*.avi;*.mkv;*.webm":"Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp")+"|All files|*.*"
        };
        if(pick.ShowDialog(owner)!=true)return null;
        using var stop=new CancellationTokenSource();
        void ClosedDialog(object? sender,EventArgs args)=>stop.Cancel();
        owner.Closed+=ClosedDialog;
        try{
            CheckSize(pick.FileName);
            var asset=assets.FirstOrDefault(a=>string.Equals(a.FilePath,pick.FileName,StringComparison.OrdinalIgnoreCase));
            if(asset?.Missing==true)throw new IOException("Relink this file in Media before using it as a background.");
            asset??=await Engine.Probe(pick.FileName,stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if(asset.Kind!=(video?"Video":"Image"))throw new IOException(video?"Choose a video file.":"Choose an image file.");
            return asset;
        }catch(OperationCanceledException){return null;}
        catch(Exception ex){
            if(owner.IsVisible)MessageBox.Show(owner,ex.Message.Split('\n')[0],"Cannot use this background");
            return null;
        }finally{owner.Closed-=ClosedDialog;}
    }

    string BackdropError="";
    bool PrepareBackdrops(List<Clip> edits,List<int> targets,Clip media,out List<TrackInfo> addedTracks){
        addedTracks=[];
        BackdropError="";
        bool Reject(string reason){BackdropError=reason;return false;}
        if(targets.Count==0 || targets.Any(i=>i<0 || i>=edits.Count))return Reject("Select a video or photo first.");
        if(media.Missing || media.Kind is not ("Image" or "Video") || !double.IsFinite(media.Duration) || media.Duration<1d/30-Eps)
            return Reject("Choose a usable background image or video.");
        // Overlapping selections share a single backdrop beneath the lowest selected
        // layer. A second opaque backdrop would obscure part of the selection.
        var ranges=new List<(double start,double stop,int rank)>();
        foreach(var clip in targets.Distinct().Select(i=>edits[i]).OrderBy(c=>c.At)){
            if(clip.Kind is not ("Video" or "Image") || !double.IsFinite(clip.Until) || clip.At<0 ||
                clip.Length<1d/30-Eps || clip.Until>MaxSeconds+Eps || clip.ZOrder==int.MinValue)
                return Reject("Check the selected clips and their layer order.");
            if(ranges.Count>0 && clip.At<ranges[^1].stop-Eps){
                var last=ranges[^1];
                ranges[^1]=(last.start,Math.Max(last.stop,clip.Until),Math.Min(last.rank,clip.ZOrder-1));
            }else ranges.Add((clip.At,clip.Until,clip.ZOrder-1));
        }
        bool Available(TrackInfo t)=>t.Id>0 && !t.Locked && !t.Hidden &&
            !edits.Any(c=>c.Track==t.Id && (c.Kind=="Caption" || ranges.Any(r=>c.At<r.stop-Eps && c.Until>r.start+Eps)));
        var lane=tracks.FirstOrDefault(t=>t.Name=="Backdrop" && Available(t));
        if(lane==null && tracks.Count>=20)lane=tracks.FirstOrDefault(Available);
        if(lane==null && tracks.Count>=20)return Reject("Free an overlay track to add this background. Projects support 20 tracks.");
        int id=lane?.Id??tracks.Select(t=>t.Id).DefaultIfEmpty(0).Max()+1;
        var insert=new List<Clip>();
        foreach(var (start,stop,rank) in ranges){
            double at=start;
            while(stop-at>Eps){
                double left=stop-at;
                double length=media.Kind=="Image"?left:Math.Min(media.Duration,left);
                // Borrow a frame from the preceding repetition for a tiny tail.
                if(left-length>Eps && left-length<1d/30)length=left-1d/30;
                if(length<1d/30-Eps || insert.Count>=14400)
                    return Reject("Choose a longer video for this background.");
                insert.Add(media with{
                    At=at,Start=0,End=length,Duration=media.Kind=="Image"?Math.Max(length,media.Duration):media.Duration,
                    Speed=1,Track=id,LayerOrder=rank,Muted=true,Box=new(0,0,projectWidth,projectHeight,Cover:true)
                });
                at+=length;
            }
        }
        if(!Valid(edits.Concat(insert)))return Reject("The background would overlap another clip or exceed the source duration.");
        if(lane==null)addedTracks.Add(new(id,"Backdrop"));
        edits.AddRange(insert);
        return true;
    }

    void CheckBackdropMedia(Action<bool,string> check){
        var image=new Clip("mountain.png",5,false,0,5){Kind="Image"};
        var video=new Clip("trail.mp4",2,true,0,2);
        var first=image with{Duration=8,End=8,At=3};
        var inset=video with{Track=2,At=4};
        var edits=new List<Clip>{first,inset};
        check(PrepareBackdrops(edits,[1,0],image,out var added) && edits.Count==3 && added.Count<=1 &&
              edits[2].Track>0 && edits[2].ZOrder<first.ZOrder && edits[2].At==3 && edits[2].Until==11 &&
              edits[2].Box==new TransformSpec(0,0,projectWidth,projectHeight,Cover:true) && Valid(edits),
              "shared cover image beneath overlapping framed clips");
        edits=[first with{End=4.01}];
        check(PrepareBackdrops(edits,[0],video,out _) && edits.Count==4 && edits.Skip(1).All(c=>c.Muted && c.End<=video.Duration) &&
              Math.Abs(edits[^1].Until-edits[0].Until)<Eps && Valid(edits),"muted video backdrop loops to the selected end");
        int count=edits.Count;
        check(!PrepareBackdrops(edits,[0],video with{Missing=true},out var unused) && edits.Count==count && unused.Count==0,
              "invalid backdrop leaves proposed edits untouched");
        BackdropError="";
    }
}

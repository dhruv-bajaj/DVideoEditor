using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Luma;

// Box describes the outer layer. This normalized rectangle holds the visible
// foreground inside it. Source crop coordinates stay relative to the original.
public sealed record Framing(double X,double Y,double W,double H,string Backdrop="None",
    string Color="#101820",double Blur=20,double Ratio=0,double Zoom=1,double PanX=0,double PanY=0){
    internal bool Valid=>double.IsFinite(X+Y+W+H+Zoom+PanX+PanY+Ratio+Blur) && X>=0 && Y>=0 && W>0 && H>0 &&
        X+W<=1.000001 && Y+H<=1.000001 && Ratio is >=0 and <=100 && Zoom is >=.1 and <=50 &&
        Math.Abs(PanX)<=50 && Math.Abs(PanY)<=50 && Blur is >=0 and <=60 && Backdrop is "Color" or "None" or "Blur" &&
        Color is {Length:7} && Color[0]=='#' && Color.Skip(1).All(Uri.IsHexDigit);
}

public partial class Editor
{
    static double MediaAspect(Clip c)=>c.Poster is {} p?(double)p.PixelWidth/p.PixelHeight:1;
    static Rect Aperture(double w,double h,double ratio){
        if(ratio<=0)return new Rect(0,0,w,h);
        double width=Math.Min(w,h*ratio),height=width/ratio;
        return new Rect(Math.Max(0,(w-width)/2),Math.Max(0,(h-height)/2),width,height);
    }
    static double FillZoom(Clip c,Rect aperture){
        double r=aperture.Width/aperture.Height/MediaAspect(c);
        return Math.Max(r,1/r);
    }
    static Clip Reposition(Clip c,int pw,int ph,double ratio,double zoom,double panX,double panY,
        string backdrop,string color,double blur,PortraitPath? track=null){
        var box=c.Bounds(pw,ph);
        var area=Aperture(box.W,box.H,ratio);
        double aspect=MediaAspect(c);
        double w=Math.Min(area.Width,area.Height*aspect)*zoom,h=w/aspect;
        // Leave at least a sliver of the foreground accessible while panning.
        double Clamp(double x,double frame,double media){
            double limit=(frame+media)/2-Math.Min(frame,media)*.05;
            return Math.Clamp(x*frame,-limit,limit)/frame;
        }
        panX=Clamp(panX,area.Width,w);panY=Clamp(panY,area.Height,h);
        var image=new Rect(area.X+(area.Width-w)/2+panX*area.Width,area.Y+(area.Height-h)/2+panY*area.Height,w,h);
        var visible=Rect.Intersect(area,image);
        var crop=box with{Cover=false,CropX=Math.Max(0,(visible.X-image.X)/w),CropY=Math.Max(0,(visible.Y-image.Y)/h),
            CropW=Math.Min(1,visible.Width/w),CropH=Math.Min(1,visible.Height/h)};
        if(track!=null)crop=track.At(crop,c.Start);
        var framed=new Framing(visible.X/box.W,visible.Y/box.H,visible.Width/box.W,visible.Height/box.H,
            backdrop,color,blur,ratio,zoom,panX,panY);
        return c with{Frame=framed,Box=crop,Portrait=track,CircleCrop=false,FrameShape="Rectangle"};
    }

    bool CanFrame(Clip c)=>c.Kind is "Video" or "Image" && c.Poster!=null && !c.Missing &&
        !Locked(c) && !c.PositionLocked && !c.LayerHidden && !TrackBy(c.Track).Hidden;

    List<int> FrameTargets(int scope){
        var current=Current;
        return Enumerable.Range(0,clips.Count).Where(i=>{
            var c=clips[i];
            if(!CanFrame(c))return false;
            return scope switch{0=>i==Index,1=>selection.Contains(i),2=>c.Track==current?.Track,3=>c.Kind=="Video",_=>false};
        }).ToList();
    }
    bool CommitFrames(List<int> targets,Func<Clip,Clip> transform,Clip? media,out string problem){
        problem="";
        if(targets.Count==0){problem="No editable videos or photos in this scope.";return false;}
        var edits=clips.ToList();
        foreach(int index in targets){
            var next=transform(edits[index]);
            if(next.Frame?.Valid==false || next.Box?.IsValid()==false){problem="Check the crop and zoom.";return false;}
            edits[index]=next;
        }
        List<TrackInfo> added=[];
        if(media!=null && !PrepareBackdrops(edits,targets,media,out added)){problem=BackdropError;return false;}
        if(!Valid(edits)){problem="Background clips would overlap. Choose another range.";return false;}
        if(edits.SequenceEqual(clips))return true;
        Pause();Remember();
        if(media!=null && !assets.Any(a=>a.Id==media.Id))assets.Add(media);
        tracks.AddRange(added);
        for(int i=0;i<edits.Count;i++){
            if(i>=clips.Count)clips.Add(edits[i]);
            else if(edits[i]!=clips[i])clips[i]=edits[i];
        }
        if(media!=null)RefreshMedia();
        TrackChanged();UpdateCanvasTools();
        Status.Text=$"Updated framing on {targets.Count} clip(s).";
        return true;
    }
}

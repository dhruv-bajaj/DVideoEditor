using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;

internal sealed record ExportOptions(string Encoder="Auto",int Fps=30,double Start=0,double End=0,
    bool HardwareDecode=false,bool Parallel=true,bool OpenFolder=false,bool Notify=true);

static partial class Engine
{
    readonly record struct SpanInfo(Clip clip,long start,long stop){
        public bool TimedOverlay=>clip.Graphic && !TextMotion.Active(clip) && !clip.Audio &&
            clip.Transition=="None" && clip.Enter=="None" && clip.Exit=="None";
    }
    static long Frame(double time,int fps)=>(long)Math.Round(time*fps,MidpointRounding.AwayFromZero);

    // Plain graphics can share a single FFmpeg graph with frame-accurate visibility.
    // Limit new overlay inputs per batch to keep decoder and graph memory bounded.
    static (SpanInfo[] spans,long[] cuts) Plan(Clip[] clips,ExportOptions options,bool pausable){
        int fps=options.Fps;
        double end=clips.Max(c=>c.Until);
        if(fps is not (24 or 25 or 30 or 50 or 60) || !HardwareExport.Choices.Contains(options.Encoder) ||
           !double.IsFinite(options.Start) || !double.IsFinite(options.End) || options.Start<0 ||
           options.Start>=end || options.End!=0 && (options.End<=options.Start || options.End>end+.00001))
            throw new ArgumentException("Invalid export settings or time range.");
        long first=Frame(options.Start,fps),last=Math.Max(first+1,Frame(options.End==0?end:options.End,fps));
        var spans=clips.Where(c=>AudioMix.Audible(c) || !c.Hidden && !c.LayerHidden && c.Kind!="Background")
            .Select(c=>new SpanInfo(c,Frame(c.At,fps),Math.Max(Frame(c.At,fps)+1,Frame(c.Until,fps))))
            .Where(s=>s.start<last && s.stop>first).OrderBy(s=>s.clip.ZOrder).ThenBy(s=>s.clip.Track).ToArray();
        var cuts=new SortedSet<long>{first,last};
        void Cut(long t){if(t>first && t<last)cuts.Add(t);}
        foreach(var span in spans.Where(s=>!s.TimedOverlay)){
            Cut(span.start);Cut(span.stop);
            if(span.clip.Transition!="None")Cut(span.stop-Frame(TransitionFx.Length(span.clip),fps));
        }
        int count=0;
        foreach(var overlay in spans.Where(s=>s.TimedOverlay).OrderBy(s=>s.start)){
            if(++count<=16)continue;
            Cut(overlay.start);count=1;
        }
        if(pausable)for(long t=first+20*fps;t<last;t+=20*fps)Cut(t);
        return (spans,cuts.ToArray());
    }

    static async Task RunParts(int parts,int workers,Func<int,Task> render,Func<CancellationToken,Task>? pause,CancellationToken token){
        for(int part=0;part<parts;part+=workers){
            token.ThrowIfCancellationRequested();
            if(pause!=null)await pause(token);
            // Build graphs and WPF visuals on the dispatcher. Only child encoders overlap.
            await Task.WhenAll(Enumerable.Range(part,Math.Min(workers,parts-part)).Select(render));
        }
        if(pause!=null)await pause(token);
    }
}

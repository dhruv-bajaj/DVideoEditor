using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace Luma;

public partial class Editor
{
    // Sections are independent, on the timeline's 30 fps grid. Their silent video
    // never replaces source footage in project data, live audio, or the exporter.
    const int RenderSectionSeconds=2;
    const int SectionFrames=30*RenderSectionSeconds;
    const string RenderPrefix="dvideo-composite-v1-";
    sealed record RenderStamp(string Path,long Bytes,long Modified){
        public static RenderStamp Read(string path){
            var file=new FileInfo(path);
            return file.Exists?new(path,file.Length,file.LastWriteTimeUtc.Ticks):new(path,-1,0);
        }
    }
    sealed record RenderScene(string Folder,int Width,int Height,string Background,int Fonts,
        double Duration,Clip[] Layers,HashSet<string> Protected,long Budget);
    sealed record RenderPart(int Number,double Start,double End,Clip[] Inputs,string Path,bool Complex,RenderStamp[] Dependencies){
        public bool Ready,Manual,Skipped;
        public bool Current()=>Dependencies.All(x=>x==RenderStamp.Read(x.Path));
    }
    static int SectionIndex(double t)=>(int)Math.Floor(Math.Max(0,t)/RenderSectionSeconds);
    static int FrameIndex(double t)=>(int)Math.Round(t*30,MidpointRounding.AwayFromZero);
    static string RenderKey<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    static bool ComplexLayer(Clip c)=>c.Look!=null || c.Frame?.Backdrop=="Blur" || c.Decor!=null ||
        c.Animation!=null || c.Enter!="None" || c.Exit!="None" || c.GifPeriod>0 || c.Portrait!=null ||
        c.CircleCrop || c.FrameShape!="Rectangle" || c.Transition!="None" || c.Box?.Rotation is not (null or 0);

    // No WPF objects are touched by the indexer. Metadata unrelated to the image
    // (such as a marker or volume edit) must not expire an otherwise reusable section.
    static Dictionary<int,RenderPart> IndexSections(RenderScene scene,CancellationToken token){
        var stamps=new Dictionary<string,RenderStamp>(StringComparer.OrdinalIgnoreCase);
        var sections=new Dictionary<int,List<int>>();
        var incoming=new Dictionary<int,int>();
        var visible=scene.Layers;
        var keys=new string[visible.Length];
        var lastOnTrack=new Dictionary<int,int>();
        for(int i=0;i<visible.Length;i++){
            token.ThrowIfCancellationRequested();
            var c=visible[i];
            if(c.SourceFile && !stamps.ContainsKey(c.FilePath))stamps.Add(c.FilePath,RenderStamp.Read(c.FilePath));
            keys[i]=RenderKey(new{clip=c with{Id="",DisplayName=null,Markers=null,LabelColor="",GroupId=null,
                LinkId=null,IsLocked=false,PositionLocked=false,Muted=false,Volume=1,FadeIn=0,FadeOut=0,Duck=false},
                file=c.SourceFile?stamps[c.FilePath]:null,fonts=c.Graphic?scene.Fonts:0});
            if(lastOnTrack.TryGetValue(c.Track,out var prev) && visible[prev].Transition!="None" &&
                TransitionFx.Adjacent(visible[prev],c))incoming.Add(prev,i);
            lastOnTrack[c.Track]=i;
            int first=FrameIndex(c.At),last=Math.Max(first+1,FrameIndex(c.Until));
            for(int s=first/SectionFrames;s<=(last-1)/SectionFrames;s++){
                if(!sections.TryGetValue(s,out var set))sections.Add(s,set=[]);
                set.Add(i);
            }
        }
        var index=new Dictionary<int,RenderPart>();
        foreach(var (s,set) in sections){
            token.ThrowIfCancellationRequested();
            double start=s*(double)RenderSectionSeconds,end=Math.Min(start+RenderSectionSeconds,scene.Duration);
            if(end<=start)continue;
            // The first retained frame after the cut may be used by the outgoing
            // transition even when that neighbour starts outside the section.
            var included=set.ToHashSet();
            foreach(int i in set){
                var c=visible[i];
                if(incoming.TryGetValue(i,out var next) &&
                   FrameIndex(c.Until)-Math.Max(1,FrameIndex(TransitionFx.Length(c)))<FrameIndex(end))
                    included.Add(next);
            }
            int[] ids=included.Order().ToArray();
            var inputs=ids.Select(i=>visible[i]).ToArray();
            var dependencies=inputs.Where(c=>c.SourceFile).Select(c=>stamps[c.FilePath]).Distinct().ToArray();
            if(dependencies.Any(m=>m.Bytes<0) || inputs.Any(c=>c.Missing || !string.IsNullOrEmpty(c.Slot)))continue;
            bool complex=set.Any(i=>ComplexLayer(visible[i])) ||
                set.GroupBy(i=>visible[i].Track).Count()>1;
            string key=RenderKey(new{scene.Width,scene.Height,scene.Background,start,end,layers=ids.Select(i=>keys[i]).ToArray()});
            string path=Path.Combine(scene.Folder,RenderPrefix+key+".mp4");
            if(scene.Protected.Contains(path))continue;
            index[s]=new RenderPart(s,start,end,inputs,path,complex,dependencies){Ready=File.Exists(path)};
        }
        return index;
    }

    static (int w,int h) CacheResolution(int w,int h){
        double scale=Math.Min(1,Math.Min(1280d/Math.Max(w,h),720d/Math.Min(w,h)));
        int Even(int x)=>Math.Max(2,(int)Math.Round(x*scale/2)*2);
        return (Even(w),Even(h));
    }

    static async Task WriteSection(RenderScene scene,RenderPart part,CancellationToken token){
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(scene.Folder);
        var (w,h)=CacheResolution(scene.Width,scene.Height);
        // A blank duration carrier retains gaps at the end of this section.
        Clip tail=new("",part.End,false,0,part.End){Kind="Background"};
        string temp=Path.Combine(scene.Folder,$"dvideo-temp-{Guid.NewGuid():N}.mp4");
        try{
            await Engine.Render([..part.Inputs,tail],temp,w,h,scene.Background,"Medium",token,scene.Width,scene.Height,
                options:new ExportOptions(Encoder:"CPU",Start:part.Start,End:part.End,Parallel:false));
            token.ThrowIfCancellationRequested();
            if(!await Task.Run(part.Current,token))throw new IOException("The source changed while rendering.");
            token.ThrowIfCancellationRequested();
            // Concurrent editor windows may have just produced the same section.
            try{File.Move(temp,part.Path);}catch(IOException) when(File.Exists(part.Path)){}
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }

    // Only the cache's own exact file pattern is eligible. Leave user media,
    // arbitrary files, nested directories, links and locked previews untouched.
    static HashSet<string> TrimRenders(RenderScene scene,long budget){
        var removed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dir=new DirectoryInfo(scene.Folder);
        if(!dir.Exists || dir.LinkTarget!=null)return removed;
        var files=dir.EnumerateFiles(RenderPrefix+"*.mp4").Where(f=>f.LinkTarget==null &&
            f.Name.Length==RenderPrefix.Length+64+4 && f.Name.StartsWith(RenderPrefix,StringComparison.Ordinal) &&
            f.Name.Substring(RenderPrefix.Length,64).All(Uri.IsHexDigit) && !scene.Protected.Contains(f.FullName))
            .OrderBy(f=>f.LastWriteTimeUtc).ToArray();
        long bytes=files.Sum(f=>f.Length);
        foreach(var file in files){
            if(budget>0 && bytes<=budget)break;
            try{
                long size=file.Length;
                file.Delete();removed.Add(file.FullName);bytes-=size;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Debug.WriteLine(ex.Message);}
        }
        return removed;
    }

    RenderScene CaptureRenderScene(){
        var hidden=tracks.Where(t=>t.Hidden).Select(t=>t.Id).ToHashSet();
        var input=clips.Where(c=>!hidden.Contains(c.Track) && !c.LayerHidden &&
                (c.Graphic || c.Kind is "Video" or "Image"))
            .OrderBy(c=>c.At).ThenBy(c=>c.Track).Select(c=>c with{Audio=false}).ToArray();
        var sources=assets.Concat(clips).Where(c=>c.SourceFile).Select(c=>Path.GetFullPath(c.FilePath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(Path.GetFullPath(Path.Combine(Perf.CacheRoot,"Renders")),projectWidth,projectHeight,
            background,Artwork.FontRevision,Duration,input,sources,(long)Perf.DiskGB*1024*1024*1024);
    }

    Dictionary<int,RenderPart> renderParts=new();
    readonly DispatcherTimer cacheTimer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(350)};
    CancellationTokenSource? cacheWork;
    RenderScene? renderScene;
    int cacheRevision;
    long idleUntil,checkSourcesAfter;
    bool cacheRequested,clearHold;
    (double Start,double End)? manualRender;
    RenderPart? renderingPart;
    string cacheNote="";
    int CachedCount=>renderParts.Values.Count(x=>x.Ready);
    string RenderCacheStatus=>renderingPart!=null?$"Rendering {Clock(renderingPart.Start)} · {CachedCount} ready":
        cacheNote!=""?cacheNote:$"{CachedCount} sections ready · {renderParts.Values.Count(x=>x.Manual && !x.Ready && !x.Skipped)} manually queued";

    // These are called from the hot playback and timeline paths. File operations,
    // serialization and hashing are confined to asynchronous maintenance.
    string? CachedSection(double t,out double start){
        int n=SectionIndex(t);start=n*(double)RenderSectionSeconds;
        return renderParts.TryGetValue(n,out var p) && p.Ready && t<p.End?p.Path:null;
    }
    int RenderCacheState(double t){
        if(!renderParts.TryGetValue(SectionIndex(t),out var p) || t>=p.End)return 0;
        if(p.Ready)return 3;
        if(renderingPart==p)return 2;
        return !p.Skipped && (p.Manual || p.Complex && Perf.BackgroundCache && !Perf.Compatibility && !clearHold)?1:0;
    }
    void InitializeRenderCache(){
        if(testing || cacheTimer.IsEnabled)return;
        cacheTimer.Tick+=CacheTimerTick;
        PreviewKeyDown+=(_,_)=>DeferRenders();
        PreviewMouseDown+=(_,_)=>DeferRenders();
        PreviewMouseWheel+=(_,_)=>DeferRenders();
        cacheTimer.Start();RenderCacheChanged();
    }
    void DeferRenders(){
        idleUntil=Environment.TickCount64+1500;
        if(renderingPart!=null)cacheWork?.Cancel();
    }
    void RenderCacheChanged(){
        if(testing || !cacheTimer.IsEnabled)return;
        ++cacheRevision;
        cacheWork?.Cancel();
        renderParts.Clear();renderScene=null;manualRender=null;
        cacheRequested=true;clearHold=false;cacheNote="";
        DeferRenders();
    }
    void StopRenderCache(){
        cacheTimer.Stop();cacheTimer.Tick-=CacheTimerTick;
        ++cacheRevision;cacheWork?.Cancel();
        renderParts.Clear();renderScene=null;
    }
    void RenderSelectedRange(){
        if(clips.Count==0){Status.Text="Add a clip before rendering a preview.";return;}
        var chosen=selection.Where(i=>i>=0 && i<clips.Count).Select(i=>clips[i]).ToArray();
        double start=chosen.Length>0?chosen.Min(c=>c.At):SectionIndex(PreviewTime)*RenderSectionSeconds;
        double end=chosen.Length>0?chosen.Max(c=>c.Until):Math.Min(Duration,start+RenderSectionSeconds);
        manualRender=(start,end);
        clearHold=false;cacheNote="";
        if(renderScene==null)cacheRequested=true;
        else QueueManual();
        idleUntil=0;
        Status.Text=$"Preview requested · {Clock(start)} – {Clock(end)}. Pause playback to render.";
    }
    void QueueManual(){
        if(manualRender is not {} range)return;
        foreach(var p in renderParts.Values.Where(p=>p.Start<range.End && p.End>range.Start)){
            p.Manual=true;p.Skipped=false;
        }
        manualRender=null;
    }
    async Task ClearRenderCache(){
        ++cacheRevision;
        int revision=cacheRevision;
        cacheWork?.Cancel();
        renderParts.Clear();renderScene=null;manualRender=null;
        cacheRequested=false;clearHold=true;cacheNote="Clearing previews…";
        DrawLane();
        try{
            var scene=CaptureRenderScene();
            var removed=await Task.Run(()=>TrimRenders(scene,0));
            if(revision==cacheRevision)Status.Text=cacheNote=$"Removed {removed.Count} preview sections.";
        }catch(Exception ex){if(revision==cacheRevision)cacheNote="Cannot clear previews. "+ex.Message;}
    }

    bool CacheBusy()=>playing || exporting!=null || importing!=null || recordingVoice ||
        Mouse.Captured!=null || !Workspace.IsEnabled || Environment.TickCount64<idleUntil;
    async void CacheTimerTick(object? sender,EventArgs e){
        if(CacheBusy()){
            if(renderingPart!=null)cacheWork?.Cancel();
            return;
        }
        if(cacheWork!=null || !IsLoaded)return;
        using var work=new CancellationTokenSource();
        cacheWork=work;
        int revision=cacheRevision;
        try{
            if(cacheRequested){
                cacheRequested=false;
                var scene=CaptureRenderScene();
                var parts=await Task.Run(()=>{
                    TrimRenders(scene,scene.Budget);
                    return IndexSections(scene,work.Token);
                },work.Token);
                if(work.IsCancellationRequested || revision!=cacheRevision)return;
                renderScene=scene;renderParts=parts;
                checkSourcesAfter=Environment.TickCount64+5000;
                QueueManual();DrawLane();
            }
            if(renderScene is not {} current || CacheBusy())return;
            if(Environment.TickCount64>=checkSourcesAfter){
                checkSourcesAfter=Environment.TickCount64+5000;
                var ready=renderParts.Values.Where(p=>p.Ready).ToArray();
                var stale=await Task.Run(()=>ready.Any(p=>!File.Exists(p.Path)) ||
                    ready.SelectMany(p=>p.Dependencies).Distinct().Any(x=>RenderStamp.Read(x.Path)!=x),work.Token);
                if(work.IsCancellationRequested || revision!=cacheRevision)return;
                if(stale || current.Fonts!=Artwork.FontRevision){RenderCacheChanged();return;}
            }
            if(CacheBusy())return;
            int here=SectionIndex(PreviewTime);
            var next=renderParts.Values.Where(p=>!p.Ready && !p.Skipped && (p.Manual || p.Complex && Perf.BackgroundCache && !Perf.Compatibility && !clearHold))
                .MinBy(p=>(p.Manual?0:1,Math.Abs(p.Number-here)));
            if(next==null)return;
            renderingPart=next;DrawLane();
            await WriteSection(current,next,work.Token);
            if(work.IsCancellationRequested || revision!=cacheRevision)return;
            next.Ready=true;cacheNote="";
            var evicted=await Task.Run(()=>TrimRenders(current,current.Budget),work.Token);
            if(revision!=cacheRevision)return;
            if(evicted.Count>0)foreach(var p in renderParts.Values.Where(x=>evicted.Contains(x.Path))){
                p.Ready=false;p.Skipped=true;
            }
        }catch(OperationCanceledException) when(work.IsCancellationRequested){}
        catch(Exception ex){
            if(revision==cacheRevision){
                if(renderingPart!=null)renderingPart.Skipped=true;
                cacheNote="Preview skipped. "+ex.Message.Split('\n')[0];
                Debug.WriteLine(ex);
            }
        }finally{
            cacheWork=null;
            if(renderingPart!=null){
                renderingPart=null;
                if(IsLoaded && !CacheBusy())DrawLane();
            }
        }
    }
}

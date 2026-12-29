using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

namespace Luma;
public partial class Editor
{
    int autoLevel=1,badPeriods,goodPeriods;
    int QualityFactor=>Perf.Quality switch{"Half"=>2,"Quarter"=>4,"Full"=>1,_=>autoLevel};
    int ResolutionFactor=>!playing && Perf.FullPaused?1:QualityFactor;
    int PreviewEdge=>Math.Max(2,Math.Max(projectWidth,projectHeight)/ResolutionFactor);
    readonly HashSet<string> useWindowsPlayer=new(StringComparer.OrdinalIgnoreCase);
    string playbackDecoder="Ready";
    long playedFrame=-1,droppedFrames,framesDrawn,periodStart;
    bool lateFrame;
    double currentFps;
    void ResetMetrics(){
        playedFrame=-1;droppedFrames=framesDrawn=0;goodPeriods=badPeriods=0;
        periodStart=Environment.TickCount64;currentFps=0;
    }
    void MeasurePlayback(){
        if(!playing || !playbackClock.IsRunning)return;
        long now=(long)Math.Floor(cursor*30+Eps);
        if(now==playedFrame || lateFrame)return;
        if(playedFrame>=0)droppedFrames+=Math.Max(0,now-playedFrame-1);
        playedFrame=now;framesDrawn++;
    }
    void DisplayPerformance(){
        if(!performanceReady)return;
        if(playing && playbackClock.IsRunning){
            long now=Environment.TickCount64,elapsed=now-periodStart;
            if(elapsed>=800){
                currentFps=Math.Min(30,framesDrawn*1000d/elapsed);
                periodStart=now;framesDrawn=0;
                if(Perf.Quality=="Auto"){
                    badPeriods=currentFps<24?badPeriods+1:0;
                    goodPeriods=currentFps>=29?goodPeriods+1:0;
                    if(badPeriods>=2 && autoLevel<4){autoLevel*=2;badPeriods=goodPeriods=0;}
                    if(goodPeriods>=8 && autoLevel>1){autoLevel/=2;badPeriods=goodPeriods=0;}
                }
            }
        }
        string mode=ResolutionFactor switch{1=>"Full",2=>"Half",_=>"Quarter"};
        string status=playing && Perf.Monitor?$"{mode}   {currentFps:0} fps   ·   {droppedFrames} dropped":
            activeProxy!=null?"Building proxy…":renderingPart!=null?"Rendering preview…":"Performance";
        PerformanceStatus.Content=status;
        PerformanceStatus.ToolTip=$"{(playing?playbackDecoder:mode)}   ·   WPF tier {GpuPreviewStream.WpfTier}\nProxies   {ProxyStatus}\n{RenderCacheStatus}\nClick for performance settings. FPS counts preview updates on the 30 fps timeline.";
    }
    void UpdatePreviewQuality(bool refresh){
        if(!performanceReady)return;
        if(refresh)RefreshPreview();
        DisplayPerformance();
    }
    static (int w,int h) DecodeSize(double aspect,int edge){
        int Even(double value)=>Math.Clamp((int)Math.Round(value/2)*2,2,4096);
        return aspect>=1?(Even(edge),Even(edge/aspect)):(Even(edge*aspect),Even(edge));
    }
    static void StopVideo(PreviewLayer layer){
        layer.Stream?.Dispose();layer.Stream=null;
        layer.SampleVersion++;layer.SampleTime=-1;
    }
    void OpenVideoImage(PreviewLayer layer,TransformSpec box){
        var c=layer.Clip;
        layer.LiveImage=new Image{Stretch=Stretch.Fill,Source=c.Start==0?c.Poster:null};
        layer.View=Composition.Layout(c,box,layer.LiveImage);
        layer.Host=FrameHost(layer.View);
        layer.Active=true;Stage.Children.Add(layer.Host);
        if(c.Audio)layer.AudioPlayer=new PreviewAudio(c.FilePath,error=>{
            if(!layer.Active)return;
            layer.AudioPlayer?.Close();layer.AudioPlayer=null;
            Status.Text="Cannot preview embedded audio. "+error;
        });
    }
    async void ShowPausedPicture(PreviewLayer layer,double t,int edge){
        if(layer.SampleTime==t && layer.Edge==edge)return;
        layer.SampleTime=t;layer.Edge=edge;
        var generation=++layer.SampleVersion;
        var clip=layer.Clip;
        if(!layer.Warming)await Task.Delay(40);
        if(!layer.Active || generation!=layer.SampleVersion)return;
        string source=Perf.FullPaused?clip.FilePath:PreviewSource(clip);
        var frame=await PictureAtStart(clip with{FilePath=source,Start=t},edge);
        if(frame==null && RejectProxy(clip,source))
            frame=await PictureAtStart(clip with{Start=t},edge);
        if(!layer.Active || generation!=layer.SampleVersion || frame==null)return;
        layer.LiveImage!.Source=frame;
        Composition.Position(layer.View!,clip.Portrait?.At(clip.Bounds(projectWidth,projectHeight),t)??clip.Bounds(projectWidth,projectHeight));
    }
    void ApplyMediaScale(PreviewLayer layer){
        if(layer.View==null || layer.Clip.Graphic)return;
        int divisor=moving!=null && Perf.Quality=="Auto"?Math.Max(2,ResolutionFactor):ResolutionFactor;
        if(layer.Divisor==divisor)return;
        layer.Divisor=divisor;
        // Rasterize media effects at the preview resolution while leaving text and controls at device resolution.
        layer.View.CacheMode=divisor==1?null:new BitmapCache(1d/divisor);
        RenderOptions.SetBitmapScalingMode(layer.View,divisor==1?BitmapScalingMode.HighQuality:BitmapScalingMode.LowQuality);
    }
    void RefreshVideoImage(PreviewLayer layer,double time){
        if(layer.LiveImage==null)return;
        var c=layer.Clip;
        double t=layer.Warming?c.Start:Math.Clamp(c.Start+(time-c.At)*c.Speed,c.Start,Math.Max(c.Start,c.End-c.Speed/30));
        if(!playing){
            if(layer.Stream!=null)StopVideo(layer);
            layer.Opening=false;
            ShowPausedPicture(layer,t,PreviewEdge);
            return;
        }
        int edge=PreviewEdge;
        if(layer.Stream==null || layer.Edge!=edge){
            StopVideo(layer);
            layer.Source=PreviewSource(c);
            var (w,h)=DecodeSize(MediaAspect(c),edge);
            layer.Stream=new(layer.Source,w,h,Perf.Graphics,Perf.HardwareDecode);
            layer.Edge=edge;
            layer.StreamStart=Environment.TickCount64;
        }
        var bitmap=layer.Stream.FrameAt(t,c.Speed);
        if(layer.Stream.Failed || bitmap==null && Environment.TickCount64-layer.StreamStart>6000){
            if(!RejectProxy(c,layer.Source))useWindowsPlayer.Add(c.FilePath);
            StopVideo(layer);
            layer.Opening=false;layer.Failed=true;
            if(layer.Warming)return;
            Dispatcher.InvokeAsync(()=>{
                if(!layer.Active)return;
                ReleaseLayer(layer);layers.Remove(c.Track);RefreshPreview(true);
            });
            return;
        }
        if(bitmap!=null){
            layer.StreamStart=Environment.TickCount64;
            layer.Opening=false;
            if(!ReferenceEquals(layer.LiveImage.Source,bitmap)){
                layer.LiveImage.Source=bitmap;
                Composition.Position(layer.View!,c.Bounds(projectWidth,projectHeight));
                // Save a sample every quarter second to speed up backward scrubbing.
                long frame=layer.Stream.CurrentFrame;
                if(frame>=0 && frame%8==0 && layer.LastStored!=frame){
                    layer.LastStored=frame;
                    RememberPicture(new(layer.Source,File.GetLastWriteTimeUtc(layer.Source),frame/30d,edge),bitmap);
                }
            }
            playbackDecoder=layer.Stream.Backend+(layer.Source==c.FilePath?"":" · Proxy");
        }else{
            if(!layer.Warming)lateFrame=true;
            layer.Opening=!playbackClock.IsRunning && !layer.Warming;
        }
    }

    GpuPreviewStream? sectionStream,nextSection;
    string? sectionPath,nextPath;
    readonly Image cachedImage=new(){Stretch=Stretch.Fill,IsHitTestVisible=false};
    bool showingSection;
    void ResetSection(){
        sectionStream?.Dispose();nextSection?.Dispose();
        sectionStream=nextSection=null;sectionPath=nextPath=null;
        cachedImage.Source=null;Stage.Children.Remove(cachedImage);showingSection=false;
    }
    bool TrySection(double time){
        if(!playing || Perf.Compatibility || Perf.Quality=="Full"){
            if(sectionStream!=null || nextSection!=null)ResetSection();
            return false;
        }
        var file=CachedSection(time,out double start);
        GpuPreviewStream Section(string path){
            var (w,h)=CacheResolution(projectWidth,projectHeight);
            var edge=Math.Min(PreviewEdge,Math.Max(w,h));
            var size=DecodeSize((double)w/h,edge);
            return new(path,size.w,size.h,"CPU",false);
        }
        if(file!=sectionPath){
            sectionStream?.Dispose();
            sectionStream=file==null?null:file==nextPath?nextSection:Section(file);
            if(file==nextPath){nextSection=null;nextPath=null;}
            sectionPath=file;
        }
        if(time-start>RenderSectionSeconds-.45){
            var next=CachedSection(start+RenderSectionSeconds,out _);
            if(next!=nextPath){
                nextSection?.Dispose();nextPath=next;nextSection=next==null?null:Section(next);
                nextSection?.FrameAt(0,1);
            }
        }
        if(sectionStream?.FrameAt(time-start,1) is not {} bmp){
            cachedImage.Visibility=Visibility.Hidden;return false;
        }
        if(cachedImage.Parent==null){
            Stage.Children.Add(cachedImage);Panel.SetZIndex(cachedImage,int.MaxValue);
        }
        cachedImage.Visibility=Visibility.Visible;
        cachedImage.Width=projectWidth;cachedImage.Height=projectHeight;cachedImage.Source=bmp;
        playbackDecoder="Rendered section";
        return true;
    }
    void DrawCacheBar(double left,double right,double top){
        if(!performanceReady || Perf.Compatibility)return;
        int last=SectionIndex(Math.Min(Duration,Seconds(right)));
        int first=SectionIndex(Seconds(left));
        for(int i=first;i<=last;){
            int state=RenderCacheState(i*RenderSectionSeconds),j=i+1;
            while(j<=last && RenderCacheState(j*RenderSectionSeconds)==state)j++;
            if(state!=0){
                double x=X(i*RenderSectionSeconds);
                Put(new Border{Width=Math.Max(1,X(Math.Min(Duration,j*RenderSectionSeconds))-x),Height=3,
                    Background=ColorOf(state==3?"#30BF93":state==2?"#F0B93C":"#E57169"),IsHitTestVisible=false},x,top+Ruler-3);
            }
            i=j;
        }
    }
}

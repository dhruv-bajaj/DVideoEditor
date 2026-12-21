using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace Luma;

// Rebuilt lazily after an edit batch. Each lane has nonoverlapping time intervals.
sealed class PreviewIndex
{
    readonly record struct Entry(Clip Clip,int Index);
    readonly Dictionary<int,Entry[]> lanes;
    public double Duration {get;}
    public PreviewIndex(IEnumerable<Clip> clips){
        lanes=clips.Select((c,i)=>new Entry(c,i)).GroupBy(e=>e.Clip.Track)
            .ToDictionary(g=>g.Key,g=>g.OrderBy(e=>e.Clip.At).ToArray());
        foreach(var lane in lanes.Values)Duration=Math.Max(Duration,lane[^1].Clip.Until);
    }
    static int FirstEndingAfter(Entry[] lane,double time){
        int lo=0,hi=lane.Length;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if(lane[mid].Clip.Until<=time)lo=mid+1;
            else hi=mid;
        }
        return lo;
    }
    public bool Has(int track)=>lanes.ContainsKey(track);
    public int Hit(int track,double time){
        if(!lanes.TryGetValue(track,out var lane))return -1;
        int i=FirstEndingAfter(lane,time);
        return i<lane.Length && lane[i].Clip.At<=time?lane[i].Index:-1;
    }
    public IEnumerable<int> Visible(double left,double right){
        foreach(var lane in lanes.Values)
            for(int i=FirstEndingAfter(lane,left);i<lane.Length && lane[i].Clip.At<=right;i++)
                yield return lane[i].Index;
    }
    public Clip? Neighbour(Clip c){
        if(!lanes.TryGetValue(c.Track,out var lane))return null;
        int i=FirstEndingAfter(lane,c.Until);
        return i<lane.Length && TransitionFx.Adjacent(c,lane[i].Clip)?lane[i].Clip:null;
    }
    public void Active(double time,List<Clip> result){
        result.Clear();
        foreach(var lane in lanes.Values){
            int i=FirstEndingAfter(lane,time);
            if(i<lane.Length && lane[i].Clip.At<=time)result.Add(lane[i].Clip);
        }
        result.Sort(static (a,b)=>a.ZOrder==b.ZOrder?a.Track.CompareTo(b.Track):a.ZOrder.CompareTo(b.ZOrder));
    }
}

// UI thread only. Size by decoded pixels, not compressed file length.
static class StillCache
{
    const long Budget=96L*1024*1024;
    sealed record Frame(string Path,DateTime Stamp,long Size,BitmapSource Image,long Bytes);
    static readonly LinkedList<Frame> frames=new();
    static long used;
    public static BitmapSource? Get(Clip c){
        if(c.GifPeriod>0)return GifPreview.At(c,c.At);
        try{
            var info=new FileInfo(c.FilePath);
            if(!info.Exists)return c.Poster;
            for(var n=frames.First;n!=null;n=n.Next){
                var f=n.Value;
                if(!string.Equals(f.Path,info.FullName,StringComparison.OrdinalIgnoreCase))continue;
                frames.Remove(n);
                if(f.Stamp==info.LastWriteTimeUtc && f.Size==info.Length){
                    frames.AddFirst(n);
                    return f.Image;
                }
                used-=f.Bytes;
                break;
            }
            var image=Decode(info.FullName);
            long bytes=(long)image.PixelWidth*image.PixelHeight*Math.Max(4,(image.Format.BitsPerPixel+7)/8);
            if(bytes<=Budget){
                while(frames.Count>=48 || used+bytes>Budget){
                    used-=frames.Last!.Value.Bytes;
                    frames.RemoveLast();
                }
                frames.AddFirst(new Frame(info.FullName,info.LastWriteTimeUtc,info.Length,image,bytes));
                used+=bytes;
            }
            return image;
        }catch(Exception){return c.Poster;}
    }
    public static BitmapImage Decode(string path){
        using var stream=File.OpenRead(path);
        var frame=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
        int width=frame.PixelWidth,height=frame.PixelHeight;
        stream.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        if(width>1920 && width>=height)image.DecodePixelWidth=1920;
        else if(height>1920)image.DecodePixelHeight=1920;
        image.StreamSource=stream;
        image.EndInit();image.Freeze();
        return image;
    }
}

public partial class Editor
{
    PreviewIndex? previewIndex;
    PreviewIndex TimelineIndex=>previewIndex??=new PreviewIndex(clips);
    readonly List<Clip> activeClips=new();

    bool CheckPerformance9(Clip picture){
        var original=StillCache.Get(picture);
        if(original==null || original==picture.Poster || original!=StillCache.Get(picture with{At=2}))return false;
        var tests=Enumerable.Range(0,14400).Select(i=>picture with{Track=0,At=i,Start=0,End=1,Speed=1}).Reverse().ToArray();
        var index=new PreviewIndex(tests);
        var current=new List<Clip>();
        index.Active(12001,current);
        return index.Duration==14400 && current.Count==1 && current[0].At==12001 &&
            index.Hit(0,14400)==-1 && index.Hit(0,12001)==2398 && index.Neighbour(current[0])?.At==12002 &&
            index.Visible(12001,12003.5).SequenceEqual(new[]{2398,2397,2396});
    }
}

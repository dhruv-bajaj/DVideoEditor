using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

static class GifPreview
{
    // One bounded proxy per library thumbnail, shared across splits, copies and undo.
    static readonly ConditionalWeakTable<BitmapImage,BitmapSource[]> Frames=new();
    internal static async Task Cache(string path,BitmapImage poster,double period,CancellationToken token){
        int count=(int)Math.Clamp(Math.Round(period*20),1,600);
        double scale=Math.Min(1,Math.Sqrt(8_000_000d/(count*poster.PixelWidth*poster.PixelHeight)));
        int w=Math.Max(1,(int)(poster.PixelWidth*scale)),h=Math.Max(1,(int)(poster.PixelHeight*scale));
        string tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".bgra");
        try{
            string rate=(count/period).ToString("0.########",System.Globalization.CultureInfo.InvariantCulture);
            await Engine.Execute("ffmpeg",token,"-v","error","-ignore_loop","1","-i",path,"-vf",
                $"fps={rate}:round=near,scale={w}:{h}","-frames:v",count.ToString(),"-pix_fmt","bgra","-f","rawvideo",tmp).ConfigureAwait(false);
            using var file=File.OpenRead(tmp);
            var pixels=new byte[w*h*4];
            var frames=new BitmapSource[file.Length/pixels.Length];
            for(int i=0;i<frames.Length;i++){
                token.ThrowIfCancellationRequested();
                file.ReadExactly(pixels);
                var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,4*w);
                image.Freeze();frames[i]=image;
            }
            if(frames.Length>0)Frames.Add(poster,frames);
        }finally{File.Delete(tmp);}
    }
    internal static BitmapSource? At(Clip c,double time){
        if(c.GifPeriod<=0 || c.Poster==null || !Frames.TryGetValue(c.Poster,out var frames))return c.Poster;
        double phase=Math.Max(0,c.Start+(time-c.At)*c.Speed)%c.GifPeriod;
        return frames[Math.Min(frames.Length-1,(int)(phase/c.GifPeriod*frames.Length))];
    }
}

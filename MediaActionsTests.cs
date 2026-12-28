using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

public partial class Editor
{
    async Task CheckMedia11(string dir,Action<bool,string> check){
        var video=await Engine.Probe(Path.Combine(dir,"trim.mp4"));
        var source=video with{Start=.2,End=1.8,Markers=[new(.3,"A","#FFFFFF"),new(1.6,"B","#FFFFFF")]};
        var next=video with{At=1.6};
        ApplyProject([video],[source,next]);
        Select(0,1.1);
        await InsertStill(source,2,dir,default);
        check(clips.Count==4 && Current?.Kind=="Image" && Current.Length==2 && Current.Poster!=null &&
            clips[0].Markers?.Length==1 && clips[2].Markers?.Length==1 && Math.Abs(clips[3].At-3.6)<Eps,
            "freeze inserts a silent still, divides clip markers and shifts later footage");
        var hold=Current!;
        byte[] Pixel(BitmapSource image,int x,int y){
            var pixel=new byte[4];
            new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(new System.Windows.Int32Rect(x,y,1,1),pixel,4,0);
            return pixel;
        }
        check(Pixel(hold.Poster!,10,10)[0]>180,"freeze extracts blue retained frame");
        Undo(this,new());
        check(clips.Count==2 && assets.Count==1 && clips[0]==source,"single undo removes freeze and its library item");
        await ReverseSource(source,dir,default,_=>{});
        var reversed=clips[0];
        check(reversed.Start==0 && Math.Abs(reversed.Length-source.Length)<Eps && reversed.Markers?[0].Time>1 &&
              Pixel(reversed.Poster!,10,10)[0]>180,"reverse starts on last retained frame and mirrors clip markers");
        var doc=Snapshot();
        var square=new Clip("",2,false,0,2){Kind="Shape",Track=1,
            Art=new(Shape:"Rectangle",Color:"#00FF00"),Box=new(0,0,100,80)};
        var scene=doc with{Width=320,Height=180,Timeline=[reversed,square],Tracks=[new(0,"Main"),new(1,"Shape")]};
        foreach(string ext in new[]{"png","jpg"}){
            var file=Path.Combine(dir,"frame11."+ext);
            await WriteFrame(scene,1.3,file,default);
            using var input=File.OpenRead(file);
            var image=BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            check(image.PixelWidth==320 && image.PixelHeight==180 && Pixel(image,10,10)[1]>180 &&
                  Pixel(image,160,90)[2]>180,"composited "+ext+" honors video reversal and overlay");
        }
        Undo(this,new());
        check(clips[0]==source && assets.Count==1,"undo reverse restores original media");
        var camera=await Engine.Probe(Path.Combine(dir,"camera.mp4"));
        var trimmed=camera with{Start=.2,End=1.8,Speed=2};
        ApplyProject([camera],[trimmed]);
        await ReverseSource(trimmed,dir,default,_=>{});
        check(clips[0].Audio && clips[0].Speed==2 && Math.Abs(clips[0].Length-.8)<Eps && await CheckProjects(dir),
            "reverse keeps audio, playback speed and project relinking");
    }
}

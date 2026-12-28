using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Threading.Tasks;

namespace Luma;
public partial class Editor
{
    async Task CheckFraming107(string dir,Action<bool,string> check){
        var src=await Engine.Probe(Path.Combine(dir,"trim.mp4"));
        var part=src with{Start=0,End=.5};
        ApplyProject([src],[part,part with{At=.5,Start=.5,End=1},part with{At=1,Start=1,End=1.5}]);
        Select(1,.75);
        const double ratio=9d/16;
        Clip Portrait(Clip c)=>Reposition(c,1920,1080,ratio,FillZoom(c,Aperture(1920,1080,ratio)),0,0,"Color","#00FF00",20);
        check(FrameTargets(2).Count==3 && CommitFrames([1],Portrait,null,out _),"apply one portrait segment");
        check(clips[1].Frame is {W:>.31 and <.32} && clips[0].Frame==null && clips[2].Frame==null,"isolated portrait aperture");
        Undo(this,new());check(clips.All(x=>x.Frame==null),"undo framing");
        Redo(this,new());check(clips[1].Frame!=null && await CheckProjects(dir),"reopen framing");
        async Task Pixels(Clip[] items,string name,bool vertical,params (double t,int x,int y,int channel)[] samples){
            string path=Path.Combine(dir,name+".mp4");
            await Engine.Render(items,path,vertical?180:320,vertical?320:180,"#000000","High",default,vertical?1080:1920,vertical?1920:1080);
            string raw=path+".rgb";
            await Engine.Execute("ffmpeg",default,"-v","error","-y","-i",path,"-pix_fmt","rgb24","-f","rawvideo",raw);
            var bytes=File.ReadAllBytes(raw);
            File.Delete(raw);
            foreach(var (t,x,y,channel) in samples){
                int i=((int)(t*30)*320*180+y*(vertical?180:320)+x)*3;
                check(bytes[i+channel]>180 && bytes[i+(channel+1)%3]<70 && bytes[i+(channel+2)%3]<70,$"{name} {t}s ({x},{y})");
            }
        }
        await Pixels(clips.ToArray(),"segment",false,(.25,20,90,0),(.75,20,90,1),(.75,160,90,0),(1.25,20,90,2));
        var fit=Reposition(part,1080,1920,ratio,1,0,0,"Color","#00FF00",20);
        await Pixels([fit],"portrait-fit",true,(.2,90,20,1),(.2,90,160,0));
        var small=Reposition(part,1080,1920,ratio,.1,0,0,"Blur","#000000",20);
        foreach(var item in new[]{small,fit}){
            var view=Composition.Layout(item,item.Box! with{W=180,H=320},new Image{Source=src.Poster,Stretch=Stretch.Fill});
            view.Measure(new Size(180,320));view.Arrange(new Rect(0,0,180,320));view.UpdateLayout();
            var bmp=new RenderTargetBitmap(180,320,96,96,PixelFormats.Pbgra32);
            bmp.Render(view);
            var pixel=new byte[4];
            bmp.CopyPixels(new Int32Rect(90,20,1,1),pixel,4,0);
            check(pixel[item==fit?1:2]>180,"preview backdrop "+item.Frame!.Backdrop);
            bmp.CopyPixels(new Int32Rect(90,160,1,1),pixel,4,0);
            check(pixel[2]>180,"preview foreground "+item.Frame!.Backdrop);
        }
        await Pixels([small],"portrait-blur",true,(.2,90,20,0),(.2,90,160,0));
        Select(1,.75);
        check(await PictureAtStart(clips[1] with{Start=.75})!=null,"sample middle frame for dialog");
    }
}

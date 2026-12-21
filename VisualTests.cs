using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Luma;
public partial class Editor
{
    async Task TestVisuals(string dir){
        string FileAt(string file)=>Path.Combine(dir,file);
        string log=FileAt("visuals.log");
        void Assert(bool ok,string name){
            if(!ok)throw new Exception(name);
            File.AppendAllText(log,"PASS "+name+Environment.NewLine);
        }
        void Dialog(string name,Action open){
            bool captured=false;
            _=Dispatcher.InvokeAsync(()=>{
                var window=OwnedWindows.Cast<Window>().First(x=>x.IsVisible);
                try{
                    window.UpdateLayout();
                    var bmp=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(window);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                    using var file=File.Create(FileAt(name+".png"));encoder.Save(file);captured=true;
                }finally{window.Close();}
            },DispatcherPriority.ApplicationIdle);
            open();Assert(captured,name);
        }
        try{
            File.WriteAllText(log,"");
            var video=await Engine.Probe(FileAt("camera.mp4"));
            var gif=await Engine.Probe(FileAt("motion.gif"));
            Assert(gif.GifPeriod>0 && GifPreview.At(gif,.1)!=GifPreview.At(gif,.7) && GifPreview.At(gif,.1)==GifPreview.At(gif,.1+gif.GifPeriod),"GIF frames and loop");
            var cam=video with{Track=1,Box=new TransformSpec(240,180,960,720),Look=new VisualAdjustments(5,8,-100,0,0,0,4)};
            var sticker=gif with{Track=2,End=2,Box=new TransformSpec(1350,180,360,360)};
            var star=new Clip("",2,false,0,1.2){At=.8,Kind="Shape",Art=new ArtSpec(Shape:"Star",Color:"#FFAE47"),Track=3,Box=new TransformSpec(1350,600,300,300)};
            ApplyProject([video,gif],[cam,sticker,star],[new(0,"Background"),new(1,"Camera"),new(2,"GIF"),new(3,"Star")]);
            Select(0,.3);ToggleCircle();
            Assert(Current?.CircleCrop==true && HitLayer(new Point(720,540))==0 && HitLayer(new Point(380,200))!=0,"circle center and transparent corners");
            Undo(this,new RoutedEventArgs());Assert(!clips[0].CircleCrop,"undo crop");Redo(this,new RoutedEventArgs());Select(0,.3);
            Dialog("effects",EffectsDialog);
            Dialog("stickers",()=>StickersClick(this,new RoutedEventArgs()));
            Assert(await CheckProjects(dir),"R8 save and reopen");
            await Engine.Render(clips.ToArray(),FileAt("visuals.mp4"),640,360,"#123456","High",default,1920,1080);
            Assert(File.Exists(FileAt("visuals.mp4")),"render");
            var backgroundClip=video with{Muted=true,Look=new VisualAdjustments(5,5,12,10,2,15)};
            ApplyProject([video],[backgroundClip,cam],[new(0,"Main"),new(1,"Camera")]);
            Select(1,.1);WebcamInset();
            Assert(clips[1].CircleCrop && !clips[1].Muted && clips[1].Box!.W==clips[1].Box!.H,"webcam placement preserves audio");
            for(int i=0;i<70 && !ready;i++)await Task.Delay(100);
            StartPlayback();await Task.Delay(650);
            Assert(cursor>.2 && layers[0].Player!=null && layers[1].Player!=null && !layers[1].Failed && !layers[0].Failed,"two video playback");
            Pause();
            await Engine.Render(clips.ToArray(),FileAt("webcam.mp4"),640,360,"#123456","High",default,1920,1080);
            var result=await Engine.Probe(FileAt("webcam.mp4"));
            Assert(result.Audio && Math.Abs(result.Duration-2)<.05,"webcam audio export");
            Application.Current.Shutdown(0);
        }catch(Exception ex){File.AppendAllText(log,ex.ToString());Application.Current.Shutdown(1);}
    }
}

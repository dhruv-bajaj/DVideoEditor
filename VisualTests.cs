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
    async Task TestVisuals(string dir,bool r9){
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
            if(r9){
                await CheckPipeline111(dir,video,Assert);
                var design=DesignProject(designs[1]);
                var previousName=projectName;
                projectName=design.Name;
                ApplyProject([],design.Timeline,design.Tracks);
                OpenTool("Text");
                Select(2,1.5);Fit(this,new());UpdateLayout();Outline();
                await Task.Delay(150);
                var surface=(FrameworkElement)Content;
                var screen=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                screen.Render(surface);
                var capture=new PngBitmapEncoder();capture.Frames.Add(BitmapFrame.Create(screen));
                using(var output=File.Create(FileAt("workspace.png")))capture.Save(output);
                projectName=previousName;
                OpenTool("Media");
                Assert(CheckExportDialog106(),"export ranges, storage and preferences");
                await HardwareExport.CheckAsync(dir,Assert);
                await Engine.CheckRender106(dir,video,Assert);
                await CheckGpu111(dir,Assert);
                await CheckProxy111(dir,Assert);
                await CheckRenderCache111(dir,Assert);
                Dialog("performance",()=>ShowPerformance(this,new()));
                CheckCanvasRatio(dir,Assert);
                CheckBackdropMedia(Assert);
                await CheckFraming107(dir,Assert);
                Select(1,.25);
                Dialog("reframe",CropDialog);
                CheckFramePresets(Assert);
                await CheckInspectorFraming(dir,video,Assert);
                CheckMarkers11(Assert);
                CheckGroups11(Assert);
                await CheckMedia11(dir,Assert);
                await CheckStyle11(dir,Assert);
                Dialog("decor11",()=>DecorDialog(this,new()));
                Dialog("presets11",()=>SavedFramingDialog(this,new()));
                CheckTimeline105(Assert);
                CheckInlineText(Assert);
                await CheckEmbedded(dir,Assert);
                CheckBatchPosition(Assert);
                CheckCaptionReview(Assert);
                Select(0);
                OpenTool("Captions");
                Assert(!LightTheme && TitlePanel.IsVisible,"dark default with contextual caption inspector");
                var canvasColor=Stage.Background;
                foreach(string mode in new[]{"dark","light"}){
                    UpdateLayout();
                    Assert(Background==FindResource("Base") && Foreground==FindResource("Ink") && Stage.Background==canvasColor,"theme preserves project colors "+mode);
                    var bmp=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(this);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                    using var file=File.Create(FileAt("studio-"+mode+".png"));encoder.Save(file);
                    ToggleTheme(this,new());
                }
                foreach(string name in new[]{"Text","Elements","Audio","Effects","Media"}){
                    OpenTool(name);UpdateLayout();
                    Assert(name=="Media"?Library.IsVisible:ToolHost.IsVisible && ToolHost.Content!=null,"tool rail "+name);
                }
                ToggleList(this,new());UpdateLayout();
                Assert(ThumbnailVisibility==Visibility.Collapsed,"media list mode");
                ToggleList(this,new());
                ToggleInspectorPane(this,new());Select(-1);Select(0);
                Assert(!InspectorPanel.IsVisible,"context switching respects a collapsed inspector");
                ToggleInspectorPane(this,new());
                Dialog("caption-review",ReviewCaptions);
                SwitchPreviewTab(CleanView,new());
                Assert(CleanPreview.Visibility==Visibility.Visible,"clean preview tab");
                SwitchPreviewTab(EditView,new());
                await CheckPortrait(dir,Assert);
                var trimmed=await Engine.Probe(FileAt("trim.mp4"));
                var kept=trimmed with{At=1,Start=1};
                var outgoing=kept with{At=0,Transition="Dissolve",TransitionSeconds=.5};
                ApplyProject([trimmed],[outgoing,kept]);
                SeekProject(.8);
                TogglePreview(this,new());
                Assert(floatingPreview is {IsVisible:true,ResizeMode:ResizeMode.CanResize} && IsEnabled &&
                    ReferenceEquals(layers[0].Clip,outgoing),"movable preview keeps editor and player active");
                var sample=await PictureAtStart(kept);
                Assert(sample!=null && sample!=trimmed.Poster,"trim-aware thumbnail");
                for(int n=0;n<80 && (layers[0].Opening || upcoming[0].Opening);n++)await Task.Delay(50);
                await Task.Delay(350);
                Assert(upcoming[0].Player!.Position.TotalSeconds>=.99 && !upcoming[0].Running &&
                    layers[0].Player!.Position.TotalSeconds>=1,$"warm decoder never seeks before trim ({upcoming[0].Player!.Position}, {layers[0].Player!.Position}, {upcoming[0].Opening}, {layers[0].Failed}, {upcoming[0].Failed})");
                SeekProject(.1);SeekProject(.8);
                for(int n=0;n<60 && layers[0].SeekStill==null;n++)await Task.Delay(50);
                Assert(layers[0].SeekStill!=null && layers[0].Player!.Visibility==Visibility.Hidden,"rapid paused seeks cover the trimmed decoder");
                StartPlayback();
                for(int n=0;n<60 && cursor<1.1;n++)await Task.Delay(50);
                var cutPosition=layers[0].Player!.Position.TotalSeconds;
                Pause();await Task.Delay(150);
                Assert(cutPosition>=.99 && cursor>=1.1 && layers[0].Clip==kept && layers[0].Player!.Position.TotalSeconds>=1,$"shared preview clock at cut ({cursor}, {cutPosition}, {layers[0].Player!.Position}, {layers[0].Clip==kept})");
                floatingPreview!.Close();
                Assert(floatingPreview==null && !playing,"close floating preview");
                await Engine.Render([outgoing,kept],FileAt("retained.mp4"),320,180);
                var title=new Clip("",2,false,0,1){Kind="Text",Art=new ArtSpec("Intro")};
                var outro=title with{At=1,Art=new ArtSpec("Outro",FontSize:56)};
                var locked=title with{At=2,IsLocked=true};
                ApplyProject([],[title,outro,locked]);
                Select(0);
                Dialog("text-motion",()=>TextMotionDialog(title));
                ApplySharedAnimation(title with{Animation=new TextAnimation(Enter:"Bounce",Loop:"Pulse")},true);
                Assert(clips[1].Animation==clips[0].Animation && clips[1].Animation?.Enter=="Bounce" &&
                    clips[1].Art==outro.Art && clips[2]==locked,"all titles preserve style and skip locks");
                Undo(this,new());
                Assert(clips.SequenceEqual([title,outro,locked]),"undo title motion");
                Assert(CheckNews103(dir),"What’s New version gate");
                Dialog("whats-new",ShowWhatsNew);
                Dialog("update-options",()=>CheckForUpdates(this,new()));
                Assert(new UpdateOptions(Skip:"10.4").Hidden(new(10,4)) &&
                       !new UpdateOptions(Skip:"10.4").Hidden(new(10,5)) &&
                       new UpdateOptions(Snoozed:"10.4",RemindUtc:DateTime.UtcNow.AddDays(1)).Hidden(new(10,4)),
                       "skip and snooze are version specific");
                Assert(CheckUpdates10(),"update feed validation");
                Assert(Title.Contains("DVideoEditor") && Icon!=null,"DVideoEditor branding");
                var picture=await Engine.Probe(FileAt("sample.png"));
                Assert(CheckPerformance9(picture),"14,400 clip lookup and still cache");
                Assert(FrameMask.Check(),"frame geometry");
                Assert(CheckLayers9(video,picture),"layer ordering, background, lock, visibility and undo");
                Assert(await CheckProjects(dir),"ordered layers reopen");
                var importFile=FileAt("sample-legacy.luma");
                AtomicWrite(importFile,Snapshot());
                var original=File.ReadAllText(importFile);
                await OpenPath(importFile);
                Assert(projectPath==null && Destination("Example").DefaultExt.TrimStart('.')=="dvideo" &&
                    File.ReadAllText(importFile)==original,"legacy import saves as a new .dvideo file");
                Select(0,.5);Dialog("crop",CropDialog);
                var menu=BuildMenu(0,cursor,0);
                menu.PlacementTarget=Handles;menu.IsOpen=true;
                try{
                    menu.UpdateLayout();
                    var first=(System.Windows.Controls.MenuItem)menu.Items[0];
                    var symbol=(FrameworkElement)first.Template.FindName("Symbol",first);
                    Assert(symbol.Visibility==Visibility.Collapsed && Icon!=null,"no empty icon gutter and app icon loaded");
                    var screenshot=new RenderTargetBitmap((int)menu.ActualWidth,(int)menu.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    screenshot.Render(menu);
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(screenshot));
                    using var output=File.Create(FileAt("menu.png"));png.Save(output);
                }finally{menu.IsOpen=false;}
                var b=new TransformSpec(100,100,320,180);
                var bigger=ScaledBox(b,1.5);
                Assert(bigger.W==480 && bigger.H==270 && CenterOf(b)==CenterOf(bigger) && ScaledBox(bigger,1/1.5)==b,"pinch scale round trip");
                UpdateLayout();
                var point=Handles.TranslatePoint(new Point(projectWidth/2,projectHeight/2),this);
                ScaleAt(point,.7,false);FinishScale();
                Assert(Math.Abs(Current!.Bounds(projectWidth,projectHeight).W-projectWidth*.7)<.01,"scale selected layer");
                Undo(this,new RoutedEventArgs());
                Assert(Current!.Bounds(projectWidth,projectHeight).W==projectWidth,"one undo restores entire resize");
                var heart=new Clip("",2,false,0,2){Track=1,Kind="Shape",Art=new ArtSpec(Shape:"Heart"),Box=new(0,0,1920,1080)};
                var framed=FillShape(heart,video);
                var overlay=picture with{Track=0,End=2,LayerOrder=300000,Box=new(1360,620,380,380),CircleCrop=true};
                var backdrop=heart with{Track=3,LayerOrder=-3000,Art=new(Shape:"Rectangle",Color:"#294665")};
                ApplyProject([video,picture],[framed,overlay,backdrop],[new(0,"Circle"),new(1,"Heart"),new(3,"Background")]);
                Assert(await CheckProjects(dir),"frame drop and reopen");
                await Engine.Render(clips.ToArray(),FileAt("heart.mp4"),640,360,"#101820","High",default,1920,1080);
                Assert(framed.FrameShape=="Heart" && framed.Box!.Cover,"heart and circular frames");
                var effects=MotionNames.Skip(4).ToArray();
                var moves=effects.Select((effect,i)=>heart with{At=i,End=1,Enter=effect,Exit=effect,EnterSeconds=.4,ExitSeconds=.4,
                    Art=new(Shape:"Star",Color:"#FFBF39"),Box=new(630,210,660,660)}).ToArray();
                foreach(var m in moves){
                    var view=Composition.Layout(m,m.Box!);
                    ApplyMotion(view,m,m.At+.15,1920);
                    Assert(view.RenderTransform is System.Windows.Media.TransformGroup g && g.Children.Count>=2,m.Enter+" preview");
                }
                await Engine.Render(moves,FileAt("moves.mp4"),480,270,"#101820","Medium",default,1920,1080);
                Assert(File.Exists(FileAt("moves.mp4")),"all sticker motion exports");
            }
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

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

// Run with --r2-test <fixture folder>. Uses generated media and a private test folder.
public partial class Editor
{
    async Task TestR3(string folder,bool r4,bool r5)
    {
        string PathOf(string name)=>Path.Combine(folder,name);
        void Check(bool condition,string label){
            if(!condition)throw new Exception("Failed "+label);
            File.AppendAllText(PathOf("checks.log"),"PASS "+label+Environment.NewLine);
        }
        void Capture(string file,FrameworkElement? target=null){
            target??=this;
            target.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(target);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output=File.Create(PathOf(file));
            encoder.Save(output);
        }
        try{
            File.WriteAllText(PathOf("checks.log"),"");
            var e=new RoutedEventArgs();
            ApplyProject([], [BlankScene()]);
            Check(Duration==5 && Current?.Kind=="Background","starter scene");
            await LoadVideos([PathOf("clip.mp4"),PathOf("still.png"),PathOf("audio.wav"),PathOf("unknown.bad")]);
            Check(assets.Count==3 && clips.Count==3 && assets.All(a=>a.Poster!=null),"mixed batch and missing input isolation");
            Check(clips.Select(c=>c.Kind).SequenceEqual(["Video","Image","Audio"]) && clips[1].Length==5,"media kinds and still duration");
            SearchBox.Text="STILL";
            Check(Library.Items.Count==1,"case-insensitive filename search");
            SearchBox.Clear();
            FilterBox.SelectedIndex=3;
            Check(Library.Items.Count==1 && ((Clip)Library.Items[0]).Kind=="Audio","audio filter");
            FilterBox.SelectedIndex=0;
            var image=assets[1];
            AddClip(image);
            Check(clips.Count==4 && clips[1].Id==clips[3].Id,"asset reuse");
            Undo(this,e);
            Check(clips.Count==3,"undo insertion");
            Redo(this,e);
            Check(clips.Count==4,"redo insertion");
            Undo(this,e);
            Select(1);
            StartPlayback();
            await Task.Delay(200);
            Check(cursor>2,"image playback clock");
            Pause();
            SeekProject(2.5);
            Split(this,e);
            Check(clips.Count==4 && Math.Abs(clips[1].Length-.5)<.01,"split still");
            Undo(this,e);
            Check(clips.Count==3 && clips[1].Length==5,"undo split");
            var missing=await RestoreAsset(image with {FilePath=PathOf("absent.png")});
            Check(missing.Missing,"missing media detection");
            ChangeAsset(image,missing);
            RelinkAsset(missing,image);
            Check(clips[1].Id==image.Id && !clips[1].Missing && clips[1].Length==5,"relink preserves timing");
            Check(clips[2].Track<0 && clips[2].At==0,"audio on separate track");
            Select(0);
            Rate.SelectedIndex=3;
            ApplyTiming(this,e);
            Check(clips[0].Length==1 && clips[1].At==2,"speed with ripple off");
            Undo(this,e);
            Ripple.IsChecked=true;
            Select(0);
            Rate.SelectedIndex=3;
            ApplyTiming(this,e);
            Check(clips[0].Length==1 && clips[1].At==1 && clips[2].At==0,"main-only ripple");
            Undo(this,e);
            Ripple.IsChecked=false;
            int overlay=NewTrack(false);
            PlaceClip(image,overlay,.5);
            Check(clips.Count==4 && clips[3].Track==overlay,"overlay insertion");
            PlaceClip(image,overlay,1);
            Check(clips.Count==4,"reject collision");
            tracks[0]=tracks[0] with{Locked=true};
            Select(0);
            Remove(this,e);
            Check(clips.Count==4,"locked track");
            tracks[0]=tracks[0] with{Locked=false};
            selection.Add(3);
            Remove(this,e);
            Check(clips.Count==2,"multi-select delete");
            Undo(this,e);
            Check(clips.Count==4 && selection.SetEquals(new[]{0,3}),"multi-select undo");
            Select(0);
            Check(Math.Abs(Magnet(2.015)-2)<.0001,"edge snapping");
            SeekProject(.5);
            TrimEnd(this,e);
            Check(clips[0].End==.5 && clips[1].At==2,"non-ripple trim retains gap");
            Undo(this,e);
            SeekProject(1);
            Check(layers.Count==2,"active video and image layers");
            int overlayIndex=tracks.FindIndex(t=>t.Id==overlay);
            tracks[overlayIndex]=tracks[overlayIndex] with{Hidden=true};
            RefreshPreview(true);
            Check(!layers.ContainsKey(overlay),"hidden overlay");
            tracks[overlayIndex]=tracks[overlayIndex] with{Hidden=false};
            projectWidth=1080; projectHeight=1920; UpdateStage();
            Check(Stage.Height>Stage.Width,"portrait project");
            projectWidth=1080; projectHeight=1080; UpdateStage();
            Check(Stage.Height==Stage.Width,"square project");
            projectWidth=1920;projectHeight=1080;UpdateStage();
            Select(0);
            Fit(this,e);
            await Task.Delay(450);
            Capture("editor.png");
            bool pickerOk=false;
            _=Dispatcher.InvokeAsync(()=>{
                var dialog=OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.Title=="Export video");
                if(dialog==null)return;
                try{
                    var boxes=((System.Windows.Controls.StackPanel)dialog.Content).Children
                        .OfType<System.Windows.Controls.ComboBox>().ToArray();
                    pickerOk=boxes.Length==3 && boxes[0].Items.Count==3 && boxes[1].Items.Count==3 &&
                        boxes[2].SelectedIndex==1 && boxes[2].Items.Cast<string>().SequenceEqual(["Low","Medium","High"]);
                }finally{dialog.Close();}
            },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Export(this,e);
            Check(pickerOk,"export dialog formats, resolutions and quality defaults");
            Width=1280;Height=720;
            await Task.Delay(200);
            Capture("small.png");
            var sample=new[]{clips[0] with{End=1,Speed=2},clips[1] with{At=.5,End=1},
                clips[2] with{At=.25},clips[3] with{At=1,End=.5},BlankScene() with{At=1.5,End=.5}};
            await Engine.Render(sample,PathOf("low.mov"),640,360,"#116677","Low");
            await Engine.Render(sample,PathOf("high.webm"),640,360,"#116677","High");
            await Engine.Render(sample,PathOf("portrait.mp4"),1080,1920,"#116677");
            Check(File.Exists(PathOf("portrait.mp4")),"portrait mixed MP4");
            foreach(var ext in new[]{"mp4","mov","webm"}){
                long last=0;
                foreach(var quality in new[]{"Low","Medium","High"}){
                    var dest=PathOf($"quality-{quality}.{ext}");
                    await Engine.Render([clips[0]],dest,640,360,"#116677",quality);
                    var bytes=new FileInfo(dest).Length;
                    Check(bytes>last,$"{ext} {quality} quality ({bytes} bytes)");
                    last=bytes;
                }
            }
            Check(await CheckProjects(folder),"project save and reopen");
            Check(await CheckCaptions(folder),"SRT sorting, Unicode, invalid input, overlaps and edited text");
            var baseVideo=assets[0];
            var picture=assets[1];
            ApplyProject([baseVideo,picture],[baseVideo]);
            InsertGraphic("Shape",new ArtSpec(Shape:"Rounded rectangle",Color:"#091D37",Stroke:"#8EF4CE",StrokeWidth:6),new(220,230,1480,440,0,.92));
            InsertGraphic("Text",new ArtSpec("LUMA STUDIO",FontSize:138,Bold:true,Color:"#A5F6DC"),new(300,280,1320,320));
            Check(HitLayer(new Point(960,460))==2,"topmost layer hit");
            var title=Current!;
            ModifyCurrent(title with{Box=title.Box! with{Rotation=12,Opacity=.75}});
            Undo(this,e);
            Check(Current?.Box==title.Box,"transform undo");
            Redo(this,e);
            Check(Current?.Box?.Rotation==12,"transform redo");
            Undo(this,e);
            var raw=string.Join("\n\n",Enumerable.Range(0,30).Select(i=>$"{i+1}\n{SrtTime(i)} --> {SrtTime(i+1)}\nLine {i+1}"));
            int lane=CreateCaptionTrack(ParseSrt(raw).cues);
            Check(CuesFor(lane).Count()==30,"import 30 cues");
            Undo(this,e);
            Check(clips.Count==3,"single undo for caption batch");
            Redo(this,e);
            SeekProject(1);
            Check(layers[lane].Clip.Art?.Text=="Line 2","half-open cue boundary");
            Pick(3);
            ModifyCurrent(Current! with{StyleOverride=true});
            StyleCaptions(BaseCaption with{Color="#FABE21"});
            Check(clips[3].Art?.Color=="#FFFFFF" && clips[4].Art?.Color=="#FABE21","caption style overrides");
            Check(await CheckProjects(folder),"R3 text shapes and captions survive reopen");
            var media=picture with{At=0,End=2,Track=1,Box=new TransformSpec(1410,50,340,290,18,.85,true,.1,.1,.8,.8)};
            var plate=clips[1] with{Track=2,End=2};
            var heading=clips[2] with{Track=3,End=2};
            var line=clips[3] with{Track=4};
            var line2=clips[4] with{Track=4};
            ApplyProject([baseVideo,picture],[baseVideo,media,plate,heading,line,line2],
                [new(0,"Main video"),new(1,"Inset"),new(2,"Title plate"),new(3,"Title"),new(4,"Lyrics")]);
            Pick(3);
            safeCheck.IsChecked=true;
            UpdateCanvasTools();
            Fit(this,e);
            await Task.Delay(400);
            Capture("r3-workspace.png");
            await Engine.Render(clips.ToArray(),PathOf("layers.mp4"),1280,720,"#101820","Medium",default,1920,1080);
            Check(File.Exists(PathOf("layers.mp4")),"scaled composite export");
            await Engine.Render([plate,heading,line,line2],PathOf("art.webm"),640,360,"#101820","Medium",default,1920,1080);
            Check(File.Exists(PathOf("art.webm")),"graphics-only export");
            ToggleMediaPane(this,e);
            ToggleInspectorPane(this,e);
            Check(MediaPanel.Visibility==Visibility.Collapsed && InspectorPanel.Visibility==Visibility.Collapsed,"collapse panels");
            ToggleMediaPane(this,e);
            ToggleInspectorPane(this,e);
            Check(MediaPanel.Visibility==Visibility.Visible && InspectorPanel.Visibility==Visibility.Visible,"restore panels");
            if(r4){
                var a=baseVideo with{End=1,Transition="Dissolve",TransitionSeconds=.5};
                var b=picture with{At=1,End=1,Track=0};
                ApplyProject([baseVideo,picture],[a,b]);
                Select(0,.5);
                Check(CanTransition(0) && !CanTransition(1),"adjacent transition");
                bool Offers(string label)=>BuildMenu(Index,cursor,0).Items.OfType<System.Windows.Controls.MenuItem>().Any(m=>Equals(m.Header,label));
                Check(Offers("Detach audio") && Offers("Split at playhead"),"video menu");
                Select(1);
                Check(!Offers("Mute") && !Offers("Detach audio"),"image menu");
                Select(0,.5);
                Check(Magnet(1.01)==1 && snappedTime==1,"snap guide");
                SelectInBox(new Rect(X(.2),Ruler+5,X(1.5)-X(.2),Row-10),false);
                Check(selection.Count==2,"marquee");
                ToggleLock();DeleteSelection(false);
                Check(clips.Count==2 && clips.All(x=>x.IsLocked),"locked selection");
                ToggleLock();CopySelection(true);
                Check(clips.Count==0,"cut selection");
                Paste(0);
                Check(selection.Count==2 && Duration==2,"paste group");
                Paste(0);Check(clips.Count==2,"reject overlap");
                Select(0);
                DeleteSelection(true,true);
                Check(clips.Count==1 && clips[0].At==0,"ripple delete");
                Undo(this,e);Select(0);DeleteSelection(false);CloseGap(0,.5);
                Check(clips[0].At==0,"close gap");
                Undo(this,e);Undo(this,e);Select(0);
                ToggleMute();Check(clips[0].Muted,"mute");ToggleMute();
                DetachAudio();
                Check(clips.Count==3 && clips[0].Muted && clips[2].Kind=="Audio" && !clips[2].Muted,"detach audio");
                tracks[1]=tracks[1] with{Solo=true};
                Check(TrackSilent(0) && !TrackSilent(-1),"solo");
                tracks[1]=tracks[1] with{Solo=false};
                var music=clips[2] with{Volume=.8,Duck=true,FadeIn=.5,FadeOut=.25};
                Check(Math.Abs(AudioMix.Level(music,.25,[music,a],TrackSilent)-.1)<Eps,"fade and duck gain");
                clips[2]=music with{LabelColor="#76BBFF"};
                Check(await CheckProjects(folder),"R4 project round trip");
                Select(0,.75);Fit(this,e);await Task.Delay(750);
                Capture("r4-workspace.png");
                await Engine.Render(clips.ToArray(),PathOf("mix.mp4"),640,360,"#101820","Medium");
                foreach(var fx in TransitionFx.Names.Skip(1)){
                    await Engine.Render([a with{Transition=fx},b],PathOf(fx+".mp4"),320,180,"#101820","Low");
                    Check(File.Exists(PathOf(fx+".mp4")),fx+" export");
                }
            }
            if(r5){
                projectWidth=1920;projectHeight=1080;
                ApplyProject([baseVideo,picture],[BlankScene()]);
                Check(CheckTemplates(picture,baseVideo),"templates insert, replace, adapt and undo");
                var motionDoc=DesignProject(designs[1]);
                Check(InspectExport(DesignProject(designs[0])).index>=0 && InspectExport(motionDoc).error=="","slot preflight");
                ApplyProject(motionDoc.Media,motionDoc.Timeline,motionDoc.Tracks);
                SeekProject(1);Fit(this,e);await Task.Delay(200);
                Capture("r5-workspace.png");
                void InspectDialog(string file,RoutedEventHandler open){
                    bool shown=false;
                    _=Dispatcher.InvokeAsync(()=>{
                        var dialog=OwnedWindows.Cast<Window>().First(w=>w.IsVisible);
                        try{Capture(file+".png",(FrameworkElement)dialog.Content);shown=true;}
                        finally{dialog.Close();}
                    },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    open(this,e);
                    Check(shown,file+" dialog");
                }
                InspectDialog("templates",Templates);
                InspectDialog("resize",ResizeCopy);
                Select(2,.75);
                InspectDialog("motion",MotionClick);
                InspectDialog("export",Export);
                var copy=Reframed(1080,1920);
                Check(copy.Timeline[1].Box!.W==clips[1].Box!.W*1080/1920 && copy.Timeline[1].At==clips[1].At &&
                    copy.Width==1080 && projectWidth==1920 && clips[1]==motionDoc.Timeline[1],"resize copy and preserve original");
                Check(await CheckExportJobs(folder),"export cancel, snapshot retry and isolation");
                var overlayTitle=heading with{Enter="Slide",Exit="Fade"};
                var sequence=new[]{baseVideo with{End=1,Transition="Dissolve"},picture with{Track=0,At=1,End=1},
                    plate with{Enter="Zoom"},overlayTitle,line,line2};
                ApplyProject([baseVideo,picture],sequence.ToList(),[new(0,"Video"),new(2,"Plate"),new(3,"Title"),new(4,"Lyrics")]);
                Check(await CheckProjects(folder),"motion project round trip");
                var tooLarge=false;
                try{await Engine.Render(sequence,PathOf("large.mp4"),3840,2160);}catch(ArgumentException){tooLarge=true;}
                Check(tooLarge,"reject 4K");
                foreach(var (w,h) in new[]{(1920,1080),(1080,1920),(1080,1080)}){
                    var size=ExportSize(w,h,2);
                    var layers5=Reframed(w,h).Timeline;
                    if(w==1920)layers5.Add(picture with{Track=0,At=2,Duration=28,End=28});
                    await Engine.Render(layers5.ToArray(),PathOf($"size-{w}-{h}.mp4"),size.width,size.height,"#101820","High",default,w,h);
                    Check(true,$"2K {size.width} x {size.height}");
                }
                await Engine.Render(motionDoc.Timeline.ToArray(),PathOf("title.mp4"),640,360,"#101820","Medium",default,1920,1080);
                Check(true,"animated template render");
            }
            Check(await CheckRecovery(folder),"autosave, recovery and external change protection");
            Application.Current.Shutdown(0);
        }catch(Exception ex){
            File.AppendAllText(PathOf("checks.log"),ex.ToString());
            Application.Current.Shutdown(1);
        }
    }
}

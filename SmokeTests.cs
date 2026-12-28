using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Luma;

// Run with --r2-test <fixture folder>. Uses generated media and a private test folder.
public partial class Editor
{
    async Task CheckDraggedAudio(string folder,Action<bool,string> check){
        foreach(string file in new[]{"audio.wav","voice.mp3","voice.m4a"}){
            ApplyProject([], [BlankScene()]);
            int lane=NewTrack(true);
            await LoadVideos([Path.Combine(folder,file)],lane,0,true);
            await LoadVideos([Path.Combine(folder,"clip.mp4")],0,0,true);
            if(file=="voice.mp3"){
                var saved=Path.Combine(folder,"paused.dvideo");
                AtomicWrite(saved,Snapshot());
                await OpenPath(saved);
                check(Status.Text=="Project opened","reopen video with narration");
            }
            var audio=layers[lane];
            var video=layers[0];
            check(clips.Count==2 && audio.Clip.Kind=="Audio" && video.Clip.Kind=="Video","separate tracks "+file);
            for(int n=0;n<100 && (audio.Opening || video.Opening);n++)await Task.Delay(30);
            await Task.Delay(250);
            check(!playing && cursor==0 && !audio.Opening && !video.Opening &&
                  audio.AudioPlayer!.IsMuted && video.Player!.IsMuted && audio.AudioPlayer.Position.TotalSeconds<.08,
                  "silent paused import or reopen "+file);
            PlayButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for(int i=0;i<100 && cursor<.6;i++)await Task.Delay(50);
            check(playing && cursor>=.6 && !video.Failed && video.Running && video.Player!.Position.TotalSeconds>.05,
                "video advances with dropped "+file);
            check(!audio.Failed && audio.Running && audio.AudioPlayer!.DecodedBytes>0 && audio.AudioPlayer.Position.TotalSeconds>.05,
                "dropped voice track advances "+file);
            Pause();
            SeekProject(.1);
            audio.Opening=true;
            StartPlayback();
            await Task.Delay(250);
            check(cursor>.15 && video.Running,"video continues during delayed audio load");
            audio.Opening=false;
            SyncPreview(true);
            check(audio.Running,"late audio resumes");
            Pause();
        }
        ApplyProject([], [BlankScene()]);
        await LoadVideos([Path.Combine(folder,"clip.mp4")],0,0,true);
        string[] sounds=["audio.wav","voice.mp3","voice.m4a"];
        await LoadVideos(sounds.Select(x=>Path.Combine(folder,x)).ToArray(),0,0,true);
        check(clips.Count==4 && clips.Select(c=>c.Track).Distinct().Count()==4 && clips.All(c=>c.At==0),"parallel drop creates separate tracks");
        Undo(this,new());
        check(clips.Count==1 && tracks.Count==1,"undo all dropped tracks");
        for(int i=0;i<3;i++)await LoadVideos([Path.Combine(folder,sounds[i])],i==0?0:-1,i*.2,true);
        SeekProject(0);StartPlayback();
        for(int i=0;i<100 && cursor<.8;i++)await Task.Delay(30);
        check(cursor>=.8 && layers.Count==4 && layers.Values.All(l=>l.Running && !l.Failed && !l.Opening),
            "staggered playback with three overlapping voice layers and video");
        Pause();
        await Engine.Render(clips.ToArray(),Path.Combine(folder,"overlap.mp4"),320,180);
    }
    async Task TestR3(string folder,bool r4,bool r5,bool r6,bool r7)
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
            if(r6){await CheckAudioContinuity(folder,Check);await CheckDraggedAudio(folder,Check);ApplyProject([], [BlankScene()]);}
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
            InsertGraphic("Text",new ArtSpec("ALPINE LIGHT",FontSize:138,Bold:true,Color:"#A5F6DC"),new(300,280,1320,320));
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
            var beforeStyles=clips.ToArray();
            ExtendSelection(6,System.Windows.Input.ModifierKeys.Shift);
            ExtendSelection(5,System.Windows.Input.ModifierKeys.Control);
            Check(selection.SetEquals([3,4,6]),"Shift range and Ctrl toggle");
            var animatedCue=clips[Index] with{Animation=new TextAnimation(Enter:"Pop",Unit:"Karaoke",Timing:"0,0.4"),EnterSeconds=.3};
            ApplySharedAnimation(animatedCue,false);
            Check(selection.All(i=>clips[i].Animation?.Enter=="Pop") && clips[5]==beforeStyles[5],"animate selected captions");
            Undo(this,e);
            ApplySharedAnimation(animatedCue,true);
            Check(CuesFor(lane).All(x=>x.Animation?.Enter=="Pop" && x.EnterSeconds==.3) &&
                clips[Index].Animation?.Timing=="0,0.4" && clips[5].Animation?.Timing=="" &&
                clips[2]==beforeStyles[2],"all captions keep independent word timing and exclude titles");
            Undo(this,e);
            Check(clips.SequenceEqual(beforeStyles),"one undo restores all animations");
            var shared=BaseCaption with{PadX=0,PadY=0,Color="#ABCDEF"};
            ApplyTextStyle(shared);
            Check(selection.All(i=>clips[i].Art!.Color==shared.Color) && clips[5]==beforeStyles[5],"style selection only");
            Undo(this,e);
            Check(clips.SequenceEqual(beforeStyles),"single undo for formatting");
            Pick(3);
            ApplyTextStyle(shared,true);
            Check(CuesFor(lane).All(c=>!c.StyleOverride && c.Art==shared with{Text=c.Art!.Text}) &&
                clips.Zip(beforeStyles).All(pair=>pair.First.Art?.Text==pair.Second.Art?.Text &&
                    pair.First.At==pair.Second.At && pair.First.Length==pair.Second.Length && pair.First.Box==pair.Second.Box),
                "all captions including overrides retain words, timing and position");
            Rect BackgroundBounds(ArtSpec art){
                var root=(System.Windows.Controls.Grid)Artwork.Create(clips[3] with{Art=art with{Text="Line one\nTwo"}},new TransformSpec(0,0,800,300));
                return root.Children[0].Clip.Bounds;
            }
            var tight=BackgroundBounds(shared);
            var padded=BackgroundBounds(shared with{PadX=10,PadY=4});
            var wide=BackgroundBounds(shared with{BackgroundFit="Full width"});
            Check(tight.Width>0 && tight.Width<500 && Math.Abs(padded.Width-tight.Width-20)<.01 &&
                Math.Abs(padded.Height-tight.Height-8)<.01 && wide.Width==800 && wide.Height==tight.Height,"fit, padding and full width");
            Undo(this,e);
            Check(clips.SequenceEqual(beforeStyles),"undo all captions including overrides");
            static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root){
                foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){
                    yield return child;
                    foreach(var nested in Descendants(child))yield return nested;
                }
            }
            var picker=TitlePanel.Children.OfType<DockPanel>().Last().Children.OfType<Button>().Single();
            var choose=Dispatcher.InvokeAsync(()=>{
                var popup=OwnedWindows.Cast<Window>().First(w=>w.IsVisible);
                try{
                    var controls=Descendants(popup).ToList();
                    controls.OfType<TextBox>().First(b=>Equals(b.ToolTip,"Hex")).Text="#1278AB";
                    controls.OfType<Button>().First(b=>b.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }finally{if(popup.IsVisible)popup.Close();}
            },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await choose;
            Check(Current?.Art?.Background=="#1278AB","one color confirmation updates inspector and project");
            Undo(this,e);
            Zoom.Value=2;UpdateLayout();
            var screen=Rail.PointToScreen(new Point(40,40));
            bool handled=false;
            ZoomMessage(IntPtr.Zero,0x20E,new IntPtr(120<<16),new IntPtr(((int)screen.Y<<16)|((int)screen.X&65535)),ref handled);
            UpdateLayout();
            Check(handled && Rail.HorizontalOffset>0,"native horizontal timeline scroll");
            Zoom.Value=0;Rail.ScrollToLeftEnd();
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
                        try{Capture(file+".png",dialog);shown=true;}
                        finally{dialog.Close();}
                    },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    open(this,e);
                    Check(shown,file+" dialog");
                }
                InspectDialog("templates",Templates);
                InspectDialog("resize",ResizeCopy);
                Select(2,.75);
                InspectDialog("motion",MotionClick);
                if(r7){
                    InspectDialog("styles",(_,_)=>StyleGallery());
                    InspectDialog("fonts",(_,_)=>BrowseFonts());
                }
                InspectDialog("export",Export);
                if(r6){
                    InspectDialog("picker",BackgroundClick);
                    InspectDialog("transitions",(_,_)=>{
                        ApplyProject([baseVideo,picture],[baseVideo,picture with{At=2}]);
                        EditTransition(0);
                        ApplyProject(motionDoc.Media,motionDoc.Timeline,motionDoc.Tracks);
                    });
                }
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
            if(r6){
                ApplyProject([picture,baseVideo],[BlankScene()]);
                Check(CheckEditing6(picture,baseVideo),"image and text commands");
                ApplyProject([baseVideo],[baseVideo]);
                await Run(()=>AddVoiceover(PathOf("audio.wav"),.25));
                for(int i=0;i<60 && (layers[-1].Opening || !ready);i++)await Task.Delay(50);
                Check(layers[-1].AudioPlayer!=null && !layers[-1].Opening && !layers[-1].Failed,"voiceover WAV opened");
                Play(this,e);
                await Task.Delay(500);
                Check(cursor>.35 && layers[-1].Running && layers[0].Running,"video and saved voiceover play together");
                for(int i=0;i<60 && playing;i++)await Task.Delay(50);
                Check(!playing && cursor==Duration,"voiceover playback reaches end");
                Play(this,e);
                for(int i=0;i<60 && cursor<.4;i++)await Task.Delay(50);
                Check(playing && cursor>=.4 && cursor<1.25 && layers[0].Running,"replay after voiceover completes");
                Pause();
                ApplyProject([], [BlankScene()]);
                await LoadVideos([PathOf("photo.jpg")],0,2);
                Check(clips.Count==1 && clips[0].Kind=="Image" && clips[0].At==2,"JPEG drop at pointer");
                var still=clips[0] with{At=0,Duration=MaxSeconds,End=MaxSeconds};
                Check(Replace(still),"extend JPEG to four hours");
                Fit(this,e);
                SeekProject(MaxSeconds-1d/30);
                Check(Clock(MaxSeconds)=="04:00:00:00" && X(MaxSeconds)<Rail.ViewportWidth &&
                    InspectExport(Snapshot()).error=="" && await CheckProjects(folder),"four hour timeline fit, preflight and save");
                var extra=still with{Duration=MaxSeconds+1,End=MaxSeconds+1d/30};
                Check(!Replace(extra) && InspectExport(Snapshot() with{Timeline=[extra]}).index==0,"reject one extra frame");
                Capture("long-project.png");
                var first=baseVideo with{End=1,Transition="Push",Direction="Right",TransitionEase=true,FadeColor="#AABBCC"};
                var second=baseVideo with{At=1,Start=1};
                ApplyProject([baseVideo],[first,second]);
                Select(0,.3);Fit(this,e);
                Check(await CheckProjects(folder),"transition state round trip");
                for(int i=0;i<80 && !ready;i++)await Task.Delay(100);
                StartPlayback();
                for(int i=0;i<100 && cursor<1.25;i++)await Task.Delay(50);
                Pause();
                Check(cursor>=1.25 && layers[0].Clip==second && !layers[0].Failed,"play through video transition");
                Capture("r6-workspace.png");
                var leftImage=picture with{At=0,End=1,Track=0};
                var rightImage=leftImage with{At=1};
                foreach(var (name,a,b) in new[]{
                    ("video-video",first,second),("image-video",leftImage with{Transition="Slide",Direction="Down"},second),
                    ("image-image",leftImage with{Transition="Circle",Direction="In"},rightImage),
                    ("video-image",first with{Transition="Wipe",Direction="Up"},rightImage)}){
                    await Engine.Render([a,b],PathOf(name+".mp4"),320,180,"#000000","Low");
                    Check(true,name+" join");
                }
            }
            if(r7){
                Check(CheckStyles7(),"36 style presets and mixed formatting");
                Check(TextMotion.UnitCount("A👩‍🚀e\u0301","Character")==3 && !TextMotion.Valid(new(Timing:".3,.2")),"Unicode character boundaries and timing validation");
                var rich=System.Text.Json.JsonSerializer.Serialize(new[]{new SpanStyle(5,6,"#FFCE58","Georgia",1,true,true,false)});
                var animated=heading with{Art=heading.Art! with{Rich=rich,Effects=new TextEffects(Gradient:"#E69152",Width:4,Radius:6)},
                    Animation=new TextAnimation(Enter:"Bounce",Exit:"Wipe",Unit:"Character",Loop:"Float"),EnterSeconds=1,ExitSeconds=.5};
                var lyrics=line with{Duration=2,End=2,Art=line.Art! with{Text="Sing it together"},Animation=new TextAnimation(Unit:"Karaoke",Timing:"0,.5,1.1")};
                ApplyProject([baseVideo],[baseVideo,animated,lyrics],[new(0,"Video"),new(3,"Title"),new(4,"Lyrics")]);
                Select(1,.75);
                Check(await CheckProjects(folder),"R7 style and timing project round trip");
                await Engine.Render(clips.ToArray(),PathOf("typography.mp4"),640,360,"#101820","Medium",default,1920,1080);
            }
            Check(await CheckRecovery(folder),"autosave, recovery and external change protection");
            Application.Current.Shutdown(0);
        }catch(Exception ex){
            File.AppendAllText(PathOf("checks.log"),ex.ToString());
            Application.Current.Shutdown(1);
        }
    }
}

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
    async Task TestR2(string folder)
    {
        string PathOf(string name)=>Path.Combine(folder,name);
        void Check(bool condition,string label){
            if(!condition)throw new Exception("Failed "+label);
            File.AppendAllText(PathOf("checks.log"),"PASS "+label+Environment.NewLine);
        }
        void Capture(string file){
            UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(this);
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
                    pickerOk=boxes.Length==3 && boxes[0].Items.Count==3 && boxes[1].Items.Count==2 &&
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
            ToggleMediaPane(this,e);
            ToggleInspectorPane(this,e);
            Check(MediaPanel.Visibility==Visibility.Collapsed && InspectorPanel.Visibility==Visibility.Collapsed,"collapse panels");
            ToggleMediaPane(this,e);
            ToggleInspectorPane(this,e);
            Check(MediaPanel.Visibility==Visibility.Visible && InspectorPanel.Visibility==Visibility.Visible,"restore panels");
            Check(await CheckRecovery(folder),"autosave, recovery and external change protection");
            Application.Current.Shutdown(0);
        }catch(Exception ex){
            File.AppendAllText(PathOf("checks.log"),ex.ToString());
            Application.Current.Shutdown(1);
        }
    }
}

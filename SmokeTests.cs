using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

// Run with --r1-test <fixture folder>. Uses generated media and a private test folder.
public partial class Editor
{
    async Task TestR1(string folder)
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
            Check(Duration==5 && staticFrame,"starter scene");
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
            AddClip(image,1);
            Check(clips.Count==4 && clips[1].Id==clips[2].Id,"asset reuse");
            Undo(this,e);
            Check(clips.Count==3,"undo insertion");
            Redo(this,e);
            Check(clips.Count==4,"redo insertion");
            Undo(this,e);
            Select(1);
            StartPlayback();
            await Task.Delay(200);
            Check(Position>0,"image playback clock");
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
            projectWidth=1080; projectHeight=1920; UpdateStage();
            Check(Stage.Height>Stage.Width,"portrait project");
            projectWidth=1080; projectHeight=1080; UpdateStage();
            Check(Stage.Height==Stage.Width,"square project");
            projectWidth=1920;projectHeight=1080;UpdateStage();
            Select(0);
            Fit(this,e);
            await Task.Delay(450);
            Capture("editor.png");
            Width=1280;Height=720;
            await Task.Delay(200);
            Capture("small.png");
            var sample=clips.Select(c=>c with {End=.5}).Append(BlankScene() with {End=.5}).ToArray();
            await Engine.Render(sample,PathOf("portrait.mp4"),1080,1920,"#116677");
            Check(File.Exists(PathOf("portrait.mp4")),"portrait mixed MP4");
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

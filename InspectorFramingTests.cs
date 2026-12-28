using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Luma;
public partial class Editor
{
    async Task CheckInspectorFraming(string dir,Clip video,Action<bool,string> check){
        var first=video with{End=.5};
        ApplyProject([video],[first,video with{At=.5,Start=.5,End=1.5},video with{At=1.5,Start=1.5}]);
        ResizeCurrent(Reframed(Snapshot(),1080,1920,CanvasLayout.Fill));
        Select(1,.25);
        ShowClip(this,new());InspectorScroll.ScrollToTop();UpdateLayout();
        var buttons=FramingButtons.Children.OfType<Button>().ToDictionary(b=>(string)b.Content);
        check(VisualActions.IsVisible && buttons.Count==6 && AutoPortrait.IsEnabled,"video inspector framing shortcuts");
        var before=clips.ToArray();
        void Click(string label){
            var button=buttons[label];
            check(button.IsVisible && button.IsEnabled,"available "+label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Click("Fit with blur");
        check(clips[0]==before[0] && clips[2]==before[2] && clips[1].Frame is {Backdrop:"Blur",H:>.31 and <.32}
            && clips[1].Box is {CropW:1,CropH:1},"full landscape shot in just the middle of a portrait sequence");
        Fit(this,new());
        await Task.Delay(250);
        foreach(string mode in new[]{"dark","light"}){
            UpdateLayout();
            var surface=(FrameworkElement)Content;
            var bmp=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(surface);
            var origin=InspectorPanel.TranslatePoint(new Point(),surface);
            var end=VisualActions.TranslatePoint(new Point(0,VisualActions.ActualHeight),surface);
            var area=new Int32Rect((int)origin.X,(int)origin.Y,Math.Min((int)InspectorPanel.ActualWidth,bmp.PixelWidth-(int)origin.X),
                Math.Min((int)InspectorPanel.ActualHeight,(int)(end.Y-origin.Y)+5));
            var panel=new CroppedBitmap(bmp,area);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(panel));
            using var file=File.Create(Path.Combine(dir,"framing-"+mode+".png"));encoder.Save(file);
            ToggleTheme(this,new());
        }
        await Engine.Render(clips.ToArray(),Path.Combine(dir,"preset-portrait.mp4"),180,320,"#000000","High",default,1080,1920);
        Undo(this,new());check(clips.SequenceEqual(before),"one undo restores middle clip");
        Click("Smart crop");
        check(clips[1].Portrait?.Valid==true && clips[1].Frame?.Ratio==9d/16,"smart preset analyzes a single video");
        Undo(this,new());
        SelectTrackClips(0);
        check(!AutoPortrait.IsEnabled,"multi-selection excludes automatic subject tracking");
        Click("Fit with blur");
        check(clips.All(c=>c.Frame?.Backdrop=="Blur"),"inspector applies blur to selection");
        Undo(this,new());Undo(this,new());
        check(projectWidth==1920 && projectHeight==1080,"restore canvas after inspector test");
    }
}

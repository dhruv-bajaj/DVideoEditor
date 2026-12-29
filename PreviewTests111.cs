using System;
using System.IO;
using System.Threading.Tasks;

namespace Luma;
public partial class Editor
{
    async Task CheckPipeline111(string dir,Clip video,Action<bool,string> check){
        var saved=Perf;
        try{
            Perf=Perf with{Compatibility=false,Quality="Half",FullPaused=true,HardwareDecode=false,UseProxies=false};
            ApplyProject([video],[video]);
            OpenTool("Media");UpdateLayout();
            var card=(System.Windows.Controls.ListBoxItem)Library.ItemContainerGenerator.ContainerFromIndex(0);
            check(card.ActualHeight is >65 and <160 && card.ActualWidth<=Library.ActualWidth/2+1,
                  $"single imported media card stays compact ({card.ActualWidth} × {card.ActualHeight})");
            Select(0,.25);
            var layer=layers[video.Track];
            for(int i=0;i<160 && pictureBytes==0;i++)await Task.Delay(25);
            check(layer.LiveImage?.Source!=null && pictureBytes>0,"paused source decoded into RAM");
            StartPlayback();
            for(int i=0;i<160 && (cursor<.7 || layer.Stream?.CurrentFrame<7);i++)await Task.Delay(25);
            check(playing && layer.Stream?.CurrentFrame>6 && !layer.Failed && layer.Edge*2==Math.Max(projectWidth,projectHeight)
                  && layer.AudioPlayer?.DecodedBytes>0,$"half resolution playback with source audio (playing={playing}, time={cursor}, frame={layer.Stream?.CurrentFrame}, edge={layer.Edge}, width={projectWidth}, audio={layer.AudioPlayer?.DecodedBytes}, failed={layer.Failed}, active={layer.Active})");
            Pause();
            check(layer.Stream==null && layer.Edge==Math.Max(projectWidth,projectHeight),"pause restores full resolution");
            var scene=new RenderScene(Path.Combine(dir,"sections-live"),640,360,"#202020",0,2,[video],
                new(StringComparer.OrdinalIgnoreCase){video.FilePath},1024*1024*1024L);
            var map=IndexSections(scene,default);
            await WriteSection(scene,map[0],default);
            renderParts=IndexSections(scene,default);
            Select(0,0);
            StartPlayback();
            for(int i=0;i<160 && (!showingSection || cursor<.5);i++)await Task.Delay(25);
            check(playing && showingSection && cachedImage.Source!=null && layer.Stream==null &&
                  layer.AudioPlayer?.DecodedBytes>0,"rendered section replaces live picture and keeps source audio");
            Pause();
            check(cachedImage.Parent==null,"paused preview leaves composite cache");
        }finally{
            Pause();renderParts.Clear();Perf=saved;
            ApplyProject([],[]);ClearVideoFrames();
        }
    }
}

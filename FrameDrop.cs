using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Luma;
public partial class Editor
{
    static Clip FillShape(Clip shape,Clip source){
        var name=shape.Art!.Shape;
        bool image=source.Kind=="Image";
        double length=image?shape.Length:Math.Min(shape.Length,source.Duration);
        return source with{
            Track=shape.Track,At=shape.At,Start=0,End=length,Duration=image?Math.Max(source.Duration,length):source.Duration,
            Box=shape.Box! with{Cover=true},CircleCrop=name is "Circle" or "Ellipse",
            FrameShape=name is "Circle" or "Ellipse"?"Rectangle":name,LayerOrder=shape.LayerOrder,
            Enter=shape.Enter,Exit=shape.Exit,EnterSeconds=shape.EnterSeconds,ExitSeconds=shape.ExitSeconds,Ease=shape.Ease,
            LabelColor=shape.LabelColor
        };
    }
    async Task<bool> TryFrameDrop(DragEventArgs e){
        var point=e.GetPosition(Handles);
        if(!new Rect(Handles.RenderSize).Contains(point))return false;
        int i=HitLayer(point,true);
        if(i<0 || clips[i] is not {Kind:"Shape",Box:not null,Art:not null} shape || shape.Art.Shape=="Line")return false;
        if(Locked(shape) || shape.PositionLocked){Status.Text="Unlock the shape before filling it.";return true;}
        Clip? source=null;
        if(e.Data.GetData("Luma.Media") is string id)source=assets.Find(x=>x.Id==id);
        string? path=source?.FilePath;
        if(e.Data.GetData(DataFormats.FileDrop) is string[] files){
            if(files.Length!=1){Status.Text="Drop one video or image into a shape.";return true;}
            path=files[0];source=assets.FirstOrDefault(x=>string.Equals(x.FilePath,path,StringComparison.OrdinalIgnoreCase));
        }
        if(path==null)return false;
        await Run(async ()=>{
            var media=source??await Engine.Probe(path);
            if(media.Missing || media.Kind is not ("Video" or "Image")){Status.Text="Choose an available video or image.";return;}
            var filled=FillShape(shape,media);
            if(filled.Length<1d/30-Eps){Status.Text="The media is shorter than one frame.";return;}
            Remember();
            if(!assets.Contains(media))assets.Add(media);
            clips[i]=filled;
            RefreshMedia();Select(i,Math.Max(0,Math.Min(cursor-shape.At,filled.Length-1d/30)));ProjectChanged();
            Status.Text="Frame filled. Double-click to adjust the crop.";
        });
        return true;
    }
}

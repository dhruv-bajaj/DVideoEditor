using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;
public partial class Editor
{
    void ReplaceClick(object sender,RoutedEventArgs e)=>ReplaceSlot();

    static Clip Reframe(Clip c,int w,int h,int newW,int newH){
        if(c.Kind is "Audio" or "Background" || (w==newW && h==newH))return c;
        var b=c.Bounds(w,h);
        if(c.Track==0 && c.Kind=="Shape" && c.Art?.Shape=="Rectangle" &&
           b.X==0 && b.Y==0 && b.W==w && b.H==h && b.Rotation==0)
            return c with{Box=b with{W=newW,H=newH}};
        double fit=Math.Min((double)newW/w,(double)newH/h);
        double width=Math.Max(1,b.W*fit),height=Math.Max(1,b.H*fit);
        double cx=(b.X+b.W/2)/w*newW,cy=(b.Y+b.H/2)/h*newH;
        return c with{
            Box=b with{X=cx-width/2,Y=cy-height/2,W=width,H=height},
            Art=c.Art is ArtSpec style?style with{
                FontSize=Math.Clamp(style.FontSize*fit,1,1024),
                StrokeWidth=Math.Min(512,style.StrokeWidth*fit),
                PadX=Math.Min(512,style.PadX*fit),PadY=Math.Min(512,style.PadY*fit)
            }:null
        };
    }

    enum CanvasLayout { Keep,Fit,Fill }
    SavedProject Reframed(int w,int h)=>Reframed(Snapshot(),w,h,CanvasLayout.Keep);
    static SavedProject Reframed(SavedProject original,int w,int h,CanvasLayout layout){
        Clip ResizeLayer(Clip c){
            if(layout==CanvasLayout.Keep || c.Kind is not ("Video" or "Image") ||
                c.IsLocked || c.PositionLocked || original.Tracks!.Any(t=>t.Id==c.Track && t.Locked))
                return Reframe(c,original.Width,original.Height,w,h);
            return c with{
                Box=new TransformSpec(0,0,w,h,Opacity:c.Box?.Opacity??1,Cover:layout==CanvasLayout.Fill),
                Frame=null,Portrait=null,CircleCrop=false,FrameShape="Rectangle"
            };
        }
        return original with{
            Name=original.Name+" "+w+"x"+h,Width=w,Height=h,
            Timeline=original.Timeline.Select(ResizeLayer).ToList()
        };
    }

    void OpenCopy(SavedProject doc){
        if(!CanLeave())return;
        var save=Destination(doc.Name);
        save.OverwritePrompt=false;
        save.FileOk+=(_,args)=>{
            if(!File.Exists(save.FileName) && !string.Equals(save.FileName,projectPath,StringComparison.OrdinalIgnoreCase))return;
            args.Cancel=true;
            MessageBox.Show(this,"Choose an unused file name to keep the original project.","Create project");
        };
        if(save.ShowDialog(this)!=true)return;
        try{
            var copy=doc with{Id=Guid.NewGuid().ToString("N"),Revision=1,SchemaVersion=9};
            ValidateTracks(copy);
            if(copy.Timeline.Any(c=>c.Box?.IsValid()==false))throw new InvalidDataException("A layer is too large. Reduce its dimensions and retry.");
            AtomicWrite(save.FileName,copy);
            SetProject(copy,save.FileName,copy.Media,copy.Timeline);
            int slot=copy.Timeline.FindIndex(c=>c.Slot.Length>0);
            if(slot>=0)Select(slot);
            Fit(this,new RoutedEventArgs());
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not create project");}
    }

    FrameworkElement LayoutCard(SavedProject doc,double time,string label){
        var scene=new Canvas{Width=doc.Width,Height=doc.Height,ClipToBounds=true,Background=ColorOf(doc.Background)};
        foreach(var c in doc.Timeline.Where(c=>c.Track>=0 && c.At<=time && time<c.Until && c.Kind!="Background" &&
                !c.LayerHidden && doc.Tracks!.Any(t=>t.Id==c.Track && !t.Hidden)).OrderBy(c=>c.ZOrder).ThenBy(c=>c.Track)){
            var media=c.Graphic?null:new Image{Source=c.Start>0?null:c.Poster,Stretch=Stretch.Fill};
            var view=Composition.Layout(c,c.Bounds(doc.Width,doc.Height),media);
            if(media!=null && c.Start>0)SetPicture(media,c,()=>Composition.Position(view,c.Bounds(doc.Width,doc.Height)));
            ApplyMotion(view,c,time,doc.Width);
            scene.Children.Add(view);
        }
        var column=new StackPanel{Margin=new(5)};
        column.Children.Add(new TextBlock{Text=$"{label}   {doc.Width} × {doc.Height}",Margin=new(0,5,0,10),FontWeight=FontWeights.SemiBold});
        column.Children.Add(new Border{Height=Math.Clamp(SystemParameters.WorkArea.Height-405,110,230),Background=ColorOf("#0D1820"),Padding=new(6),
            Child=new Viewbox{Child=scene,Stretch=Stretch.Uniform}});
        return column;
    }

}

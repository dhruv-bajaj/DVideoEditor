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
            Art=c.Art is ArtSpec style?style with{FontSize=style.FontSize*fit,StrokeWidth=style.StrokeWidth*fit}:null
        };
    }

    SavedProject Reframed(int w,int h){
        var original=Snapshot();
        return original with{
            Name=original.Name+" "+w+"x"+h,Width=w,Height=h,
            Timeline=original.Timeline.Select(c=>Reframe(c,original.Width,original.Height,w,h)).ToList()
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
        column.Children.Add(new Border{Height=230,Background=ColorOf("#0D1820"),Padding=new(6),
            Child=new Viewbox{Child=scene,Stretch=Stretch.Uniform}});
        return column;
    }

    void ResizeCopy(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("Resize a copy",out var body,730);
        var options=new[]{(1920,1080),(1080,1920),(1080,1080)};
        var formats=new ComboBox{ItemsSource=new[]{"Landscape   16:9","Portrait   9:16","Square   1:1"},
            SelectedIndex=projectWidth==1920?1:0,Padding=new(8),Margin=new(4)};
        body.Children.Add(formats);
        var pair=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};
        body.Children.Add(pair);
        body.Children.Add(new TextBlock{Style=(Style)FindResource("Note"),
            Text="Layout at the playhead using media thumbnails. Layers keep their proportions and timing. Check for empty edges or overlaps, then adjust the copy in Layers."});
        var create=AddAction(body,"Create copy…",()=>dialog.DialogResult=true);
        create.Style=(Style)FindResource("Primary");
        AddAction(body,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        var original=Snapshot();
        SavedProject target=original;
        void Preview(){
            var (w,h)=options[formats.SelectedIndex];
            target=Reframed(w,h);
            pair.Children.Clear();
            pair.Children.Add(LayoutCard(original,PreviewTime,"Current"));
            pair.Children.Add(LayoutCard(target,PreviewTime,"Copy"));
            create.IsEnabled=w!=projectWidth || h!=projectHeight;
        }
        formats.SelectionChanged+=(_,_)=>Preview();
        Preview();
        if(dialog.ShowDialog()==true)OpenCopy(target);
    }
}

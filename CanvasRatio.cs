using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Luma;

public partial class Editor
{
    static readonly (int Width,int Height,string Name)[] CanvasPresets=[
        (1920,1080,"Landscape    16:9"),
        (1080,1920,"Portrait    9:16"),
        (1080,1080,"Square    1:1"),
        (1080,1350,"Portrait    4:5"),
        (1440,1080,"Classic    4:3"),
        (2520,1080,"Cinema    21:9")
    ];

    static string CanvasRatioLabel(int w,int h){
        if(w*3==h*7)return "21:9";
        int a=w,b=h;
        while(b>0)(a,b)=(b,a%b);
        return w/a>99 || h/a>99?"Custom":$"{w/a}:{h/a}";
    }

    static bool ValidCanvasSize(int w,int h)=>
        w>=2 && h>=2 && w%2==0 && h%2==0 && Math.Max(w,h)<=2560 && Math.Min(w,h)<=1440;

    static (int width,int height) CanvasExportSize(int w,int h,int choice){
        if(!ValidCanvasSize(w,h))throw new ArgumentException("Unsupported project dimensions.");
        double scale=choice switch{
            0=>1,1=>2d/3,
            2=>Math.Min(2560d/Math.Max(w,h),1440d/Math.Min(w,h)),
            _=>throw new ArgumentOutOfRangeException(nameof(choice))
        };
        int Even(int n)=>Math.Max(2,2*(int)Math.Round(n*scale/2));
        return (Even(w),Even(h));
    }

    void ResizeCurrent(SavedProject target){
        Pause();
        Remember();
        projectWidth=target.Width;
        projectHeight=target.Height;
        RestoreEditor(assets.ToArray(),target.Timeline.ToArray(),Index,cursor,tracks.ToArray(),selection.ToArray());
        CanvasScale.SelectedIndex=0;
        ProjectChanged();
        Status.Text=$"Canvas resized to {projectWidth} × {projectHeight}. Ctrl+Z to undo.";
    }

    void ResizeCopy(object sender,RoutedEventArgs e){
        Pause();
        var original=Snapshot();
        var dialog=PanelDialog("Resize canvas",out var body,730);
        var fields=new UniformGrid{Rows=1};
        body.Children.Add(fields);
        ComboBox Picker(string title,string[] choices,int selected){
            var column=new StackPanel{Margin=new(4)};
            fields.Children.Add(column);
            column.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,6)});
            var combo=new ComboBox{ItemsSource=choices,SelectedIndex=selected,Padding=new(8)};
            AutomationProperties.SetName(combo,title);
            column.Children.Add(combo);
            return combo;
        }
        int index=Array.FindIndex(CanvasPresets,p=>p.Width==projectWidth && p.Height==projectHeight);
        var formats=Picker("Canvas size",CanvasPresets.Select(p=>$"{p.Name}    ·    {p.Width} × {p.Height}")
            .Append("Custom size…").ToArray(),index<0?CanvasPresets.Length:index);
        // Untouched full-frame sources should make use of the entire new canvas.
        // Keep hand-positioned overlays, tracked crops and masks unless explicitly reset.
        bool fitByDefault=original.Timeline.Any(c=>c.Kind is "Video" or "Image") &&
            original.Timeline.Where(c=>c.Kind is "Video" or "Image").All(c=>
                c.Track==0 && c.Box==null && c.Frame==null && c.Portrait==null && FrameMask.Name(c)=="Rectangle");
        var layout=Picker("Photos and videos",["Keep layer layout","Fit all media","Fill all media"],fitByDefault?1:0);
        var custom=new UniformGrid{Rows=1};
        body.Children.Add(custom);
        TextBox Dimension(string label,int pixels){
            var row=new DockPanel{Margin=new(4)};
            custom.Children.Add(row);
            row.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,8,0)});
            var field=new TextBox{Text=pixels.ToString(),MaxLength=5};
            AutomationProperties.SetName(field,label);
            row.Children.Add(field);
            return field;
        }
        var width=Dimension("Width (px)",projectWidth);
        var height=Dimension("Height (px)",projectHeight);
        var pair=new UniformGrid{Rows=1,Columns=2};
        body.Children.Add(pair);
        pair.Children.Add(LayoutCard(original,PreviewTime,"Current"));
        var note=new TextBlock{Style=(Style)FindResource("Note")};
        body.Children.Add(note);
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,6,0,0)};
        body.Children.Add(actions);
        bool copy=false;
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        var save=AddAction(actions,"Save resized copy…",()=>{copy=true;dialog.DialogResult=true;});
        var apply=AddAction(actions,"Resize project",()=>dialog.DialogResult=true);
        apply.Style=(Style)FindResource("Primary");
        SavedProject target=original;
        void Preview(){
            var mode=(CanvasLayout)layout.SelectedIndex;
            bool manual=formats.SelectedIndex==CanvasPresets.Length;
            custom.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
            if(pair.Children.Count>1)pair.Children.RemoveAt(1);
            save.IsEnabled=apply.IsEnabled=false;
            int w,h;
            if(manual){
                if(!int.TryParse(width.Text,out w) || !int.TryParse(height.Text,out h) || !ValidCanvasSize(w,h)){
                    note.Text="Enter positive even pixel dimensions. The longer side can be up to 2560 px and the shorter up to 1440 px.";
                    return;
                }
            }else{
                var preset=CanvasPresets[formats.SelectedIndex];
                w=preset.Width;h=preset.Height;
            }
            target=Reframed(original,w,h,mode);
            if(target.Timeline.Any(c=>c.Box?.IsValid()==false)){
                note.Text="A layer would be too large. Reduce its dimensions or choose another canvas size.";
                return;
            }
            pair.Children.Add(LayoutCard(target,PreviewTime,"Preview"));
            note.Text=mode switch{
                CanvasLayout.Fit=>"Fit shows each unlocked video and photo in full. The canvas or lower layers show through empty space.",
                CanvasLayout.Fill=>"Fill covers the canvas with each unlocked video and photo. Edges may be cropped.",
                _=>"Keep layout scales each layer proportionally, retaining its crop and relative center. Check the preview for empty edges."
            };
            if(mode!=CanvasLayout.Keep)note.Text+=" Fit and Fill reset custom frames, crops and tracking on those clips.";
            note.Text+=" Timing stays the same. Resize project can be undone.";
            save.IsEnabled=apply.IsEnabled=w!=projectWidth || h!=projectHeight ||
                !(fitByDefault && mode==CanvasLayout.Fit) && !target.Timeline.SequenceEqual(original.Timeline);
        }
        // Do not reconstruct every layer for each keypress on long projects.
        var delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(175)};
        delay.Tick+=(_,_)=>{delay.Stop();Preview();};
        dialog.Closed+=(_,_)=>delay.Stop();
        foreach(var field in new[]{width,height}){
            field.TextChanged+=(_,_)=>{
                apply.IsEnabled=save.IsEnabled=false;
                delay.Stop();delay.Start();
            };
        }
        formats.SelectionChanged+=(_,_)=>{delay.Stop();Preview();};
        layout.SelectionChanged+=(_,_)=>{delay.Stop();Preview();};
        Preview();
        if(dialog.ShowDialog()!=true)return;
        if(copy)OpenCopy(target);else ResizeCurrent(target);
    }

    void CheckCanvasRatio(string dir,Action<bool,string> check){
        foreach(var preset in CanvasPresets.Append((1874,942,"Custom"))){
            for(int i=0;i<3;i++){
                var size=ExportSize(preset.Item1,preset.Item2,i);
                check(ValidCanvasSize(size.width,size.height) &&
                    (i!=0 || size==(preset.Item1,preset.Item2)),"canvas export "+preset.Item1+" × "+preset.Item2+" preset "+i);
            }
        }
        check(!ValidCanvasSize(1001,800) && !ValidCanvasSize(1920,1500) && !ValidCanvasSize(2562,1080)
            && !ValidCanvasSize(0,0) && CanvasRatioLabel(2520,1080)=="21:9","custom canvas bounds");
        var video=new Clip(Path.Combine(dir,"camera.mp4"),2,true,0,2){
            Box=new TransformSpec(0,0,1920,1080,CropX:.1,CropW:.8),Frame=new(.1,.2,.8,.6)};
        var photo=video with{Id=Guid.NewGuid().ToString("N"),Kind="Image",Audio=false,Track=1,PositionLocked=true,
            Box=new TransformSpec(300,50,500,300),Frame=null,FilePath=Path.Combine(dir,"sample.png")};
        var doc=Snapshot() with{Width=1920,Height=1080,Timeline=[video,photo],Tracks=[new(0,"Main"),new(1,"Overlay")]};
        var fit=Reframed(doc,1080,1920,CanvasLayout.Fit);
        var fill=Reframed(doc,1080,1920,CanvasLayout.Fill);
        var keep=Reframed(doc,1080,1920,CanvasLayout.Keep);
        check(fit.Timeline[0].Box==new TransformSpec(0,0,1080,1920) && fit.Timeline[0].Frame==null &&
            fill.Timeline[0].Box!.Cover && keep.Timeline[0].Frame==video.Frame && keep.Timeline[0].Box!.CropW==.8 &&
            keep.Timeline[1]==fit.Timeline[1] && fit.Timeline[0].Audio,"fit, fill, preserve framing and locked overlays");
        var original=Snapshot();
        int selected=Index;
        double position=cursor;
        var resized=Reframed(1080,1350);
        ResizeCurrent(resized);
        var path=Path.Combine(dir,"canvas107-"+Guid.NewGuid().ToString("N")+".dvideo");
        AtomicWrite(path,Snapshot());
        var restored=ReadProject(path);
        check(restored.Width==1080 && restored.Height==1350 && Stage.Width==1080 && Stage.Height==1350 &&
            projectName==original.Name && Index==selected && cursor==position,"resize in place and restore 4:5 project");
        Undo(this,new());
        check(projectWidth==original.Width && projectHeight==original.Height && clips.SequenceEqual(original.Timeline),
            "undo restores dimensions and layout");
        Redo(this,new());
        check(projectWidth==1080 && projectHeight==1350 && clips.SequenceEqual(resized.Timeline),"redo canvas resize");
        Undo(this,new());
    }
}

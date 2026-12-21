using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luma;

static class TransitionFx
{
    internal static readonly string[] Names=["None","Dissolve","Fade to black","Fade to white","Slide","Wipe","Zoom"];
    internal static string? Filter(string effect)=>effect switch{
        "Dissolve"=>"fade","Fade to black"=>"fadeblack","Fade to white"=>"fadewhite",
        "Slide"=>"slideleft","Wipe"=>"wipeleft","Zoom"=>"zoomin",_=>null};
    internal static bool Adjacent(Clip a,Clip b)=>a.Track==b.Track && a.Kind is "Image" or "Video" &&
        b.Kind is "Image" or "Video" && Math.Abs(a.Until-b.At)<.000001;
    internal static double Length(Clip c)=>Math.Min(c.Length,Math.Clamp(c.TransitionSeconds,.1,3));
}

public partial class Editor
{
    Clip? Neighbour(Clip c)=>clips.FirstOrDefault(n=>TransitionFx.Adjacent(c,n));
    bool CanTransition(int left)=>left>=0 && left<clips.Count && clips[left].Kind is "Video" or "Image" && !Locked(clips[left]) &&
        Neighbour(clips[left]) is Clip right && !Locked(right);

    // A projected image of the next clip lets playback preview the transition without
    // opening another movie player or disturbing the current audio clock.
    readonly Dictionary<int,(Clip From,Clip To,Canvas View,FrameworkElement Source)> effects=new();
    readonly Dictionary<Clip,ImageSource> firstPictures=new();

    async void SetPicture(Image image,Clip c,Action position){
        if(c.Kind=="Image"){image.Source=PreviewStill(c);return;}
        image.Source=c.Poster;
        if(c.Missing || !File.Exists(c.FilePath))return;
        if(firstPictures.TryGetValue(c,out var picture)){image.Source=picture;return;}
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try{
            await Engine.Execute("ffmpeg",CancellationToken.None,"-v","error","-ss",Sec(c.Start),"-i",c.FilePath,
                "-map","0:V:0","-frames:v","1","-vf","scale=1280:1280:force_original_aspect_ratio=decrease",temp);
            if(PreviewStill(c with{FilePath=temp}) is ImageSource frame){
                if(firstPictures.Count>=6)firstPictures.Clear();
                image.Source=firstPictures[c]=frame;
                position();
            }
        }catch(Exception){image.Source=c.Poster;}
        finally{try{File.Delete(temp);}catch(IOException){}}
    }

    Canvas Picture(Clip c){
        var image=new Image{Stretch=Stretch.Fill};
        var b=c.Bounds(projectWidth,projectHeight);
        var layout=Composition.Layout(c,b,image);
        SetPicture(image,c,()=>Composition.Position(layout,b));
        Composition.Position(layout,b);
        return new Canvas{Width=projectWidth,Height=projectHeight,ClipToBounds=true,IsHitTestVisible=false,
            Background=c.Track==0?ColorOf(background):null,
            Children={layout,new Border{Width=projectWidth,Height=projectHeight,Opacity=0}}};
    }

    void AnimateCut(FrameworkElement from,Canvas to,string name,double progress){
        double p=Math.Clamp(progress,0,1);
        var color=(Border)to.Children[1];
        color.Opacity=0;
        to.Clip=null;to.RenderTransform=Transform.Identity;to.Opacity=1;
        switch(name){
            case "Slide":
                to.RenderTransform=new TranslateTransform(projectWidth*(1-p),0);
                var group=new TransformGroup();
                group.Children.Add(from.RenderTransform);
                group.Children.Add(new TranslateTransform(-projectWidth*p,0));
                from.RenderTransform=group;
                break;
            case "Wipe":
                to.Clip=new RectangleGeometry(new Rect(projectWidth*(1-p),0,projectWidth*p,projectHeight));
                break;
            case "Fade to black": case "Fade to white":
                color.Background=name=="Fade to black"?Brushes.Black:Brushes.White;
                color.Opacity=p<.5?1:2-2*p;
                to.Opacity=p<.5?2*p:1;
                break;
            case "Zoom":
                var zoom=new TransformGroup();
                zoom.Children.Add(from.RenderTransform);
                zoom.Children.Add(new ScaleTransform(1+p,1+p));
                from.RenderTransform=zoom;
                to.Opacity=p;
                break;
            default:to.Opacity=name=="None"?(p>=1?1:0):p;break;
        }
    }

    void UpdateTransitions(){
        foreach(var (track,item) in effects.ToArray()){
            item.Source.RenderTransform=new RotateTransform(item.From.Box?.Rotation??0);
            if(layers.TryGetValue(track,out var l) && l.View==item.Source &&
               item.View.Width==projectWidth && item.View.Height==projectHeight &&
               PreviewTime>=item.From.Until-TransitionFx.Length(item.From) && !TrackBy(track).Hidden &&
               ReferenceEquals(Neighbour(item.From),item.To))continue;
            Stage.Children.Remove(item.View);
            effects.Remove(track);
        }
        foreach(var (track,layer) in layers){
            var c=layer.Clip;
            if(TransitionFx.Filter(c.Transition)==null || layer.View==null || TrackBy(track).Hidden)continue;
            double duration=TransitionFx.Length(c);
            double p=1-(c.Until-PreviewTime)/duration;
            if(p<0 || Neighbour(c) is not Clip right)continue;
            if(!effects.TryGetValue(track,out var current)){
                var view=Picture(right);
                Panel.SetZIndex(view,track);
                Stage.Children.Add(view);
                effects[track]=current=(c,right,view,layer.View);
            }
            AnimateCut(layer.View,current.View,c.Transition,p);
        }
    }

    void EditTransition(int left){
        if(!CanTransition(left)){Status.Text="Choose two touching video or image clips on an unlocked track.";return;}
        var c=clips[left];
        var dialog=PanelDialog("Transition",out var body,440);
        var from=Picture(c);
        var to=Picture(Neighbour(c)!);
        var stage=new Grid{Width=projectWidth,Height=projectHeight,Background=ColorOf(background),
            ClipToBounds=true,Children={from,to}};
        body.Children.Add(new Viewbox{Child=stage,Height=185,Margin=new Thickness(3,0,3,12)});
        var choice=new ComboBox{ItemsSource=TransitionFx.Names,SelectedItem=c.Transition=="None"?"Dissolve":c.Transition,
            Margin=new Thickness(3),Padding=new Thickness(8)};
        var seconds=new TextBlock{Margin=new Thickness(4,10,4,4)};
        var slider=new Slider{Minimum=.1,Maximum=3,Value=c.TransitionSeconds,TickFrequency=.1,IsSnapToTickEnabled=true};
        body.Children.Add(choice);body.Children.Add(seconds);body.Children.Add(slider);
        var note=new TextBlock{Text="The next clip’s first frame appears during the end of this clip. Timing and audio stay in place.",
            Style=(Style)FindResource("Note")};
        body.Children.Add(note);
        var all=new CheckBox{Content="Apply to all unlocked video and image joins",Foreground=Brushes.White,Margin=new Thickness(4,8,4,12)};
        body.Children.Add(all);
        var actions=new WrapPanel();body.Children.Add(actions);
        var clock=new Stopwatch();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        void Paint(double p){
            from.RenderTransformOrigin=new Point(.5,.5);
            from.RenderTransform=Transform.Identity;
            AnimateCut(from,to,(string)choice.SelectedItem,p);
        }
        void Preview(){
            seconds.Text=$"Duration   {slider.Value:0.0} s  •  capped to each outgoing clip";
            clock.Restart();timer.Start();Paint(0);
        }
        timer.Tick+=(_,_)=>{
            double t=clock.Elapsed.TotalSeconds/Math.Min(c.Length,slider.Value);
            Paint(t);
            if(t>=1)timer.Stop();
        };
        slider.ValueChanged+=(_,_)=>Preview();
        choice.SelectionChanged+=(_,_)=>Preview();
        dialog.Loaded+=(_,_)=>Preview();
        dialog.Closed+=(_,_)=>timer.Stop();
        AddAction(actions,"Preview",Preview);
        AddAction(actions,"Apply",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        var edits=clips.ToList();
        for(int i=0;i<clips.Count;i++)
            if(i==left || (all.IsChecked==true && CanTransition(i)))
                edits[i]=clips[i] with{Transition=(string)choice.SelectedItem,TransitionSeconds=slider.Value};
        if(Commit(edits,left))SeekProject(c.Until-TransitionFx.Length(edits[left]));
    }
}

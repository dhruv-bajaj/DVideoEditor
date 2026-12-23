using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace Luma;
public partial class Editor
{
    static readonly string[] MotionNames=["None","Fade","Slide","Zoom","Pop","Bounce","Spin","Swing","Rise","Drop","Shake","Flip"];
    static bool CanAnimate(Clip? c)=>c is {Kind:"Video" or "Image" or "Text" or "Shape" or "Caption"};
    static (double enter,double exit) MotionTimes(Clip c){
        double a=c.Enter=="None"?0:c.EnterSeconds,b=c.Exit=="None"?0:c.ExitSeconds;
        double scale=a+b>c.Length?c.Length/(a+b):1;
        return (a*scale,b*scale);
    }
    static void ApplyMotion(FrameworkElement view,Clip c,double time,int width){
        view.Opacity=c.Box?.Opacity??1;
        if(TextMotion.Active(c)){TextMotion.Apply(view,c,time);return;}
        if(c.Enter=="None" && c.Exit=="None"){
            if(view.RenderTransform is TransformGroup)view.RenderTransform=new RotateTransform(c.Box?.Rotation??0);
            return;
        }
        var (enter,exit)=MotionTimes(c);
        bool intro=enter>0 && time<c.At+enter;
        double amount=intro?1-(time-c.At)/enter:exit>0?1-(c.Until-time)/exit:0;
        amount=Math.Clamp(amount,0,1);
        if(c.Ease)amount=amount*amount*(3-2*amount);
        string effect=intro?c.Enter:c.Exit;
        var group=new TransformGroup();
        group.Children.Add(new RotateTransform(c.Box?.Rotation??0));
        if(effect=="Fade")view.Opacity*=1-amount;
        if(effect=="Slide")group.Children.Add(new TranslateTransform((intro?-1:1)*width*amount,0));
        if(effect=="Zoom")group.Children.Add(new ScaleTransform(1-.1*amount,1-.1*amount));
        if(effect=="Pop"){
            double s=.08+.92*(1-amount)+.58*Math.Sin(Math.PI*amount);
            group.Children.Add(new ScaleTransform(s,s));
        }
        if(effect=="Flip")group.Children.Add(new ScaleTransform(1-.98*amount,1));
        if(effect=="Spin")group.Children.Add(new RotateTransform((intro?-1:1)*360*amount));
        if(effect=="Swing")group.Children.Add(new RotateTransform(55*amount*Math.Sin(10*amount)));
        if(effect=="Shake")group.Children.Add(new TranslateTransform(width*.04*amount*Math.Sin(26*amount),0));
        if(effect=="Bounce")group.Children.Add(new TranslateTransform(0,-width*.32*amount*Math.Abs(Math.Cos(9*(1-amount)))));
        if(effect is "Rise" or "Drop")group.Children.Add(new TranslateTransform(0,(effect=="Rise"?1:-1)*width*2*amount));
        if(effect is "Pop" or "Spin" or "Bounce" or "Flip")view.Opacity*=Math.Min(1,(1-amount)*4);
        view.RenderTransform=group;
    }
    void MotionClick(object sender,RoutedEventArgs e){
        if(!CanEdit(!TextSelection) || Current is not Clip c || !CanAnimate(c))return;
        if(c.Kind is "Text" or "Caption"){TextMotionDialog(c);return;}
        var dialog=PanelDialog("Animate layer",out var body,480);
        var stage=new Canvas{Width=projectWidth,Height=projectHeight,ClipToBounds=true,Background=ColorOf(background)};
        var view=Composition.Layout(c,c.Bounds(projectWidth,projectHeight),c.Graphic?null:new Image{Source=c.Poster,Stretch=Stretch.Fill});
        if(c.Kind=="Video" && c.Start>0 && view is Canvas canvas && canvas.Children[0] is Image image){
            image.Source=null;
            SetPicture(image,c,()=>Composition.Position(view,c.Bounds(projectWidth,projectHeight)));
        }
        stage.Children.Add(view);
        body.Children.Add(new Viewbox{Child=stage,Height=160,Margin=new(3,0,3,8)});
        var columns=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};
        body.Children.Add(columns);
        (ComboBox preset,Slider seconds) Choice(string title,string preset,double duration){
            var pane=new StackPanel{Margin=new(5)};
            columns.Children.Add(pane);
            var label=new TextBlock{Margin=new(0,3,0,6)};
            var list=new ComboBox{ItemsSource=MotionNames,SelectedItem=preset,Padding=new(7)};
            var time=new Slider{Minimum=.1,Maximum=3,TickFrequency=.1,IsSnapToTickEnabled=true,
                Value=duration,Margin=new(0,10,0,5)};
            void Sync(){
                time.IsEnabled=list.SelectedIndex>0;
                label.Text=title+(time.IsEnabled?$"   {time.Value:0.0} s":"");
            }
            list.SelectionChanged+=(_,_)=>Sync();time.ValueChanged+=(_,_)=>Sync();
            pane.Children.Add(label);pane.Children.Add(list);pane.Children.Add(time);
            Sync();return (list,time);
        }
        var enter=Choice("Entrance",c.Enter,c.EnterSeconds);
        var exit=Choice("Exit",c.Exit,c.ExitSeconds);
        var ease=new CheckBox{Content="Ease in and out",Foreground=Brushes.White,IsChecked=c.Ease,Margin=new(5,7,5,5)};
        var note=new TextBlock{Style=(Style)FindResource("Note"),MinHeight=36};
        body.Children.Add(ease);body.Children.Add(note);
        Clip Settings()=>c with{Enter=(string)enter.preset.SelectedItem,Exit=(string)exit.preset.SelectedItem,
            EnterSeconds=enter.seconds.Value,ExitSeconds=exit.seconds.Value,Ease=ease.IsChecked==true};
        Clip next=c;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
        var watch=new Stopwatch();
        double start=0,span=0;
        void Preview(bool ending){
            next=Settings();
            var (a,b)=MotionTimes(next);
            note.Text=$"Entrance {a:0.##} s and exit {b:0.##} s. Durations scale to fit short clips. Preview uses a still.";
            span=ending?b:a;
            start=ending?c.Until-b:c.At;
            watch.Restart();timer.Start();
        }
        timer.Tick+=(_,_)=>{
            double t=Math.Min(span,watch.Elapsed.TotalSeconds);
            ApplyMotion(view,next,start+t,projectWidth);
            if(t>=span)timer.Stop();
        };
        dialog.Closed+=(_,_)=>timer.Stop();
        enter.preset.SelectionChanged+=(_,_)=>Preview(false);
        exit.preset.SelectionChanged+=(_,_)=>Preview(true);
        enter.seconds.ValueChanged+=(_,_)=>Preview(false);
        exit.seconds.ValueChanged+=(_,_)=>Preview(true);
        var actions=new WrapPanel();body.Children.Add(actions);
        AddAction(actions,"Play entrance",()=>Preview(false));
        AddAction(actions,"Play exit",()=>Preview(true));
        AddAction(actions,"Apply",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        Preview(false);
        if(dialog.ShowDialog()!=true)return;
        next=Settings();
        if(next==c)return;
        var edits=new System.Collections.Generic.List<Clip>(clips);
        edits[Index]=next;
        if(Commit(edits,Index))SeekProject(next.At+MotionTimes(next).enter);
    }
}

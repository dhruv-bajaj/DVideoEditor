using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
namespace Luma;

public partial class Editor
{
    void ApplySharedAnimation(Clip edited,bool all){
        if(!TextSelection || !CanEdit(false))return;
        int changed=0,skipped=0;
        for(int i=0;i<clips.Count;i++){
            var target=clips[i];
            if(all?target.Kind!=edited.Kind:!selection.Contains(i))continue;
            if(Locked(target) || TrackBy(target.Track).Hidden || target.Art==null){skipped++;continue;}
            var motion=edited.Animation;
            if(i!=Index && motion!=null){
                // Word marks are local to each cue, even when the animation is shared.
                string timing=target.Animation?.Timing??"";
                var marks=TextMotion.Marks(timing);
                if(motion.Unit is not ("Karaoke" or "One word") || marks==null ||
                    marks.Length!=TextMotion.UnitCount(target.Art.Text,"Word") || marks.Any(t=>t>=target.Length))timing="";
                motion=motion with{Timing=timing};
            }
            var updated=target with{Animation=motion,Enter=edited.Enter,Exit=edited.Exit,
                EnterSeconds=edited.EnterSeconds,ExitSeconds=edited.ExitSeconds,Ease=edited.Ease};
            if(updated==target)continue;
            if(changed++==0){Pause();Remember();}
            clips[i]=updated;
        }
        if(changed>0)TrackChanged();
        Status.Text=$"Updated motion on {changed} clips"+(skipped>0?$" · skipped {skipped} locked or hidden":"");
    }
    void TextMotionDialog(Clip c){
        var a=c.Animation??new TextAnimation(c.Enter,c.Exit);
        var dialog=PanelDialog("Animate text",out var body,686);
        var stage=new Canvas{Width=projectWidth,Height=projectHeight,ClipToBounds=true,Background=ColorOf(background)};
        var view=Composition.Layout(c,c.Bounds(projectWidth,projectHeight));
        stage.Children.Add(view);
        body.Children.Add(new Viewbox{Child=stage,Height=128});
        var controls=new StackPanel();
        body.Children.Add(new ScrollViewer{Content=controls,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxHeight=Math.Clamp(SystemParameters.WorkArea.Height-385,155,330)});
        UniformGrid Row(int columns){
            var row=new UniformGrid{Rows=1,Columns=columns};
            controls.Children.Add(row);return row;
        }
        void Item(Panel parent,string label,FrameworkElement field){
            field.Margin=new(0,3,0,0);
            parent.Children.Add(new StackPanel{Margin=new(4),Children={new TextBlock{Text=label},field}});
        }
        ComboBox Pick(Panel parent,string label,string[] options,string value){
            var box=new ComboBox{ItemsSource=options,SelectedItem=value};
            Item(parent,label,box);return box;
        }
        TextBox Number(Panel parent,string label,double value){
            var field=new TextBox{Text=Sec(value)};
            Item(parent,label,field);return field;
        }
        var top=Row(4);
        var enter=Pick(top,"Entrance",TextMotion.Effects,a.Enter);
        var exit=Pick(top,"Exit",TextMotion.Effects,a.Exit);
        var loop=Pick(top,"Continuous",TextMotion.Loops,a.Loop);
        var direction=Pick(top,"Direction",TextMotion.Directions,a.Direction);
        var middle=Row(4);
        var unit=Pick(middle,"Animate by",TextMotion.Units,a.Unit);
        var In=Number(middle,"Entrance (s)",c.EnterSeconds);
        var Out=Number(middle,"Exit (s)",c.ExitSeconds);
        var period=Number(middle,"Loop period (s)",a.Period);
        var low=Row(4);
        var delay=Number(low,"Delay (s, 0 = auto)",a.Delay);
        var strength=Number(low,"Intensity (%)",a.Strength*100);
        var ease=new CheckBox{Content="Ease in / out",IsChecked=c.Ease,VerticalAlignment=VerticalAlignment.Center};
        low.Children.Add(ease);
        string hex=a.Highlight;
        var swatch=AddAction(low,"Highlight color",()=>{});
        swatch.Background=ColorOf(hex);
        void Swatch(){
            var rgb=ColorOf(hex).Color;
            swatch.Foreground=ColorOf(rgb.R+2*rgb.G+rgb.B>500?"#000000":"#FFFFFF");
            swatch.Background=ColorOf(hex);
        }
        Swatch();
        var timing=new TextBox{Text=a.Timing,ToolTip="Optional. Use a space or comma between times. Leave empty to space words evenly."};
        var marks=Row(1);
        Item(marks,"Word starts in seconds from the clip start (optional, e.g. 0, 0.5, 1.2)",timing);
        var next=clips.FirstOrDefault(x=>x.Track==c.Track && Math.Abs(x.At-c.Until)<Eps && x.Kind is "Text" or "Caption");
        var join=new CheckBox{Margin=new(4),Content="Match exit to next title’s entrance",IsEnabled=next!=null && !Locked(next),
            ToolTip="Choose an exit and place the next unlocked title directly after this one on the same track."};
        bool batch=selection.Count>1;
        if(!batch)controls.Children.Add(join);
        var note=new TextBlock{Style=(Style)FindResource("Note"),MinHeight=34};
        body.Children.Add(note);
        var actions=new WrapPanel();body.Children.Add(actions);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
        var clock=new Stopwatch();
        Clip edited=c;
        double start=0;
        bool Read(){
            bool timed=unit.SelectedItem is "Karaoke" or "One word";
            marks.Visibility=timed?Visibility.Visible:Visibility.Collapsed;
            swatch.Visibility=unit.SelectedItem is "Karaoke" || enter.SelectedItem is "Highlight" || exit.SelectedItem is "Highlight"
                ?Visibility.Visible:Visibility.Hidden;
            static double N(TextBox f)=>double.TryParse(f.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)?n:double.NaN;
            var settings=new TextAnimation((string)enter.SelectedItem,(string)exit.SelectedItem,(string)unit.SelectedItem,
                (string)loop.SelectedItem,(string)direction.SelectedItem,N(strength)/100,N(period),timed?timing.Text.Trim():"",hex,N(delay));
            int words=TextMotion.UnitCount(c.Art!.Text,"Word");
            if(timed && settings.Timing.Length>0){
                var list=TextMotion.Marks(settings.Timing);
                if(list==null || list.Length!=words || list.Any(x=>x>=c.Length)){
                    note.Text=$"Enter {words} increasing word starts between 0 and {c.Length:0.###} s, or leave empty for even timing.";return false;
                }
            }
            if(!TextMotion.Valid(settings) || !(N(In)>0 && N(In)<=3600 && N(Out)>0 && N(Out)<=3600)){
                note.Text="Use positive durations, 0–200% intensity, 0–60 s delay and 0.1–60 s loop period.";return false;
            }
            if(join.IsChecked==true && settings.Exit=="None"){
                note.Text="Choose an exit effect to pair with the next title.";return false;
            }
            edited=c with{Animation=settings,Enter="None",Exit="None",EnterSeconds=N(In),ExitSeconds=N(Out),Ease=ease.IsChecked==true};
            note.Text=timed?$"{words} words across {c.Length:0.##} s. Blank timing uses equal word durations.":
                "Word and Character reveal progressively. Typewriter uses characters. Word reveal and Highlight use words.";
            return true;
        }
        void Preview(bool end=false){
            timer.Stop();
            if(!Read())return;
            start=end?Math.Max(0,c.Length-edited.ExitSeconds):0;
            clock.Restart();timer.Start();
            ApplyMotion(view,edited,c.At+start,projectWidth);
        }
        timer.Tick+=(_,_)=>{
            double t=Math.Min(c.Length,clock.Elapsed.TotalSeconds+start);
            ApplyMotion(view,edited,c.At+t,projectWidth);
            if(t>=c.Length)timer.Stop();
        };
        dialog.Closed+=(_,_)=>timer.Stop();
        foreach(var combo in new[]{enter,exit,loop,direction,unit})
            combo.SelectionChanged+=(_,_)=>Preview(combo==exit);
        foreach(var field in new[]{In,Out,period,strength,delay,timing})field.TextChanged+=(_,_)=>Preview(field==Out);
        ease.Click+=(_,_)=>Preview();join.Click+=(_,_)=>Preview(true);
        swatch.Click+=(_,_)=>{if(PickColor(hex,false,out var chosen)){hex=chosen;Swatch();Preview();}};
        bool clear=false,all=false;
        AddAction(actions,"Replay",()=>Preview());
        AddAction(actions,"Preview exit",()=>Preview(true));
        AddAction(actions,"Remove motion",()=>{clear=true;dialog.DialogResult=true;});
        var applyAll=AddAction(actions,c.Kind=="Caption"?"Animate all captions":"Animate all titles",()=>{
            if(!Read())return;
            all=true;dialog.DialogResult=true;
        });
        applyAll.ToolTip="Copy motion across the project. Each clip keeps its text, style and timing.";
        join.Checked+=(_,_)=>applyAll.IsEnabled=false;
        join.Unchecked+=(_,_)=>applyAll.IsEnabled=true;
        AddAction(actions,batch?"Apply to selection":"Apply",()=>{if(Read())dialog.DialogResult=true;}).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        Preview();
        if(dialog.ShowDialog()!=true)return;
        if(clear || edited.Animation is {Unit:not ("Karaoke" or "One word"),Enter:"None",Exit:"None",Loop:"None"})
            edited=c with{Animation=null,Enter="None",Exit="None"};
        if(all || batch){ApplySharedAnimation(edited,all);return;}
        var changes=clips.ToList();
        changes[Index]=edited;
        if(!clear && join.IsChecked==true && next!=null && edited.Animation is TextAnimation anim){
            var b=next.Animation??new TextAnimation(next.Enter,next.Exit);
            changes[clips.IndexOf(next)]=next with{Animation=b with{Enter=anim.Exit,Direction=anim.Direction,Strength=anim.Strength},
                Enter="None",Exit="None",EnterSeconds=edited.ExitSeconds,Ease=edited.Ease};
        }
        if(Commit(changes,Index))SeekProject(c.At+Math.Min(c.Length*.5,edited.EnterSeconds));
    }
}

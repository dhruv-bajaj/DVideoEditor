using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Luma;
public partial class Editor
{
    Clip? copiedAttributes;

    [Flags]
    enum Attributes { Transform=1, Appearance=2, Motion=4, Cut=8, Audio=16, Typography=32, Paint=64 }

    void CopyAttributes(){
        if(selection.Count!=1 || Current is not {Kind:not "Background"} c){
            Status.Text="Select one clip to copy its attributes.";return;
        }
        // Source media and clipboard contents are deliberately independent.
        copiedAttributes=c with{Poster=null};
        Status.Text="Attributes copied · Ctrl+Shift+V on destination clips";
    }
    Attributes AvailableAttributes(Clip source,int i){
        var target=clips[i];
        if(Locked(target))return 0;
        Attributes available=0;
        if(CanAnimate(source) && CanAnimate(target)){
            if(!target.PositionLocked)available|=Attributes.Transform;
            if((source.Kind is "Text" or "Caption")== (target.Kind is "Text" or "Caption"))
                available|=Attributes.Motion;
        }
        if(source.Kind is "Video" or "Image" && target.Kind is "Video" or "Image"){
            available|=Attributes.Appearance;
            if(CanTransition(i))available|=Attributes.Cut;
        }
        if(HasSound(source) && HasSound(target))available|=Attributes.Audio;
        if(source.Art!=null && target.Art!=null){
            if(source.Kind is "Caption" or "Text" && target.Kind is "Caption" or "Text")available|=Attributes.Typography;
            if(source.Kind=="Shape" && target.Kind=="Shape")available|=Attributes.Paint;
        }
        return available;
    }
    void PasteAttributes(){
        if(copiedAttributes is not {} source){Status.Text="Copy a clip’s attributes first.";return;}
        if(!CanEdit(false))return;
        var available=selection.Select(i=>AvailableAttributes(source,i)).Aggregate((a,b)=>a|b);
        if(available==0){Status.Text="Choose compatible destination clips.";return;}
        var dialog=PanelDialog("Paste attributes",out var body,440);
        body.Children.Add(new TextBlock{Text=$"From {source.Name} to {selection.Count} selected clip(s)",
            TextWrapping=TextWrapping.Wrap,Margin=new(4,3,4,8)});
        var choices=new Dictionary<Attributes,CheckBox>();
        void Item(Attributes type,string label){
            if(!available.HasFlag(type))return;
            var check=new CheckBox{Content=label,IsChecked=true,Margin=new(4,6,4,6)};
            body.Children.Add(check);choices.Add(type,check);
        }
        Item(Attributes.Transform,"Position, size, opacity and framing");
        Item(Attributes.Appearance,"Filters, rounded corners, border and shadow");
        Item(Attributes.Typography,"Text style and background");
        Item(Attributes.Paint,"Shape fill and outline");
        Item(Attributes.Motion,"Animation and easing");
        Item(Attributes.Cut,"Transition at eligible cuts");
        Item(Attributes.Audio,"Volume, fades, mute and ducking");
        body.Children.Add(new TextBlock{Text="Only compatible settings are applied. Media, words, timings and tracking paths are not copied.",
            TextWrapping=TextWrapping.Wrap,Style=(Style)FindResource("Note"),Margin=new(4,8,4,8)});
        var row=new WrapPanel();body.Children.Add(row);
        AddAction(row,"Paste",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(row,"Cancel",dialog.Close).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        Attributes selected=0;
        foreach(var entry in choices)if(entry.Value.IsChecked==true)selected|=entry.Key;
        PasteAttributesFrom(source,selected);
    }

    void PasteAttributesFrom(Clip source,Attributes attributes){
        var changed=new Dictionary<int,Clip>();
        foreach(int i in selection){
            var c=clips[i];
            var flags=attributes & AvailableAttributes(source,i);
            if(flags.HasFlag(Attributes.Transform)){
                var box=source.Bounds(projectWidth,projectHeight);
                if(source.Kind is "Image" or "Video" && c.Kind is "Image" or "Video"){
                    c=c with{Box=box,Portrait=null,Frame=null,FrameShape=source.FrameShape,CircleCrop=source.CircleCrop};
                    if(source.Frame is {} frame && c.Poster!=null)
                        c=Reposition(c,projectWidth,projectHeight,frame.Ratio,frame.Zoom,frame.PanX,frame.PanY,
                            frame.Backdrop,frame.Color,frame.Blur);
                }else c=c with{Box=new(box.X,box.Y,box.W,box.H,box.Rotation,box.Opacity),Portrait=null,Frame=null,
                    FrameShape="Rectangle",CircleCrop=false};
            }
            if(flags.HasFlag(Attributes.Appearance))c=c with{Look=source.Look,Decor=source.Decor};
            if(flags.HasFlag(Attributes.Cut))c=c with{Transition=source.Transition,TransitionSeconds=source.TransitionSeconds,
                TransitionEase=source.TransitionEase,Direction=source.Direction,Intensity=source.Intensity,FadeColor=source.FadeColor};
            if(flags.HasFlag(Attributes.Audio))c=c with{Muted=source.Muted,Duck=source.Duck,Volume=source.Volume,
                FadeIn=Math.Min(c.Length,source.FadeIn),FadeOut=Math.Min(c.Length,source.FadeOut)};
            if(flags.HasFlag(Attributes.Typography))c=c with{
                Art=source.Art! with{Text=c.Art!.Text,Rich=c.Art.Text==source.Art.Text?source.Art.Rich:""},
                StyleOverride=c.Kind=="Caption" || c.StyleOverride};
            if(flags.HasFlag(Attributes.Paint))c=c with{Art=c.Art! with{Color=source.Art!.Color,Stroke=source.Art.Stroke,
                StrokeWidth=source.Art.StrokeWidth,Background=source.Art.Background}};
            if(flags.HasFlag(Attributes.Motion)){
                var animation=source.Animation;
                if(animation!=null)animation=animation with{Timing=animation.Unit is "Karaoke" or "One word"?c.Animation?.Timing??"":""};
                c=c with{Enter=source.Enter,Exit=source.Exit,EnterSeconds=source.EnterSeconds,
                    ExitSeconds=source.ExitSeconds,Ease=source.Ease,Animation=animation};
            }
            if(c.Frame?.Valid==false || c.Box?.IsValid()==false){Status.Text="Check the destination’s crop and size.";return;}
            if(c!=clips[i])changed[i]=c;
        }
        if(changed.Count==0){Status.Text="No attributes changed.";return;}
        Pause();Remember();
        foreach(var pair in changed)clips[pair.Key]=pair.Value;
        TrackChanged();
        Status.Text=$"Pasted attributes on {changed.Count} clip(s).";
    }
}

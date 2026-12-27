using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Luma;
public partial class Editor
{
    readonly StackPanel batchPosition=new();
    readonly TextBox batchX=new(),batchY=new();
    readonly HashSet<int> positionSelection=[];

    void SetupBatchPosition(){
        TransformPanel.Children.Add(batchPosition);
        void Note(string label)=>batchPosition.Children.Add(new TextBlock{Text=label,Style=(Style)FindResource("Note")});
        void Buttons(params (string Label,Action Click)[] choices){
            var row=new UniformGrid{Rows=1};
            foreach(var (label,click) in choices){
                var b=AddAction(row,label,click);
                b.FontSize=12;b.Padding=new(1,6,1,6);
            }
            batchPosition.Children.Add(row);
        }
        Note("Align selected boxes to canvas");
        void Align(bool horizontal,double f)=>SetTextBoxes(b=>AlignedBox(b,horizontal,f));
        Buttons(("Left",()=>Align(true,0)),("Center",()=>Align(true,.5)),("Right",()=>Align(true,1)));
        Buttons(("Top",()=>Align(false,0)),("Middle",()=>Align(false,.5)),("Bottom",()=>Align(false,1)));
        Note("Align text inside each box");
        Buttons(("Left",()=>AlignParagraph("Left")),("Center",()=>AlignParagraph("Center")),("Right",()=>AlignParagraph("Right")));
        Note("Position in pixels · blank keeps that axis");
        var fields=new UniformGrid{Rows=1};
        foreach(var (name,input) in new[]{("X",batchX),("Y",batchY)}){
            var col=new DockPanel{Margin=new(3)};
            col.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,5,0)});
            input.ToolTip=$"Set {name} on selected text boxes";
            System.Windows.Automation.AutomationProperties.SetName(input,(string)input.ToolTip);
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){ApplyBatchPosition();e.Handled=true;}};
            col.Children.Add(input);fields.Children.Add(col);
        }
        batchPosition.Children.Add(fields);
        AddAction(batchPosition,"Apply position",ApplyBatchPosition).Style=(Style)FindResource("Primary");
    }

    void ApplyBatchPosition(){
        static double? Axis(string value)=>string.IsNullOrWhiteSpace(value)?null:
            double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)?n:double.NaN;
        var x=Axis(batchX.Text);var y=Axis(batchY.Text);
        if((x==null && y==null) || !double.IsFinite(x??0) || !double.IsFinite(y??0)){
            Status.Text="Enter a number for X, Y or both.";return;
        }
        SetTextBoxes(b=>b with{X=x??b.X,Y=y??b.Y});
        batchX.Clear();batchY.Clear();
    }

    void SetTextBoxes(Func<TransformSpec,TransformSpec> transform)=>EditTextPlacement(c=>{
        var old=c.Bounds(projectWidth,projectHeight);
        var box=transform(old);
        return box==old?c:c with{Box=box};
    });
    void AlignParagraph(string alignment)=>EditTextPlacement(c=>c.Art!.Align==alignment?c:
        c with{Art=c.Art with{Align=alignment},StyleOverride=c.Kind=="Caption" || c.StyleOverride});

    void EditTextPlacement(Func<Clip,Clip> transform){
        if(!TextSelection)return;
        var edits=new List<(int Index,Clip Clip)>();
        int skipped=0;
        foreach(int i in selection){
            var clip=clips[i];
            if(Locked(clip) || clip.PositionLocked || clip.LayerHidden || TrackBy(clip.Track).Hidden){skipped++;continue;}
            var next=transform(clip);
            if(next==clip)continue;
            if(next.Box?.IsValid()==false){Status.Text="Invalid position. Check both coordinates.";return;}
            edits.Add((i,next));
        }
        if(edits.Count>0){
            Pause();Remember();
            foreach(var (i,next) in edits)clips[i]=next;
            TrackChanged();
        }
        Status.Text=$"Updated {edits.Count} text boxes"+(skipped==0?"":$" · skipped {skipped} locked or hidden");
    }

    void CheckBatchPosition(Action<bool,string> check){
        var title=new Clip("",1,false,0,1){Kind="Text",Art=new ArtSpec("Title",Align:"Left"),Box=new(40,50,220,90)};
        var caption=new Clip("",1,false,0,1){Kind="Caption",At=1,Art=new ArtSpec("Caption",Color:"#ACDCFF",Align:"Left"),
            Box=new(120,110,320,100,15,.7),Animation=new TextAnimation(Enter:"Pop")};
        var locked=new Clip("",1,false,0,1){Kind="Text",At=2,PositionLocked=true,Art=new ArtSpec("Fixed")};
        var other=new Clip("",1,false,0,1){Kind="Text",Track=1,Art=new ArtSpec("Other")};
        ApplyProject([],[title,caption,locked,other],[new(0,"Text track"),new(1,"Other")]);
        SelectTrackClips(0);
        check(selection.SetEquals([0,1,2]),"track selection includes clips outside the playhead");
        batchY.Text="180";ApplyBatchPosition();
        check(clips[0].Box==title.Box! with{Y=180} && clips[1].Box==caption.Box! with{Y=180} &&
            clips[2]==locked && clips[3]==other,"shared Y preserves X and skips position locks");
        Undo(this,new());
        check(clips.SequenceEqual([title,caption,locked,other]),"undo all selected text positions");
        SetTextBoxes(b=>AlignedBox(b,true,.5));
        check(clips.Take(2).All(c=>Math.Abs(CenterOf(c.Box!).X-projectWidth*.5)<Eps),"align text boxes of different sizes");
        AlignParagraph("Right");
        check(clips[1].Art==caption.Art! with{Align="Right"} && clips[1].Animation==caption.Animation &&
            clips[0].Art==title.Art! with{Align="Right"} && clips[2]==locked,"paragraph alignment preserves individual styles and motion");
    }
}

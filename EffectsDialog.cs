using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Luma;
public partial class Editor
{
    void WebcamInset(){
        if(!CanEdit() || Current is not Clip {Kind:"Video" or "Image"} c)return;
        double edge=Math.Min(projectWidth,projectHeight),side=Math.Round(edge*.28),gap=Math.Round(edge*.04);
        var box=c.Bounds(projectWidth,projectHeight) with{X=projectWidth-side-gap,Y=projectHeight-side-gap,W=side,H=side};
        ModifyCurrent(c with{Box=box,Frame=null,CircleCrop=true,FrameShape="Rectangle"});
    }
    void ToggleCircle(){
        if(!CanEdit() || Current is not Clip {Kind:"Video" or "Image"} c)return;
        Pause();
        ModifyCurrent(c with{Frame=null,CircleCrop=!c.CircleCrop,FrameShape="Rectangle"});
        if(!c.CircleCrop)Status.Text="Circular crop applied. Drag to move or resize. Use Layers → Source crop to reframe.";
    }
    void EffectsDialog(){
        if(!CanEdit() || Current is not Clip {Kind:"Video" or "Image"} c)return;
        var dialog=PanelDialog("Effects and filters",out var body,660);
        var preview=new Viewbox{Height=Math.Clamp(SystemParameters.WorkArea.Height-535,102,222),Margin=new(0,0,0,9)};
        body.Children.Add(new Border{Child=preview,Background=ColorOf("#0B1722"),CornerRadius=new(8)});
        var presets=new UniformGrid{Columns=5,Margin=new(0,6,0,6)};
        body.Children.Add(presets);
        string[] labels=["Brightness","Contrast","Saturation","Warmth","Tint","Sepia","Blur"];
        var sliders=new Slider[labels.Length];
        var readings=new TextBlock[labels.Length];
        var box=c.Bounds(projectWidth,projectHeight) with{X=0,Y=0,Rotation=0,Opacity=1};
        ImageSource? source=c.Kind=="Image"?PreviewStill(c):c.Start>0?null:c.Poster;
        bool changing=false;
        VisualAdjustments current=new();
        void Paint(bool original=false){
            var sample=c with{Look=original?null:current};
            preview.Child=Composition.Layout(sample,box,new Image{Source=source,Stretch=Stretch.Fill});
        }
        void Update(){
            if(changing)return;
            var v=sliders.Select(s=>s.Value).ToArray();
            for(int i=0;i<v.Length;i++)readings[i].Text=v[i].ToString("0");
            current=new(v[0],v[1],v[2],v[3],v[4],v[5],v[6]);Paint();
        }
        void Set(VisualAdjustments look){
            changing=true;
            double[] values=[look.Brightness,look.Contrast,look.Saturation,look.Warmth,look.Tint,look.Sepia,look.Blur];
            for(int i=0;i<values.Length;i++)sliders[i].Value=values[i];
            changing=false;Update();
        }
        foreach(var (name,look) in new (string,VisualAdjustments)[]{
            ("Original",new()),("Vivid",new(3,15,40)),("Cinema",new(-4,23,-20,-18,9)),("Golden",new(5,6,10,38)),("Cool",new(3,5,5,-38)),
            ("Noir",new(0,34,-100)),("Vintage",new(6,-14,-20,6,3,65)),("Mono",new(0,0,-100)),("Blush",new(7,-10,8,14,33)),("Soft focus",new(5,-8,Blur:12))
        })AddAction(presets,name,()=>Set(look)).Padding=new(2,6,2,6);
        for(int i=0;i<labels.Length;i++){
            var row=new DockPanel{Margin=new(4,3,4,3)};body.Children.Add(row);
            row.Children.Add(new TextBlock{Text=labels[i],Width=108,VerticalAlignment=VerticalAlignment.Center});
            var value=readings[i]=new TextBlock{Width=48,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(value,Dock.Right);row.Children.Add(value);
            var slider=sliders[i]=new Slider{Minimum=i<5?-100:0,Maximum=i==6?60:100,TickFrequency=1,IsSnapToTickEnabled=true,ToolTip=labels[i]};
            slider.ValueChanged+=(_,_)=>Update();row.Children.Add(slider);
        }
        Set(c.Look??new());
        if(c.Kind=="Video" && c.Start>0)dialog.Loaded+=async (_,_)=>{source=await PictureAtStart(c);Paint();};
        var actions=new WrapPanel{Margin=new(0,9,0,0)};body.Children.Add(actions);
        var compare=AddAction(actions,"Hold for original",()=>{});
        compare.PreviewMouseLeftButtonDown+=(_,_)=>Paint(true);
        compare.LostMouseCapture+=(_,_)=>Paint();
        AddAction(actions,"Revert",()=>Set(c.Look??new()));
        AddAction(actions,"Apply",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()==true)ModifyCurrent(c with{Look=current==new VisualAdjustments()?null:current});
    }
}

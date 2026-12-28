using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Luma;
public partial class Editor
{
    readonly ComboBox socialGuide=new(){ItemsSource=new[]{"Social guides off","Instagram Reels","YouTube Shorts","TikTok"},
        SelectedIndex=0,Margin=new(4),ToolTip="Approximate interface margins in the Edit view. Guides never export."};
    void DrawSocialGuide(double unit){
        if(socialGuide.SelectedIndex<=0)return;
        var (top,right,bottom)=socialGuide.SelectedIndex switch{1=>(.14,.16,.25),2=>(.10,.18,.23),_=>(.12,.20,.27)};
        var area=new Rect(projectWidth*.07,projectHeight*top,projectWidth*(1-.07-right),projectHeight*(1-top-bottom));
        var shade=new System.Windows.Shapes.Path{IsHitTestVisible=false,Fill=ColorOf("#75080D19"),
            Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,projectWidth,projectHeight)),new RectangleGeometry(area))};
        Handles.Children.Add(shade);
        Handles.Children.Add(new System.Windows.Shapes.Path{Data=new RectangleGeometry(area),Stroke=ColorOf("#FFCE61"),
            StrokeThickness=unit*1.5,StrokeDashArray=new(){5,3},IsHitTestVisible=false});
        var label=new TextBlock{Text=socialGuide.SelectedItem+"  ·  Safe area",Foreground=Brushes.White,Background=ColorOf("#B5101521"),
            FontSize=Math.Min(11*unit,area.Width/16),Padding=new(4*unit,unit,4*unit,unit),IsHitTestVisible=false};
        Canvas.SetLeft(label,area.X);Canvas.SetTop(label,Math.Max(0,area.Y-18*unit));Handles.Children.Add(label);
    }
    void DecorDialog(object sender,RoutedEventArgs e){
        var targets=FrameTargets(1);
        if(targets.Count==0)return;
        var c=clips[targets.Contains(Index)?Index:targets[0]];
        var dialog=PanelDialog("Corners, border and shadow",out var body,480);
        var b=c.Bounds(projectWidth,projectHeight) with{X=0,Y=0,Rotation=0,Opacity=1};
        var art=new Canvas{Width=b.W+220,Height=b.H+220};
        body.Children.Add(new Border{Background=ColorOf("#64758C"),CornerRadius=new(8),Height=Math.Clamp(SystemParameters.WorkArea.Height-490,95,200),Child=new Viewbox{Child=art}});
        var style=c.Decor??new MediaDecor();
        string color=style.Color;
        Slider Field(string title,double max,double value){
            var row=new DockPanel{Margin=new(3,8,3,6)};
            var label=new TextBlock{Width=152,Text=title+"   "+value};
            var slider=new Slider{Maximum=max,Value=value,TickFrequency=1,IsSnapToTickEnabled=true,ToolTip=title};
            row.Children.Add(label);row.Children.Add(slider);body.Children.Add(row);
            slider.ValueChanged+=(_,_)=>label.Text=title+"   "+slider.Value;
            return slider;
        }
        var radius=Field("Corner radius",500,style.Radius);
        var border=Field("Border width",100,style.Border);
        var shadow=Field("Shadow %",100,style.Shadow);
        var depth=Field("Shadow offset",100,style.Depth);
        var choose=AddAction(body,"Border color",()=>{});
        MediaDecor? Result()=>radius.Value+border.Value+shadow.Value==0?null:new(radius.Value,border.Value,color,shadow.Value,depth.Value);
        ImageSource? picture=c.Kind=="Image"?PreviewStill(c):c.Poster;
        void Paint(){
            choose.Content="Border color     "+color;
            art.Children.Clear();
            art.Children.Add(Composition.Layout(c with{Decor=Result()},b with{X=110,Y=110},new Image{Source=picture,Stretch=Stretch.Fill}));
        }
        dialog.Loaded+=async (_,_)=>{
            if(c.Kind=="Video"){picture=await PictureAtStart(c with{Start=Math.Clamp(c.Start+(PreviewTime-c.At)*c.Speed,c.Start,Math.Max(c.Start,c.End-.034))})??picture;if(dialog.IsVisible)Paint();}
        };
        foreach(var slider in new[]{radius,border,shadow,depth})slider.ValueChanged+=(_,_)=>Paint();
        choose.Click+=(_,_)=>{if(PickColor(color,false,out string hex)){color=hex;if(border.Value==0)border.Value=6;Paint();}};
        var note=new TextBlock{Style=(Style)FindResource("Note"),Text="Sizes use canvas pixels. Shaped masks keep their outline."};body.Children.Add(note);
        var actions=new WrapPanel();body.Children.Add(actions);
        AddAction(actions,"Apply to "+targets.Count,()=>{
            if(CommitFrames(targets,item=>item with{Decor=Result()},null,out string error))dialog.DialogResult=true;
            else note.Text=error;
        }).Style=(Style)FindResource("Primary");
        AddAction(actions,"Reset",()=>{radius.Value=border.Value=shadow.Value=0;depth.Value=16;color="#FFFFFF";Paint();});
        AddAction(actions,"Cancel",dialog.Close).IsCancel=true;
        Paint();dialog.ShowDialog();
    }

    sealed record SavedFrame(string Name,int Width,int Height,TransformSpec Box,Framing? Frame,bool Circle,string Mask,MediaDecor? Decor){
        internal static SavedFrame From(string name,Clip c,int w,int h)=>new(name,w,h,c.Bounds(w,h),c.Frame,c.CircleCrop,c.FrameShape,c.Decor);
        internal bool Valid=>!string.IsNullOrWhiteSpace(Name) && ValidCanvasSize(Width,Height) && Box?.IsValid()==true &&
            Frame?.Valid!=false && Decor?.Valid!=false && FrameMask.Names.Contains(Mask);
        internal Clip Apply(Clip c,int w,int h){
            double x=(double)w/Width,y=(double)h/Height;
            var box=Box with{X=Box.X*x,Y=Box.Y*y,W=Box.W*x,H=Box.H*y,Opacity=c.Box?.Opacity??1};
            var item=c with{Box=box,Frame=null,Portrait=null,CircleCrop=Circle,FrameShape=Mask,Decor=Decor};
            if(Frame is not {} f)return item;
            return Reposition(item,w,h,f.Ratio,f.Zoom,f.PanX,f.PanY,f.Backdrop,f.Color,f.Blur);
        }
    }
    void SavedFramingDialog(object sender,RoutedEventArgs e){
        var targets=FrameTargets(1);
        if(targets.Count==0)return;
        var source=clips[targets.Contains(Index)?Index:targets[0]];
        var path=System.IO.Path.Combine(DataDir,"framing-presets.json");
        List<SavedFrame> items;
        try{
            items=!File.Exists(path)?[]:JsonSerializer.Deserialize<List<SavedFrame>>(File.ReadAllText(path))??[];
            items.RemoveAll(f=>f==null || !f.Valid);
        }catch(Exception ex){Status.Text="Cannot read framing presets. "+ex.Message;return;}
        var dialog=PanelDialog("My framing presets",out var body,464);
        body.Children.Add(new TextBlock{Text="Save the current clip’s layout, crop, color or blur and border settings. Media layers and subject tracking stay with the project.",TextWrapping=TextWrapping.Wrap,Margin=new(3,0,3,9)});
        var row=new DockPanel();body.Children.Add(row);
        var name=new TextBox{MaxLength=60,Margin=new(3),ToolTip="Name your framing preset",VerticalContentAlignment=VerticalAlignment.Center};
        var list=new ListBox{Background=(Brush)FindResource("Base"),Foreground=dialog.Foreground,BorderThickness=new(0),Height=190,DisplayMemberPath="Name",Margin=new(3,8,3,8)};
        var hint=new TextBlock{Style=(Style)FindResource("Note"),TextWrapping=TextWrapping.Wrap};
        void Refresh(int index){
            list.ItemsSource=null;list.ItemsSource=items;list.SelectedIndex=Math.Min(index,items.Count-1);
            hint.Text=items.Count==0?"Enter a name above to save your first preset.":"Select a layout to apply it to the selected photos and videos.";
        }
        void Write(List<SavedFrame> updated,int index){
            try{AtomicWrite(path,updated);items=updated;Refresh(index);}
            catch(Exception ex){hint.Text=ex.Message;}
        }
        var save=AddAction(row,"Save current",()=>{
            var value=name.Text.Trim();
            if(value.Length==0 || items.Any(f=>string.Equals(f.Name,value,StringComparison.OrdinalIgnoreCase))){hint.Text="Enter a new, unique name.";return;}
            Write([SavedFrame.From(value,source,projectWidth,projectHeight),..items],0);name.Clear();
        });
        DockPanel.SetDock(save,Dock.Right);row.Children.Add(name);
        body.Children.Add(list);body.Children.Add(hint);
        var actions=new WrapPanel();body.Children.Add(actions);
        var apply=AddAction(actions,"Apply to "+targets.Count,()=>{
            if(list.SelectedItem is not SavedFrame f)return;
            if(CommitFrames(targets,c=>f.Apply(c,projectWidth,projectHeight),null,out var error))dialog.DialogResult=true;
            else hint.Text=error;
        });
        apply.Style=(Style)FindResource("Primary");
        var delete=AddAction(actions,"Delete",()=>{
            if(list.SelectedItem is SavedFrame f && MessageBox.Show(dialog,"Delete "+f.Name+"?","My framing presets",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                Write(items.Where(o=>o!=f).ToList(),list.SelectedIndex);
        });
        AddAction(actions,"Close",dialog.Close).IsCancel=true;
        list.SelectionChanged+=(_,_)=>apply.IsEnabled=delete.IsEnabled=list.SelectedIndex>=0;
        apply.IsEnabled=delete.IsEnabled=false;
        Refresh(0);dialog.ShowDialog();
    }
}

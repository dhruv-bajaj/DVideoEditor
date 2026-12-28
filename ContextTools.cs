using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Luma;
public partial class Editor
{
    ArtSpec? copiedStyle;
    readonly StackPanel quick=new(){Orientation=Orientation.Horizontal};
    Border? quickBox;
    void SetupContextBar(){
        quickBox=new Border{Child=new Viewbox{Child=quick,StretchDirection=StretchDirection.DownOnly},
            CornerRadius=new(9),Padding=new(3),BorderThickness=new(1),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Visibility=Visibility.Collapsed};
        quickBox.SetResourceReference(Border.BackgroundProperty,"Surface");
        quickBox.SetResourceReference(Border.BorderBrushProperty,"Line");
        Viewport.Children.Add(quickBox);
        StageScroll.ScrollChanged+=(_,e)=>{if(ReferenceEquals(e.OriginalSource,StageScroll))RefreshContextBar();};
        CleanPreview.IsVisibleChanged+=(_,_)=>RefreshContextBar();
        Handles.MouseRightButtonUp+=(_,e)=>{
            var i=HitLayer(e.GetPosition(Handles),true);
            if(i<0)return;
            e.Handled=true;
            if(selection.Contains(i) && selection.Count>1){
                Pause();Index=i;DrawLane();UpdateInspector();RefreshPreview(true);
            }else Pick(i);
            var menu=BuildMenu(i,cursor,clips[i].Track);
            menu.PlacementTarget=Handles;
            menu.IsOpen=true;
        };
    }
    void RefreshContextBar(){
        if(quickBox==null)return;
        if(playing || moving!=null || !Handles.IsHitTestVisible || CleanPreview.Visibility==Visibility.Visible ||
           Current is not Clip c || selection.Count!=1 || !VisibleBox(c) ||
           Locked(c) || (c.Track==0 && c.Kind is not ("Text" or "Caption" or "Image")) || c.Kind=="Background"){
            quickBox.Visibility=Visibility.Collapsed;return;
        }
        if(!ReferenceEquals(quick.Tag,c)){
            quick.Children.Clear();quick.Tag=c;
            void Add(string name,Action action){
                var b=AddAction(quick,name,action);b.Padding=new(6,3,6,3);b.FontSize=12;
            }
            if(c.Kind is "Text" or "Caption" && c.Art is {} art)AddTextToolbar(art);
            else if(c.Graphic)Add("Color",ChooseInk);
            else{Add("Crop",CropDialog);Add("Fit",()=>FitMedia(false));Add("Fill",()=>FitMedia(true));}
            Add("Animate",()=>MotionClick(this,new()));
            Add("•••",()=>{
                var menu=BuildMenu(Index,cursor,c.Track);
                menu.PlacementTarget=quick;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
            });
        }
        PositionToolbar(c);
    }
    void EditSelectedText(){
        if(!CanEdit() || Current is not Clip c)return;
        if(!VisibleBox(c))SeekProject(c.At);
        if(!VisibleBox(c)){Status.Text="Show the layer before editing";return;}
        EditTitle();
    }
    void ChangeStyle(Func<ArtSpec,ArtSpec> edit){
        if(Current is Clip {Art:ArtSpec a} c && CanEdit())
            ModifyCurrent(c with{Art=edit(a),StyleOverride=c.Kind=="Caption" || c.StyleOverride});
    }
    void ChooseInk(){
        if(Current?.Art is ArtSpec a && PickColor(a.Color,true,out var hex))ChangeStyle(s=>s with{Color=hex});
    }
    void CopyStyle(){
        if(Current?.Art is not ArtSpec a)return;
        copiedStyle=a;Status.Text="Text style copied";
    }
    void PasteStyle(){
        if(copiedStyle is ArtSpec a)ChangeStyle(old=>a with{Text=old.Text,Rich=old.Text==a.Text?a.Rich:""});
    }
    static void Sub(MenuItem parent,string name,Action action,bool check=false){
        var option=new MenuItem{Header=name,IsChecked=check};
        option.Click+=(_,_)=>action();parent.Items.Add(option);
    }
    MenuItem TextOptions(Clip c,bool edit){
        var m=new MenuItem{Header="Text formatting",IsEnabled=edit};
        Sub(m,"Text color…",ChooseInk);
        Sub(m,"Bold",()=>ChangeStyle(a=>a with{Bold=!a.Bold}),c.Art!.Bold);
        Sub(m,"Italic",()=>ChangeStyle(a=>a with{Italic=!a.Italic}),c.Art.Italic);
        Sub(m,"Underline",()=>ChangeStyle(a=>a with{Underline=!a.Underline}),c.Art.Underline);
        foreach(var align in new[]{"Left","Center","Right"})Sub(m,align,()=>ChangeStyle(a=>a with{Align=align}),c.Art.Align==align);
        return m;
    }
    static Clip StillStart(Clip c,double at){
        double length=c.Until-at;
        return c with{Start=0,At=at,End=length,Duration=Math.Max(c.Duration,length),Markers=RebaseStillMarkers(c,at)};
    }
    void ImageEnd(double end){
        if(Current is not Clip {Kind:"Image"} c || !CanEdit())return;
        if(end<=c.At){Status.Text="Choose an end after the image starts";return;}
        Replace(c with{Start=0,End=end-c.At,Duration=Math.Max(c.Duration,end-c.At),Markers=RebaseStillMarkers(c,c.At)});
    }
    MenuItem ImageOptions(Clip c,bool edit){
        var m=new MenuItem{Header="Image duration",IsEnabled=edit};
        Sub(m,"End at playhead",()=>ImageEnd(Frame(cursor)));
        Sub(m,"Extend to project end",()=>ImageEnd(Duration));
        Sub(m,"Match audio duration",()=>{
            var audio=clips.Where(x=>x.Kind=="Audio").ToArray();
            if(audio.Length==0){Status.Text="Add audio to a separate track first";return;}
            ImageEnd(audio.Max(x=>x.Until));
        });
        Sub(m,"Set duration…",()=>{ShowClip(this,new());Span.BringIntoView();Span.Focus();Span.SelectAll();});
        return m;
    }
    void FitMedia(bool cover){
        if(Current is Clip c && c.Kind is "Video" or "Image")
            ModifyCurrent(c with{Portrait=null,Frame=null,Box=new(0,0,projectWidth,projectHeight,Opacity:c.Box?.Opacity??1,Cover:cover)});
    }
    void SetImageBackground(){
        if(Current is not Clip {Kind:"Image"} c || !CanEdit())return;
        if(TrackBy(0).Locked || (c.Track!=0 && clips.Any(x=>x.Track==0 && x.At<c.Until && x.Until>c.At && !Starter))){
            Status.Text="Free the main track at this time before setting a background";return;
        }
        var next=clips.ToList();
        next[Index]=c with{Track=0,Box=new(0,0,projectWidth,projectHeight,Cover:true)};
        int active=Index;
        if(Starter){
            int blank=next.FindIndex(x=>x.Kind=="Background" && x.Track==0);
            if(blank>=0){next.RemoveAt(blank);if(blank<active)active--;}
        }
        Commit(next,active);
    }
    bool CheckEditing6(Clip image,Clip video){
        PlaceClip(image,0,2);
        if(Current is not Clip c || !Replace(StillStart(c,1)) || Current?.At!=1)return false;
        ImageEnd(12);FitMedia(true);
        if(Current?.Until!=12 || Current.Box?.Cover!=true)return false;
        InsertGraphic("Text",new("One",Bold:true),new(100,200,500,200));
        CopyStyle();
        InsertGraphic("Text",new("Two"),new(200,200,500,200));
        PasteStyle();
        return Current?.Art is {Text:"Two",Bold:true};
    }
}

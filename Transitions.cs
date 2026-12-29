using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luma;

static class TransitionFx
{
    internal static readonly string[] Names=["None","Dissolve","Fade to black","Fade to white","Slide","Wipe","Zoom","Fade","Push","Circle","Blur","Flash","Split"];
    internal static string ColorHex(Clip c)=>c.Transition switch{
        "Fade to white"=>"#FFFFFF","Fade to black"=>"#000000",
        _=>c.FadeColor is {Length:7} s && s[0]=='#' && s.Skip(1).All(Uri.IsHexDigit)?s:"#000000"
    };
    internal static bool Adjacent(Clip a,Clip b)=>a.Track==b.Track && a.Kind is "Image" or "Video" &&
        b.Kind is "Image" or "Video" && Math.Abs(a.Until-b.At)<.000001;
    internal static double Length(Clip c)=>Math.Min(c.Length,Math.Clamp(c.TransitionSeconds,.1,3));
}

public partial class Editor
{
    Clip? Neighbour(Clip c)=>TimelineIndex.Neighbour(c);
    bool CanTransition(int left)=>left>=0 && left<clips.Count && clips[left].Kind is "Video" or "Image" && !Locked(clips[left]) &&
        Neighbour(clips[left]) is Clip right && !Locked(right);
    readonly Dictionary<int,PreviewLayer> upcoming=new();
    readonly record struct FirstFrameKey(string Path,DateTime Stamp,double Start,int Edge=1280);
    readonly LinkedList<FirstFrameKey> frameOrder=new();
    readonly Dictionary<FirstFrameKey,LinkedListNode<FirstFrameKey>> frameNodes=new();
    long pictureBytes,frameGeneration;
    void ClearVideoFrames(){
        frameOrder.Clear();frameNodes.Clear();firstPictures.Clear();pictureBytes=0;frameGeneration++;
    }
    static long SampleBytesUsed(ImageSource frame)=>frame is System.Windows.Media.Imaging.BitmapSource bmp?
        (long)bmp.PixelWidth*bmp.PixelHeight*Math.Max(4,(bmp.Format.BitsPerPixel+7)/8):0;
    bool FindPicture(FirstFrameKey key,out ImageSource? picture){
        if(!firstPictures.TryGetValue(key,out picture))return false;
        var node=frameNodes[key];frameOrder.Remove(node);frameOrder.AddFirst(node);return true;
    }
    void RememberPicture(FirstFrameKey key,ImageSource picture){
        if(FindPicture(key,out _))return;
        long size=SampleBytesUsed(picture),budget=(long)Perf.RamMB*1024*1024;
        if(size==0 || size>budget)return;
        while(frameOrder.Last is {} last && (size+pictureBytes>budget || frameOrder.Count>=8192)){
            pictureBytes-=SampleBytesUsed(firstPictures[last.Value]);
            firstPictures.Remove(last.Value);frameNodes.Remove(last.Value);frameOrder.RemoveLast();
        }
        frameNodes[key]=frameOrder.AddFirst(key);firstPictures[key]=picture;pictureBytes+=size;
    }
    readonly Dictionary<FirstFrameKey,ImageSource> firstPictures=new();
    readonly Dictionary<FirstFrameKey,Task<ImageSource>> decoding=new();
    readonly SemaphoreSlim decoderSlots=new(2,2);

    Canvas FrameHost(FrameworkElement child)=>new(){
        Width=projectWidth,Height=projectHeight,ClipToBounds=true,IsHitTestVisible=false,
        RenderTransformOrigin=new(.5,.5),Children={child,new Border{Width=projectWidth,Height=projectHeight,Opacity=0}}};
    FrameworkElement StillLayer(Clip c){
        var image=new Image{Stretch=Stretch.Fill};
        var b=c.Bounds(projectWidth,projectHeight);
        if(c.Portrait!=null)b=c.Portrait.At(b,c.Start);
        var layout=Composition.Layout(c,b,image);
        SetPicture(image,c,()=>Composition.Position(layout,b));
        Composition.Position(layout,b);
        return layout;
    }
    static void ResetHost(Canvas host){
        host.Opacity=1;host.RenderTransform=Transform.Identity;host.Effect=null;
        host.Clip=null;host.Background=null;
        ((Border)host.Children[^1]).Opacity=0;
    }
    void AnimateCut(Canvas from,Canvas to,Clip c,double progress){
        double p=Math.Clamp(progress,0,1);
        if(c.TransitionEase)p=p*p*(3-2*p);
        ResetHost(from);ResetHost(to);
        if(c.Track==0)to.Background=ColorOf(background);
        double w=to.Width,h=to.Height;
        double dx=c.Direction=="Right"?1:c.Direction is "Up" or "Down"?0:-1;
        double dy=c.Direction=="Down"?1:c.Direction=="Up"?-1:0;
        var color=(Border)to.Children[^1];
        double center=1-Math.Abs(1-2*p);
        switch(c.Transition){
            case "Slide":case "Push":
                to.RenderTransform=new TranslateTransform(-w*dx*(1-p),-h*dy*(1-p));
                if(c.Transition=="Push")from.RenderTransform=new TranslateTransform(w*dx*p,h*dy*p);
                break;
            case "Wipe":
                to.Clip=new RectangleGeometry(new Rect(dx<0?w*(1-p):0,dy<0?h*(1-p):0,dx==0?w:w*p,dy==0?h:h*p));
                break;
            case "Split":
                to.Clip=new RectangleGeometry(c.Direction=="Vertical"?new Rect(0,h*(1-p)/2,w,h*p):new Rect(w*(1-p)/2,0,w*p,h));
                break;
            case "Circle":
                double r=Math.Sqrt(w*w+h*h)/2*(c.Direction=="In"?1-p:p);
                var disc=new EllipseGeometry(new Point(w/2,h/2),r,r);
                to.Clip=c.Direction=="In"?new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,w,h)),disc):disc;
                break;
            case "Fade":case "Fade to black":case "Fade to white":
                color.Background=ColorOf(TransitionFx.ColorHex(c));
                color.Opacity=p<.5?1:2-2*p;
                to.Opacity=p<.5?2*p:1;
                break;
            case "Flash":
                color.Background=ColorOf(TransitionFx.ColorHex(c));color.Opacity=center*Math.Clamp(c.Intensity,0,1);
                to.Opacity=p+(1-p)*color.Opacity;
                break;
            case "Blur":
                from.Effect=to.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=42*Math.Clamp(c.Intensity,0,1)*center};
                to.Opacity=p;break;
            case "Zoom":
                if(c.Direction=="Out")to.RenderTransform=new ScaleTransform(2-p,2-p);
                else from.RenderTransform=new ScaleTransform(1+p,1+p);
                to.Opacity=p;break;
            default:to.Opacity=c.Transition=="None"?(p>=1?1:0):p;break;
        }
    }

    void UpdateTransitions(bool seek){
        var required=new HashSet<int>();
        foreach(var (track,layer) in layers){
            var c=layer.Clip;
            if(layer.Host==null || c.Kind is not ("Image" or "Video"))continue;
            ResetHost(layer.Host);
            if(c.LayerHidden || TrackBy(track).Hidden){layer.Host.Opacity=0;continue;}
            double duration=c.Transition=="None"?0:TransitionFx.Length(c);
            double remaining=c.Until-PreviewTime;
            if(remaining>duration+.75 || Neighbour(c) is not Clip right || right.Missing || right.LayerHidden)continue;
            if(ContinuousSource(c,right))continue;
            required.Add(track);
            if(!upcoming.TryGetValue(track,out var next) || !ReferenceEquals(next.Clip,right)){
                if(next!=null)ReleaseLayer(next);
                next=new PreviewLayer(right){Warming=true};
                OpenLayer(next);
                if(next.Host==null)continue;
                upcoming[track]=next;
            }
            if(next.Failed || next.Host==null)continue;
            ApplyMediaScale(next);
            RefreshVideoImage(next,right.At);
            Panel.SetZIndex(next.Host,Panel.GetZIndex(layer.Host)+1);
            ResetHost(next.Host);
            if(next.Player is MediaElement player && !next.Opening){
                if(seek || Math.Abs(player.Position.TotalSeconds-right.Start)>.01)
                    player.Position=TimeSpan.FromSeconds(right.Start);
            }
            if(duration<=0 || duration<remaining)next.Host.Opacity=0;
            else AnimateCut(layer.Host,next.Host,c,1-remaining/duration);
        }
        foreach(var id in upcoming.Keys.Where(k=>!required.Contains(k)).ToArray()){
            ReleaseLayer(upcoming[id]);upcoming.Remove(id);
        }
    }
    async Task<ImageSource> SampleFrame(FirstFrameKey key){
        var token=waveStop.Token;
        await decoderSlots.WaitAsync(token);
        try{return await DecodePreviewStill(key.Path,key.Start,key.Edge,token);}
        finally{decoderSlots.Release();}
    }
    async void SetPicture(Image image,Clip c,Action position){
        if(c.Start==0)image.Source=c.Poster;
        image.Source=await PictureAtStart(c);
        position();
    }
    async System.Threading.Tasks.Task<ImageSource?> PictureAtStart(Clip c,int edge=1280){
        if(c.Kind=="Image")return PreviewStill(c);
        if(c.Missing || !File.Exists(c.FilePath))return null;
        try{
            var key=new FirstFrameKey(c.FilePath,File.GetLastWriteTimeUtc(c.FilePath),c.Start,edge);
            long generation=frameGeneration;
            if(!FindPicture(key,out var frame)){
                // Copies with different transforms or colors share the same source frame.
                if(!decoding.TryGetValue(key,out var pending))decoding[key]=pending=SampleFrame(key);
                try{frame=await pending;}
                finally{decoding.Remove(key);}
                if(generation==frameGeneration)RememberPicture(key,frame);
            }
            return frame;
        }catch(Exception){return c.Start>0?null:c.Poster;}
    }


    void EditTransition(int left){
        if(!CanTransition(left)){Status.Text="Choose two touching video or image clips on an unlocked track.";return;}
        var c=clips[left];
        var dialog=PanelDialog("Transition",out var body,720);
        var from=FrameHost(StillLayer(c));
        var to=FrameHost(StillLayer(Neighbour(c)!));
        var stage=new Grid{Width=projectWidth,Height=projectHeight,Background=ColorOf(background),
            ClipToBounds=true,Children={from,to}};
        body.Children.Add(new Viewbox{Child=stage,Height=145,Margin=new(3,0,3,10)});
        string selected=c.Transition=="None"?"Dissolve":c.Transition;
        string shade=c.FadeColor;
        var row=new DockPanel();
        var cards=new System.Windows.Controls.Primitives.UniformGrid{Columns=5,Rows=3};
        body.Children.Add(cards);
        var directions=new ComboBox{Width=140,Padding=new(6),Margin=new(3)};
        var intensity=new Slider{Minimum=.1,Maximum=1,Value=Math.Clamp(c.Intensity,.1,1),Width=112,Margin=new(8,6,8,3),ToolTip="Intensity"};
        var slider=new Slider{Minimum=.1,Maximum=3,Value=c.TransitionSeconds,TickFrequency=.1,IsSnapToTickEnabled=true,Margin=new(5,8,5,4)};
        var seconds=new TextBlock{Margin=new(5,6,5,4)};
        var easing=new CheckBox{Content="Ease in and out",IsChecked=c.TransitionEase,Margin=new(5,8,10,8)};
        var all=new CheckBox{Content="Apply to all unlocked joins",Margin=new(4,8,4,8)};
        var controls=new WrapPanel{Margin=new(0,6,0,0)};
        body.Children.Add(controls);
        controls.Children.Add(directions);
        var clock=new Stopwatch();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
        var palette=new Button{Content="Color",Style=(Style)FindResource(typeof(Button))};
        controls.Children.Add(palette);
        palette.Click+=(_,_)=>ChooseColor();
        controls.Children.Add(intensity);controls.Children.Add(easing);controls.Children.Add(all);
        row.Children.Add(seconds);row.Children.Add(slider);body.Children.Add(row);
        body.Children.Add(new TextBlock{Text="Visual only. The incoming clip holds its first retained frame until the cut.",Style=(Style)FindResource("Note")});
        var actions=new WrapPanel();body.Children.Add(actions);
        var buttons=new Dictionary<string,Button>();
        void ChooseColor(){
            if(PickColor(shade,false,out var color)){shade=color;Refresh();}
        }
        Clip Applied(Clip clip)=>clip with{Transition=selected,Direction=directions.SelectedItem as string??"Left",FadeColor=shade,
            Intensity=intensity.Value,TransitionSeconds=slider.Value,TransitionEase=easing.IsChecked==true};
        void Refresh(){
            seconds.Text=$"Duration   {slider.Value:0.0} s";
            palette.Background=ColorOf(shade);
            var rgb=((SolidColorBrush)palette.Background).Color;
            palette.Foreground=rgb.R+2*rgb.G+rgb.B>520?Brushes.Black:Brushes.White;
            clock.Restart();timer.Start();
        }
        void Choose(string name){
            if(name=="Flash" && selected!="Flash")shade="#FFFFFF";
            selected=name;
            string[] opts=name switch{
                "Slide" or "Push" or "Wipe"=>["Left","Right","Up","Down"],
                "Circle" or "Zoom"=>["In","Out"],
                "Split"=>["Horizontal","Vertical"],_=>[]};
            directions.ItemsSource=opts;
            directions.SelectedIndex=opts.Length==0?-1:Math.Max(0,Array.IndexOf(opts,c.Direction));
            directions.Visibility=opts.Length==0?Visibility.Collapsed:Visibility.Visible;
            palette.Visibility=name is "Flash" or "Fade"?Visibility.Visible:Visibility.Collapsed;
            intensity.Visibility=name is "Flash" or "Blur"?Visibility.Visible:Visibility.Collapsed;
            foreach(var pair in buttons){
                pair.Value.Background=ColorOf(pair.Key==name?"#9CEFD5":"#293F4D");
                pair.Value.Foreground=pair.Key==name?Brushes.Black:Brushes.White;
            }
            Refresh();
        }
        foreach(string name in TransitionFx.Names){
            var button=AddAction(cards,name=="Fade"?"Custom fade":name,()=>Choose(name));
            buttons[name]=button;
            button.Padding=new(3,4,3,4);
            var tile=new StackPanel{Orientation=Orientation.Horizontal};
            var thumb=new Border{Width=30,Height=21,Margin=new(0,0,5,0),CornerRadius=new(3),
                Background=new LinearGradientBrush(ColorOf("#336C82").Color,ColorOf("#EF9268").Color,30)};
            var fallback=thumb.Background;
            tile.Children.Add(thumb);
            tile.Children.Add(new TextBlock{Text=button.Content.ToString(),FontSize=11,VerticalAlignment=VerticalAlignment.Center});
            button.Content=tile;
            button.MouseEnter+=(_,_)=>{
                thumb.Background=new VisualBrush(stage){Stretch=Stretch.UniformToFill};
                clock.Restart();timer.Start();
            };
            button.MouseLeave+=(_,_)=>{thumb.Background=fallback;Refresh();};
        }
        timer.Tick+=(_,_)=>{
            string preview=buttons.FirstOrDefault(x=>x.Value.IsMouseOver).Key??selected;
            double t=clock.Elapsed.TotalSeconds/Math.Min(c.Length,slider.Value);
            var fx=Applied(c) with{Transition=preview};
            if(preview=="Flash" && selected!="Flash")fx=fx with{FadeColor="#FFFFFF"};
            AnimateCut(from,to,fx,t);
            if(t>=1)timer.Stop();
        };
        directions.SelectionChanged+=(_,_)=>Refresh();
        intensity.ValueChanged+=(_,_)=>Refresh();
        slider.ValueChanged+=(_,_)=>Refresh();
        easing.Click+=(_,_)=>Refresh();
        dialog.Loaded+=(_,_)=>Choose(selected);
        dialog.Closed+=(_,_)=>timer.Stop();
        AddAction(actions,"Preview",Refresh);
        AddAction(actions,"Apply",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Remove",()=>{selected="None";dialog.DialogResult=true;});
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        var edits=clips.ToList();
        for(int i=0;i<clips.Count;i++)
            if(i==left || (all.IsChecked==true && CanTransition(i)))edits[i]=Applied(clips[i]);
        if(Commit(edits,left))SeekProject(c.Until-TransitionFx.Length(edits[left]));
    }
}

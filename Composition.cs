using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

public sealed record TransformSpec(double X,double Y,double W,double H,double Rotation=0,double Opacity=1,
    bool Cover=false,double CropX=0,double CropY=0,double CropW=1,double CropH=1)
{
    public bool IsValid()=>double.IsFinite(X+Y+W+H+Rotation+Opacity+CropX+CropY+CropW+CropH) &&
        W>=1 && H>=1 && W<=8192 && H<=8192 && Opacity>=0 && Opacity<=1 &&
        CropX>=0 && CropY>=0 && CropW>0 && CropH>0 && CropX+CropW<=1.000001 && CropY+CropH<=1.000001;
}

static partial class Composition
{
    internal static FrameworkElement Source(Canvas host)=>host is TrimCanvas?Source((Canvas)host.Children[0]):host.Children[0] is Canvas inner && inner.Tag is Framing?
        (FrameworkElement)inner.Children[0]:(FrameworkElement)host.Children[0];

    public static void Position(FrameworkElement view,TransformSpec box){
        view.Width=box.W;view.Height=box.H;
        Canvas.SetLeft(view,box.X);Canvas.SetTop(view,box.Y);
        view.RenderTransformOrigin=new Point(.5,.5);
        view.RenderTransform=new RotateTransform(box.Rotation);
        view.Opacity=box.Opacity;
        if(view is TrimCanvas shell){UpdateDecor(shell,box);return;}
        if(view is Canvas canvas && canvas.Children.Count>0){
            var media=Source(canvas);
            if(canvas.Tag is Clip {Frame:{} frame} && canvas.Children[0] is Canvas mask){
                double fw=box.W*frame.W,fh=box.H*frame.H;
                mask.Width=fw;mask.Height=fh;
                Canvas.SetLeft(mask,box.W*frame.X);Canvas.SetTop(mask,box.H*frame.Y);
                media.Width=fw/box.CropW;media.Height=fh/box.CropH;
                Canvas.SetLeft(media,-box.CropX*media.Width);Canvas.SetTop(media,-box.CropY*media.Height);
                if(canvas.Children.Count>1 && canvas.Children[1] is FrameworkElement fill){
                    double extra=frame.Blur*1.5;
                    fill.Width=box.W+extra*2;fill.Height=box.H+extra*2;
                    Canvas.SetLeft(fill,-extra);Canvas.SetTop(fill,-extra);
                }
                return;
            }
            bool circular=canvas.Tag is Clip {CircleCrop:true};
            double diameter=Math.Min(box.W,box.H);
            canvas.Clip=canvas.Tag is Clip c?FrameMask.Create(FrameMask.Name(c),box.W,box.H):null;
            double w=0,h=0;
            if(media is Image image && image.Source is BitmapSource src){w=src.PixelWidth;h=src.PixelHeight;}
            if(media is MediaElement video){w=video.NaturalVideoWidth;h=video.NaturalVideoHeight;}
            if(w<=0 || h<=0)return;
            double cw=w*box.CropW,ch=h*box.CropH;
            double scale=circular?diameter/Math.Min(cw,ch):box.Cover || canvas.Clip!=null?Math.Max(box.W/cw,box.H/ch):Math.Min(box.W/cw,box.H/ch);
            media.Width=w*scale;media.Height=h*scale;
            Canvas.SetLeft(media,(box.W-cw*scale)/2-box.CropX*media.Width);
            Canvas.SetTop(media,(box.H-ch*scale)/2-box.CropY*media.Height);
            media.Clip=new RectangleGeometry(new Rect(box.CropX*media.Width,box.CropY*media.Height,cw*scale,ch*scale));
        }
    }

    public static FrameworkElement Layout(Clip c,TransformSpec box,FrameworkElement? source=null){
        FrameworkElement element;
        if(c.Graphic)element=new Grid{ClipToBounds=true,Children={Artwork.Create(c,box)}};
        else{
            if(c.Frame is {} frame){
                var mask=new Canvas{ClipToBounds=true,Tag=frame,Children={source!}};
                var host=new Canvas{Tag=c,ClipToBounds=true,Children={mask}};
                if(frame.Backdrop=="Color")host.Background=Artwork.BrushFor(frame.Color);
                if(frame.Backdrop=="Blur"){
                    var fill=new Border{Background=new VisualBrush(source){Stretch=Stretch.UniformToFill,AutoLayoutContent=false},
                        Effect=new System.Windows.Media.Effects.BlurEffect{Radius=frame.Blur}};
                    Panel.SetZIndex(fill,-1);host.Children.Add(fill);
                }
                element=host;
            }else element=new Canvas{Tag=c,ClipToBounds=true,Children={source!}};
            if(c.Look is {} look)look.Apply(source!,element);
        }
        if(c.Decor!=null && !c.Graphic)element=Decorate(c,element);
        Position(element,box);
        return element;
    }

    // Paint the exact same project-space layer into an alpha PNG for the encoder.
    public static void Rasterize(Clip clip,int width,int height,string path){
        var root=new Canvas{Width=width,Height=height,ClipToBounds=true};
        root.Children.Add(Layout(clip,clip.Bounds(width,height)));
        root.Measure(new Size(width,height));
        root.Arrange(new Rect(0,0,width,height));
        root.UpdateLayout();
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(path);
        encoder.Save(file);
    }
}

public partial class Editor
{
    void SetupComposition(){
        CanvasScale.ItemsSource=new[]{"Fit","25%","50%","75%","100%","150%","200%"};
        CanvasScale.SelectedIndex=0;
        CanvasScale.SelectionChanged+=(_,_)=>SizeStage();
        Viewport.SizeChanged+=(_,_)=>SizeStage();
        ShowClip(this,new RoutedEventArgs());
    }
    void SizeStage(){
        var zoom=CanvasScale.SelectedIndex switch{-1 or 7=>gestureZoom,1=>.25,2=>.5,3=>.75,4=>1,5=>1.5,6=>2,
            _=>Math.Max(.01,Math.Min((Viewport.ActualWidth-2)/projectWidth,(Viewport.ActualHeight-2)/projectHeight))};
        StageView.Width=projectWidth*zoom;
        StageView.Height=projectHeight*zoom;
        Canvas.SetTop(Welcome,projectHeight/2-24);
        if(IsLoaded)Dispatcher.InvokeAsync(UpdateCanvasTools,System.Windows.Threading.DispatcherPriority.Loaded);
    }
    void InspectorPage(StackPanel page,Button button,bool reveal=true){
        if(reveal && InspectorPanel.Visibility!=Visibility.Visible)ToggleInspectorPane(this,new RoutedEventArgs());
        foreach(var p in new[]{TimingPanel,TransformPanel,TitlePanel})p.Visibility=p==page?Visibility.Visible:Visibility.Collapsed;
        foreach(var b in new[]{ClipTab,LayerTab,StyleTab})b.SetResourceReference(BackgroundProperty,b==button?"Selected":"Card");
        InspectorScroll.ScrollToTop();
    }
    void ShowClip(object s,RoutedEventArgs e)=>InspectorPage(TimingPanel,ClipTab);
    void ShowLayer(object s,RoutedEventArgs e)=>InspectorPage(TransformPanel,LayerTab);
    void ShowStyle(object s,RoutedEventArgs e)=>InspectorPage(TitlePanel,StyleTab);
    void Pick(int index){
        Pause();
        selection.Clear();Index=index;
        if(index>=0)selection.Add(index);
        DrawLane();UpdateInspector();RefreshPreview(true);
        if(index>=0 && Current?.Art!=null)ShowStyle(this,new());
        else if(index>=0)ShowLayer(this,new());
    }
    void ModifyCurrent(Clip next){
        if(Current is not Clip old || !CanEdit() || TrackBy(old.Track).Hidden)return;
        if(old.PositionLocked && old.Box!=next.Box){Status.Text="Unlock position first";return;}
        if(next.Box==null)next=next with{Frame=null,Portrait=null};
        if(old.Portrait!=null && next.Portrait==old.Portrait && old.Box is {} before &&
            (next.Box is not {} after || Math.Abs(before.CropX-after.CropX)+Math.Abs(before.CropY-after.CropY)+
             Math.Abs(before.CropW-after.CropW)+Math.Abs(before.CropH-after.CropH)>Eps))next=next with{Portrait=null};
        if(next.Graphic && next.Art!=null)next=next with{DisplayName=next.Kind=="Shape"?next.Art.Shape:CueName(next.Art.Text)};
        if(next.Box?.IsValid()==false){Status.Text="Check the size, crop area and opacity.";return;}
        var edited=clips.ToList();edited[Index]=next;
        if(!Valid(edited)){Status.Text="Check the timing and track for overlaps.";return;}
        Pause();Remember();clips[Index]=next;
        cursor=Math.Min(cursor,Duration);
        DrawLane();UpdateInspector();RefreshPreview(true);ProjectChanged();
        if(next.Kind is "Text" or "Caption" && next.Art is ArtSpec a){
            var b=next.Bounds(projectWidth,projectHeight);
            var probe=new TextBlock{Text=a.Text,FontFamily=Artwork.Family(a.FontFamily),
                FontSize=a.FontSize,FontWeight=a.Bold?FontWeights.Bold:FontWeights.Normal,
                LineHeight=a.FontSize*a.LineHeight,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,TextWrapping=TextWrapping.Wrap};
            probe.Measure(new Size(b.W,double.PositiveInfinity));
            Status.Text=probe.DesiredSize.Height>b.H+1?"Text exceeds its box. Increase the layer height or reduce the font size.":"Layer updated";
        }
    }
    void InsertGraphic(string kind,ArtSpec art,TransformSpec box){
        Pause();
        var at=Frame(cursor);
        var duration=Math.Min(5,MaxSeconds-at);
        if(duration<1d/30-Eps){Status.Text="Place the playhead before the four-hour limit";return;}
        var lane=Rows.FirstOrDefault(t=>t.Id>0 && !t.Locked && !t.Hidden &&
            clips.Any(c=>c.Track==t.Id && c.Kind==kind) &&
            !clips.Any(c=>c.Track==t.Id && c.At<at+5-Eps && c.Until>at+Eps));
        if(lane==null && tracks.Count>=20){Status.Text="No free layer. The project already has 20 tracks.";return;}
        Remember();
        int id=lane?.Id??NewTrack(false);
        if(lane==null)tracks[^1]=tracks[^1] with{Name=kind+" "+id};
        clips.Add(new Clip("",duration,false,0,duration){Kind=kind,Art=art,Box=box,Track=id,At=at,
            DisplayName=kind=="Shape"?art.Shape:art.Text});
        Select(clips.Count-1);
        ShowStyle(this,new RoutedEventArgs());
        Rail.ScrollToTop();
        ProjectChanged();
    }
}

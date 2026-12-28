using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
public sealed record MediaDecor(double Radius=0,double Border=0,string Color="#FFFFFF",double Shadow=0,double Depth=16){
    internal bool Valid=>Radius is >=0 and <=500 && Border is >=0 and <=100 && Shadow is >=0 and <=100 &&
        Depth is >=0 and <=100 && Color is {Length:7} && Color[0]=='#' && Color.Skip(1).All(Uri.IsHexDigit);
    internal int Margin(double scale)=>Shadow>0?(int)Math.Ceiling(scale*(Depth+36)):0;
    internal Geometry Shape(Clip c,double w,double h,double scale){
        if(FrameMask.Create(FrameMask.Name(c),w,h) is {} shape)return shape;
        Rect rect=new(0,0,w,h);
        if(c.Frame is {Backdrop:"None"} f)rect=new(f.X*w,f.Y*h,f.W*w,f.H*h);
        else if(c.Frame==null && c.Box?.Cover!=true && c.Poster is {} poster){
            double aspect=poster.PixelWidth*(c.Box?.CropW??1)/(poster.PixelHeight*(c.Box?.CropH??1));
            double width=Math.Min(w,h*aspect),height=width/aspect;
            rect=new((w-width)/2,(h-height)/2,width,height);
        }
        double radius=Math.Min(Radius*scale,Math.Min(rect.Width,rect.Height)/2);
        return new RectangleGeometry(rect,radius,radius);
    }
    internal DrawingImage ArtworkFor(Geometry geometry,double w,double h,double scale,double pad){
        var group=new DrawingGroup();
        using(var g=group.Open()){
            g.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w+pad*2,h+pad*2));
            g.PushTransform(new TranslateTransform(pad,pad));
            if(Shadow>0){
                var outside=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(-pad,-pad,w+2*pad,h+2*pad)),geometry);
                g.PushClip(outside);
                g.PushTransform(new TranslateTransform(0,Depth*scale));
                var ink=new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)Math.Round(Shadow*.16),0,0,0));
                for(int i=1;i<=16;i++)
                    g.DrawGeometry(ink,new Pen(ink,scale*i*3){LineJoin=PenLineJoin.Round},geometry);
                g.Pop();g.Pop();
            }
            if(Border>0){
                g.PushClip(geometry);
                g.DrawGeometry(null,new Pen(Artwork.BrushFor(Color),Border*2*scale){LineJoin=PenLineJoin.Round},geometry);
                g.Pop();
            }
            g.Pop();
        }
        group.Freeze();
        return new DrawingImage(group);
    }
    internal void Write(Clip c,string mask,string trim,int w,int h,double scale){
        int pad=Margin(scale);
        if(!Valid || (long)(w+2*pad)*(h+2*pad)>32_000_000)throw new InvalidDataException("Reduce the decorated layer size.");
        var shape=Shape(c,w,h,scale);
        void Save(string path,int width,int height,Action<DrawingContext> paint){
            var visual=new DrawingVisual();
            using(var g=visual.RenderOpen())paint(g);
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(path);png.Save(file);
        }
        Save(mask,w,h,g=>g.DrawGeometry(Brushes.White,null,shape));
        Save(trim,w+2*pad,h+2*pad,g=>g.DrawImage(ArtworkFor(shape,w,h,scale,pad),new Rect(0,0,w+2*pad,h+2*pad)));
    }
}

static partial class Composition
{
    sealed class TrimCanvas : Canvas {
        internal Size Last;
    }
    static Canvas Decorate(Clip c,FrameworkElement content)=>new TrimCanvas{
        Tag=c,Children={content,new Image{Stretch=Stretch.Fill,IsHitTestVisible=false}}
    };
    static void UpdateDecor(TrimCanvas shell,TransformSpec b){
        var c=(Clip)shell.Tag;
        var decor=c.Decor!;
        var content=(FrameworkElement)shell.Children[0];
        Position(content,b with{Rotation=0,Opacity=1,X=0,Y=0});
        var size=new Size(b.W,b.H);
        var shape=decor.Shape(c,b.W,b.H,1);
        content.Clip=shape;
        if(size==shell.Last)return;
        shell.Last=size;
        int margin=decor.Margin(1);
        var image=(Image)shell.Children[1];
        image.Width=b.W+2*margin;image.Height=b.H+2*margin;
        Canvas.SetLeft(image,-margin);Canvas.SetTop(image,-margin);
        image.Source=decor.ArtworkFor(shape,b.W,b.H,1,margin);
    }
}

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

static class FrameMask
{
    internal static readonly string[] Names=["Rectangle","Circle","Rounded rectangle",..Stickers.Items.Keys];
    internal static string Name(Clip clip)=>clip.CircleCrop?"Circle":Names.Contains(clip.FrameShape)?clip.FrameShape:"Rectangle";

    // Preview, hit-testing, crop editor and encoder share the same project geometry.
    internal static Geometry? Create(string name,double w,double h){
        double edge=Math.Min(w,h);
        if(name=="Circle")return new EllipseGeometry(new Point(w/2,h/2),edge/2,edge/2);
        if(name=="Rounded rectangle")return new RectangleGeometry(new Rect(0,0,w,h),edge*.14,edge*.14);
        if(!Stickers.Items.TryGetValue(name,out var item))return null;
        var path=Geometry.Parse(item.path).Clone();
        var b=path.Bounds;
        double scale=Math.Min(w/b.Width,h/b.Height);
        path.Transform=new MatrixTransform(scale,0,0,scale,(w-b.Width*scale)/2-b.X*scale,(h-b.Height*scale)/2-b.Y*scale);
        return path;
    }
    internal static bool Contains(Clip c,TransformSpec b,Vector centeredLocalPoint)=>
        Create(Name(c),b.W,b.H)?.FillContains(new Point(b.W/2,b.H/2)+centeredLocalPoint)??true;

    internal static void Write(string path,string name,int w,int h){
        if((long)w*h>32_000_000)throw new InvalidDataException("Reduce the frame size before exporting.");
        var visual=new DrawingVisual();
        using(var g=visual.RenderOpen())g.DrawGeometry(Brushes.White,null,Create(name,w,h));
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(path);
        encoder.Save(file);
    }

    internal static bool Check(){
        var c=new Clip("",2,false,0,2){FrameShape="Heart"};
        var box=new TransformSpec(0,0,300,200);
        return Contains(c,box,new Vector()) && !Contains(c,box,new Vector(-145,-95)) &&
            !Contains(c with{FrameShape="Rounded rectangle"},box,new Vector(-149,-99)) &&
            Names.Skip(1).All(n=>Create(n,100,100)?.Bounds is {Width:>0,Height:>0});
    }
}

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Luma;

public sealed record ArtSpec(string Text="",string FontFamily="Segoe UI",double FontSize=72,
    bool Bold=false,bool Italic=false,string Color="#FFFFFF",string Background="#00000000",
    string Align="Center",string Shape="Rectangle",string Stroke="#00000000",
    double StrokeWidth=0,double LineHeight=1.2,bool Underline=false,TextEffects? Effects=null,string Rich="",
    string BackgroundFit="Layer",double PadX=12,double PadY=6);

public static partial class Artwork
{

    internal static Brush BrushFor(string hex){
        if((hex?.Length==7 || hex?.Length==9) && hex[0]=='#' && hex.Skip(1).All(Uri.IsHexDigit))
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        return Brushes.Transparent;
    }
    internal static TextAlignment Alignment(string align)=>align switch {
        "Left"=>TextAlignment.Left,"Right"=>TextAlignment.Right,_=>TextAlignment.Center
    };

    // The same local, untransformed visual is used by the stage and the encoder.
    public static FrameworkElement Create(Clip c,TransformSpec box){
        var art=c.Art??new ArtSpec();
        var root=new Grid{Width=box.W,Height=box.H,ClipToBounds=true,IsHitTestVisible=false};
        if(c.Kind=="Shape"){
            Shape shape=art.Shape switch {
                "Circle" or "Ellipse"=>new Ellipse(),
                "Rounded rectangle"=>new Rectangle{RadiusX=Math.Min(box.W,box.H)*.14,RadiusY=Math.Min(box.W,box.H)*.14},
                "Line"=>new Line{X1=0,Y1=box.H/2,X2=box.W,Y2=box.H/2},
                _ when Stickers.Items.TryGetValue(art.Shape,out var sticker)=>Stickers.Draw(sticker.path),
                _=>new Rectangle()
            };
            shape.Fill=BrushFor(art.Color);
            shape.Stroke=BrushFor(art.Stroke);
            shape.StrokeThickness=Math.Clamp(art.StrokeWidth,0,512);
            if(shape is Line){
                shape.Stroke=shape.Fill;
                shape.StrokeThickness=Math.Max(1,shape.StrokeThickness);
            }
            root.Children.Add(shape);
        }else{
            PaintText(root,art,box);
        }
        return root;
    }
}

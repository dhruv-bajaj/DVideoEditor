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
    double StrokeWidth=0,double LineHeight=1.2,bool Underline=false);

public static class Artwork
{
    public static readonly string[] FontsAvailable=Fonts.SystemFontFamilies
        .Select(font=>font.Source).Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(s=>s,StringComparer.OrdinalIgnoreCase).ToArray();
    public static string Resolve(string family)=>
        FontsAvailable.Contains(family,StringComparer.OrdinalIgnoreCase)?family:"Segoe UI";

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
            double size=Math.Clamp(art.FontSize,1,1024);
            root.Background=BrushFor(art.Background);
            var text=new TextBlock{
                FontFamily=new FontFamily(Resolve(art.FontFamily)),
                FontSize=size,FontWeight=art.Bold?FontWeights.Bold:FontWeights.Normal,
                FontStyle=art.Italic?FontStyles.Italic:FontStyles.Normal,
                Text=art.Text,TextAlignment=Alignment(art.Align),
                LineHeight=size*Math.Clamp(art.LineHeight,.7,3),
                LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,
                Foreground=BrushFor(art.Color)
            };
            if(art.Underline)text.TextDecorations=TextDecorations.Underline;
            root.Children.Add(text);
        }
        return root;
    }
}

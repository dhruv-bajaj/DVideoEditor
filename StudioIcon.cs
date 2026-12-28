using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Luma;

// One vector vocabulary for the tool rail, transport and timeline. A shared
// 24-unit view box keeps stroke widths consistent at different Windows scales.
public sealed class StudioIcon : FrameworkElement
{
    static readonly Dictionary<string,Geometry> shapes=new();
    static StudioIcon(){
        TextElement.ForegroundProperty.AddOwner(typeof(StudioIcon),
            new FrameworkPropertyMetadata(Brushes.Black,FrameworkPropertyMetadataOptions.Inherits|FrameworkPropertyMetadataOptions.AffectsRender));
        void Draw(string name,string data){
            var geometry=Geometry.Parse(data);
            geometry.Freeze();
            shapes[name]=geometry;
        }
        Draw("Media","M3 8V6Q3 4 5 4H9L12 7H19Q21 7 21 9V18Q21 20 19 20H5Q3 20 3 18Z M10 11L15 14L10 17Z");
        Draw("Text","M4 8V4H20V8 M12 4V20 M8 20H16");
        Draw("Elements","M3 4H10V11H3Z M14 7.5A3.5 3.5 0 1 1 21 7.5A3.5 3.5 0 1 1 14 7.5 M3 20L6.5 14L10 20Z M17.5 14V21M14 17.5H21");
        Draw("Audio","M8 18V6L20 3V15 M8 10L20 7 M8 18A3 2.5 0 1 1 2 18A3 2.5 0 1 1 8 18 M20 15A3 2.5 0 1 1 14 15A3 2.5 0 1 1 20 15");
        Draw("Captions","M5 4H19Q22 4 22 7V17Q22 20 19 20H5Q2 20 2 17V7Q2 4 5 4Z M6 11H9 M12 11H18 M6 15H13 M16 15H18");
        Draw("Effects","M10 3C11 10 12 11 19 12C12 13 11 14 10 21C9 14 8 13 2 12C8 11 9 10 10 3Z M19 2V7M16.5 4.5H21.5 M19 17V21M17 19H21");
        Draw("Undo","M9 4L3 10L9 16 M3 10H14C18 10 21 12 21 16V19");
        Draw("Redo","M15 4L21 10L15 16 M21 10H10C6 10 3 12 3 16V19");
        Draw("Sun","M17 12A5 5 0 1 1 7 12A5 5 0 1 1 17 12 M12 1.5V4 M12 20V22.5 M1.5 12H4 M20 12H22.5 M4.5 4.5L6.3 6.3 M17.7 17.7L19.5 19.5 M4.5 19.5L6.3 17.7 M17.7 6.3L19.5 4.5");
        Draw("Moon","M20.8 14A9 9 0 1 1 10 3A8 8 0 0 0 20.8 14Z");
        Draw("Help","M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12 M9.3 9A2.8 2.7 0 1 1 13.4 11.5Q12 12 12 13.8 M12 17V17.15");
        Draw("Play","M6 4Q6 3 7 3.5L20 11.3Q21 12 20 12.7L7 20.5Q6 21 6 20Z");
        Draw("Pause","M6 4H10V20H6Z M14 4H18V20H14Z");
        Draw("Previous","M5 5V19 M19 5L9 12L19 19Z");
        Draw("Next","M19 5V19 M5 5L15 12L5 19Z");
        Draw("Fullscreen","M3 9V4H9 M15 4H21V9 M3 15V20H9 M15 20H21V15");
        Draw("Inspector","M5 4H19Q21 4 21 6V18Q21 20 19 20H5Q3 20 3 18V6Q3 4 5 4Z M14 4V20");
        Draw("PopOut","M14 3H21V10 M21 3L11 13 M10 5H5Q3 5 3 7V19Q3 21 5 21H17Q19 21 19 19V14");
        Draw("Close","M5 5L19 19 M5 19L19 5");
        Draw("Down","M5 9L12 16L19 9");
        Draw("Plus","M4 12H20 M12 4V20");
        Draw("Minus","M4 12H20");
        Draw("Export","M4 14V18Q4 20 6 20H18Q20 20 20 18V14 M12 3V15 M6.5 8.5L12 3L17.5 8.5");
        Draw("Split","M9 6.5A3.5 3.5 0 1 1 2 6.5A3.5 3.5 0 1 1 9 6.5 M9 17.5A3.5 3.5 0 1 1 2 17.5A3.5 3.5 0 1 1 9 17.5 M8.3 8.6L21 19 M8.3 15.4L21 5");
        Draw("Duplicate","M10 8H19Q21 8 21 10V19Q21 21 19 21H10Q8 21 8 19V10Q8 8 10 8Z M4 16Q3 16 3 14V5Q3 3 5 3H14Q16 3 16 4 M14.5 11.5V17.5M11.5 14.5H17.5");
        Draw("Trash","M3 6H21 M9 6V3H15V6 M5 6L6 19Q6 21 8 21H16Q18 21 18 19L19 6 M10 10V17 M14 10V17");
        Draw("Lock","M6 10H18Q20 10 20 12V19Q20 21 18 21H6Q4 21 4 19V12Q4 10 6 10Z M7 10V8A5 5 0 0 1 17 8V10 M12 14V17");
        Draw("Unlock","M6 10H18Q20 10 20 12V19Q20 21 18 21H6Q4 21 4 19V12Q4 10 6 10Z M7 10V8A5 5 0 0 1 17 7 M12 14V17");
        Draw("Visible","M1.5 12Q12 -2 22.5 12Q12 26 1.5 12Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12");
        Draw("Hidden","M3 3L21 21 M9 5Q16 3 22.5 12L19.5 15.5 M16 18Q8 22 1.5 12L5.5 7.5 M9 10A3 3 0 0 0 14 15");
        Draw("Volume","M3 9H7L12 5V19L7 15H3Z M16 8Q20 12 16 16 M19 5Q25 12 19 19");
        Draw("Muted","M3 9H7L12 5V19L7 15H3Z M16 9L22 15 M16 15L22 9");
        Draw("More","M4 12H4.25 M12 12H12.25 M20 12H20.25");
    }

    public static readonly DependencyProperty SymbolProperty=DependencyProperty.Register(
        nameof(Symbol),typeof(string),typeof(StudioIcon),new FrameworkPropertyMetadata("",FrameworkPropertyMetadataOptions.AffectsRender));
    public string Symbol {get=>(string)GetValue(SymbolProperty);set=>SetValue(SymbolProperty,value);}
    public StudioIcon(){Width=Height=18;IsHitTestVisible=false;VerticalAlignment=VerticalAlignment.Center;}
    protected override void OnRender(DrawingContext dc){
        if(Symbol==null || !shapes.TryGetValue(Symbol,out var shape))return;
        var ink=TextElement.GetForeground(this);
        var pen=new Pen(ink,Symbol=="More"?4:Symbol=="Down"?2.5:2){
            StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round
        };
        dc.PushTransform(new ScaleTransform(ActualWidth/24,ActualHeight/24));
        if(Symbol is "Play" or "Pause")dc.DrawGeometry(ink,null,shape);
        else dc.DrawGeometry(null,pen,shape);
        dc.Pop();
    }
}

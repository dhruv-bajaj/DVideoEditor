using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Luma;

// Distances scale with the base type size so a style survives aspect conversion.
public sealed record TextEffects(
    string Gradient="", double Angle=90, string Outline="#101725",double Width=0,
    string Shadow="#000000", double Distance=0,double Direction=315,double Blur=0,double ShadowOpacity=.75,
    string Glow="#FFFFFF",double Radius=0,double GlowOpacity=.9,
    double Depth=0,bool Hollow=false,double Corners=0,double Padding=0,
    double Reflection=0,double Tracking=0,double Curve=0);

internal record SpanStyle(int Start,int Length,string Color,string Family,double Scale,bool Bold,bool Italic,bool Underline);

public static partial class Artwork
{
    internal static SpanStyle[] ReadSpans(string rich){
        if(string.IsNullOrEmpty(rich))return [];
        try{return (JsonSerializer.Deserialize<SpanStyle[]>(rich)??[]).Where(r=>r!=null && r.Start>=0 &&
            r.Length>0 && r.Scale is >=.25 and <=4 && r.Family!=null && r.Color!=null).ToArray();}
        catch(JsonException){return [];}
    }

    sealed class LayoutText
    {
        internal readonly FormattedText Text;
        internal readonly Point Origin;
        readonly int length;
        internal readonly double Unit;
        internal readonly TextEffects Fx;
        internal readonly (int start,int end,Rect bounds,Vector shift)[] Pieces;
        internal LayoutText(ArtSpec art,TransformSpec box){
            double size=Math.Clamp(art.FontSize,1,1024);
            length=art.Text.Length;
            Unit=size/100;
            Fx=art.Effects??new();
            double margin=Math.Clamp(Fx.Padding,0,100)*Unit;
            var style=new Typeface(Family(art.FontFamily),art.Italic?FontStyles.Italic:FontStyles.Normal,
                art.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal);
            Text=new FormattedText(art.Text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,style,size,BrushFor(art.Color),1){
                TextAlignment=Alignment(art.Align),LineHeight=size*Math.Clamp(art.LineHeight,.7,3),
                MaxTextWidth=Math.Max(1,box.W-margin*2),Trimming=TextTrimming.None
            };
            if(art.Underline)Text.SetTextDecorations(TextDecorations.Underline);
            foreach(var r in ReadSpans(art.Rich)){
                if(r.Start>=art.Text.Length || r.Length>art.Text.Length-r.Start)continue;
                Text.SetFontFamily(Family(r.Family),r.Start,r.Length);
                Text.SetFontWeight(r.Bold?FontWeights.Bold:FontWeights.Normal,r.Start,r.Length);
                Text.SetFontStyle(r.Italic?FontStyles.Italic:FontStyles.Normal,r.Start,r.Length);
                Text.SetFontSize(size*r.Scale,r.Start,r.Length);
                Text.SetTextDecorations(r.Underline?TextDecorations.Underline:new TextDecorationCollection(),r.Start,r.Length);
                Text.SetForegroundBrush(BrushFor(r.Color),r.Start,r.Length);
            }
            Origin=new Point(margin,(box.H-Text.Height)/2);
            if(Fx.Gradient!="" && art.Text.Length>0){
                var angle=Fx.Angle*Math.PI/180;
                var mid=new Point(box.W/2,box.H/2);
                var delta=new Vector(Math.Cos(angle)*Text.Width*.5,Math.Sin(angle)*Text.Height*.4);
                var gradient=new LinearGradientBrush(((SolidColorBrush)BrushFor(art.Color)).Color,
                    ((SolidColorBrush)BrushFor(Fx.Gradient)).Color,mid-delta,mid+delta){MappingMode=BrushMappingMode.Absolute};
                Text.SetForegroundBrush(gradient);
                foreach(var r in ReadSpans(art.Rich))
                    if(r.Start<art.Text.Length && r.Length<=art.Text.Length-r.Start)Text.SetForegroundBrush(BrushFor(r.Color),r.Start,r.Length);
            }
            Pieces=[];
            if((Fx.Curve==0 && Fx.Tracking==0) || art.Text.Length>256 || art.Text.Length==0)return;
            var starts=StringInfo.ParseCombiningCharacters(art.Text);
            var glyphs=starts.Select((i,j)=>{
                int end=j+1==starts.Length?art.Text.Length:starts[j+1];
                Rect b=Text.BuildHighlightGeometry(Origin,i,end-i)?.Bounds??Rect.Empty;
                return (i,end,b);
            }).Where(x=>!x.b.IsEmpty && x.b.Width>0);
            Pieces=glyphs.GroupBy(g=>g.b.Top).SelectMany(group=>{
                var line=group.OrderBy(g=>g.b.X).ToArray();
                double n=line.Length-1;
                double anchor=art.Align=="Left"?0:art.Align=="Right"?n:n*.5;
                return line.Select((g,j)=>{
                    double k=n==0?0:j*2/n-1;
                    return (g.i,g.end,g.b,new Vector((j-anchor)*Unit*Fx.Tracking,(k*k-.5)*Unit*Fx.Curve));
                });
            }).ToArray();
        }
        internal Geometry Range(int start,int count){
            if(count<1 || start<0 || start>=length)return Geometry.Empty;
            if(Pieces.Length==0)return Text.BuildHighlightGeometry(Origin,start,Math.Min(count,length-start))??Geometry.Empty;
            var shapes=new GeometryGroup{FillRule=FillRule.Nonzero};
            foreach(var p in Pieces.Where(p=>p.start<start+count && p.end>start))
                shapes.Children.Add(new RectangleGeometry(new Rect(p.bounds.Location+p.shift,p.bounds.Size)));
            return shapes;
        }
    }

    public static Func<int,int,Geometry> Ranges(ArtSpec art,TransformSpec box)=>new LayoutText(art,box).Range;

    sealed class Lettering(LayoutText layout,Geometry? outline):FrameworkElement
    {
        protected override void OnRender(DrawingContext dc){
            var fx=layout.Fx;
            void Draw(){
                if(outline!=null){
                    var depth=layout.Unit*Math.Clamp(fx.Depth,0,100);
                    for(int i=(int)Math.Ceiling(depth);i>0;i--){
                        dc.PushTransform(new TranslateTransform(i*.65,i));
                        dc.DrawGeometry(BrushFor(fx.Shadow),null,outline);dc.Pop();
                    }
                    if(fx.Width>0 || fx.Hollow)
                        dc.DrawGeometry(null,new Pen(BrushFor(fx.Outline),layout.Unit*Math.Max(1,fx.Width)*(fx.Hollow?1:2)){LineJoin=PenLineJoin.Round},outline);
                }
                if(!fx.Hollow)dc.DrawText(layout.Text,layout.Origin);
            }
            if(layout.Pieces.Length==0){Draw();return;}
            foreach(var p in layout.Pieces){
                dc.PushTransform(new TranslateTransform(p.shift.X,p.shift.Y));
                dc.PushClip(new RectangleGeometry(p.bounds));
                Draw();dc.Pop();dc.Pop();
            }
        }
    }
    static void PaintText(Grid root,ArtSpec art,TransformSpec box){
        var layout=new LayoutText(art,box);
        var fx=layout.Fx;
        var unit=layout.Unit;
        var back=new Border{Background=BrushFor(art.Background)};
        root.Children.Add(back);
        double radius=Math.Max(0,fx.Corners*unit);
        if(art.BackgroundFit is "Fit text" or "Full width"){
            // Keep the layer's original dimensions for animation and hit testing.
            var bounds=layout.Pieces.Length==0 ? layout.Text.BuildGeometry(layout.Origin).Bounds
                : layout.Range(0,art.Text.Length).Bounds;
            if(bounds.IsEmpty)bounds=layout.Range(0,art.Text.Length).Bounds;
            if(bounds.IsEmpty){back.Background=Brushes.Transparent;bounds=new Rect(0,0,0,0);}
            bounds.Inflate(Math.Clamp(art.PadX,0,512),Math.Clamp(art.PadY,0,512));
            if(art.BackgroundFit=="Full width"){bounds.X=0;bounds.Width=box.W;}
            bounds.Intersect(new Rect(0,0,box.W,box.H));
            back.Clip=bounds.IsEmpty?Geometry.Empty:new RectangleGeometry(bounds,radius,radius);
        }else back.CornerRadius=new(radius);
        Geometry? outline=fx.Width>0 || fx.Hollow || fx.Depth>0?layout.Text.BuildGeometry(layout.Origin):null;
        FrameworkElement face=new Lettering(layout,outline);
        DropShadowEffect Effect(string color,double offset,double blur,double opacity)=>new(){
            ShadowDepth=unit*Math.Clamp(offset,0,100),BlurRadius=unit*Math.Clamp(blur,0,100),
            Color=((SolidColorBrush)BrushFor(color)).Color,Direction=fx.Direction,Opacity=Math.Clamp(opacity,0,1)
        };
        if(fx.Reflection>0){
            var mirror=new Lettering(layout,outline){Opacity=Math.Clamp(fx.Reflection,0,1),
                RenderTransform=new MatrixTransform(1,0,0,-.45,0,(layout.Origin.Y+layout.Text.Height)*1.45)};
            root.Children.Add(mirror);
        }
        if(fx.Radius>0)face.Effect=Effect(fx.Glow,0,fx.Radius,fx.GlowOpacity);
        if(fx.Distance>0 || fx.Blur>0)face=new Grid{Children={face},Effect=Effect(fx.Shadow,fx.Distance,fx.Blur,fx.ShadowOpacity)};
        root.Children.Add(face);
    }
}

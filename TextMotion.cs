using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Luma;

public sealed record TextAnimation(string Enter="None",string Exit="None",string Unit="Whole",string Loop="None",
    string Direction="Up",double Strength=1,double Period=2,string Timing="",string Highlight="#FFCB55",double Delay=0);

static class TextMotion
{
    internal static readonly string[] Effects=["None","Fade","Slide","Zoom","Bounce","Pop","Blur","Rise","Wipe","Rotate","Glitch","Neon flicker","Typewriter","Word reveal","Highlight"];
    internal static readonly string[] Units=["Whole","Word","Character","One word","Karaoke"];
    internal static readonly string[] Loops=["None","Float","Pulse","Bounce","Flicker","Glitch","Spin"];
    internal static readonly string[] Directions=["Up","Down","Left","Right"];
    internal static bool Active(Clip c)=>c.Kind is "Text" or "Caption" && c.Art!=null && c.Animation!=null;
    internal static bool Valid(TextAnimation a)=>Effects.Contains(a.Enter) && Effects.Contains(a.Exit) && Units.Contains(a.Unit) &&
        Loops.Contains(a.Loop) && Directions.Contains(a.Direction) && a.Strength is >=0 and <=2 && a.Period is >=.1 and <=60 &&
        a.Delay is >=0 and <=60 && a.Highlight is {Length:7} && a.Highlight[0]=='#' && a.Highlight.Skip(1).All(Uri.IsHexDigit) &&
        a.Timing!=null && Marks(a.Timing)!=null;
    internal static double[]? Marks(string value){
        var list=new List<double>();
        foreach(string item in value.Split([',',' ','\n','\r','\t',';'],StringSplitOptions.RemoveEmptyEntries)){
            if(!double.TryParse(item,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n) ||
                !double.IsFinite(n) || n<0 || (list.Count>0 && n<=list[^1]))return null;
            list.Add(n);
        }
        return list.ToArray();
    }
    static IEnumerable<(int start,int count)> Runs(string text,string unit){
        if(unit=="Whole"){yield return(0,text.Length);yield break;}
        if(unit=="Character"){
            var parts=StringInfo.GetTextElementEnumerator(text);
            while(parts.MoveNext()){
                string element=parts.GetTextElement();
                if(!string.IsNullOrWhiteSpace(element))yield return(parts.ElementIndex,element.Length);
            }
        }else foreach(Match m in Regex.Matches(text,@"\S+"))yield return(m.Index,m.Length);
    }
    internal static int UnitCount(string text,string unit)=>Runs(text,unit).Count();
    static string Effective(TextAnimation a)=>a.Unit is "Karaoke" or "One word"?a.Unit:
        a.Enter=="Typewriter" || a.Exit=="Typewriter"?"Character":
        a.Enter=="Word reveal" || a.Exit=="Word reveal" || a.Enter=="Highlight" || a.Exit=="Highlight"?"Word":a.Unit;
    sealed class Scene
    {
        public required Clip Clip;
        public required Size Size;
        public required Canvas Surface;
        public required double[] Times;
        public List<(Grid tile,Rectangle? ink)> Tiles=new();
    }
    // Keep the full paragraph shaped and wrapped once. Sampling that visual by cluster
    // preserves layout, mixed fonts, alignment and combining characters between frames.
    static Scene Build(Clip c,Size size){
        var a=c.Animation!;
        string unit=Effective(a);
        var art=c.Art!;
        var surface=new Canvas{Width=size.Width,Height=size.Height,ClipToBounds=true,IsHitTestVisible=false};
        var scene=new Scene{Clip=c,Size=size,Surface=surface,Times=Marks(a.Timing)??[]};
        var box=new TransformSpec(0,0,size.Width,size.Height);
        bool one=unit=="One word";
        var visual=Artwork.Create(c,box);
        // Keep the rounded background separate from the moving glyphs and ink mask.
        if(unit!="Whole" && visual is Grid root && root.Children.OfType<Border>().FirstOrDefault() is Border back){
            root.Children.Remove(back);
            back.Width=size.Width;back.Height=size.Height;
            surface.Children.Add(back);
        }
        visual.Measure(size);visual.Arrange(new Rect(size));visual.UpdateLayout();
        var ranges=unit=="Whole"?null:Artwork.Ranges(art,box);
        foreach(var (start,count) in Runs(art.Text,unit)){
            var r=ranges==null?new Rect(size):ranges(start,count)?.Bounds??Rect.Empty;
            if(r.IsEmpty || r.Width<.01 || r.Height<.01)continue;
            if(one)r.Inflate(2,2);
            var tile=new Grid{Width=r.Width,Height=r.Height,RenderTransformOrigin=new(.5,.5)};
            var brush=new VisualBrush(visual){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=r,Stretch=Stretch.Fill,AutoLayoutContent=false};
            tile.Background=brush;
            Rectangle? ink=null;
            if(unit=="Karaoke" || a.Enter=="Highlight" || a.Exit=="Highlight"){
                ink=new Rectangle{Fill=Artwork.BrushFor(a.Highlight),OpacityMask=brush};
                tile.Children.Add(ink);
            }
            Canvas.SetLeft(tile,one?(size.Width-r.Width)/2:r.X);
            Canvas.SetTop(tile,one?(size.Height-r.Height)/2:r.Y);
            scene.Tiles.Add((tile,ink));surface.Children.Add(tile);
        }
        return scene;
    }

    internal static void Apply(FrameworkElement view,Clip c,double time){
        if(!Active(c) || view is not Grid grid)return;
        var size=new Size(view.Width,view.Height);
        if(grid.Tag is not Scene scene || scene.Clip!=c || scene.Size!=size){
            scene=Build(c,size);
            grid.Tag=scene;grid.Children.Clear();grid.Children.Add(scene.Surface);
        }
        var a=c.Animation!;
        int n=scene.Tiles.Count;
        if(n==0)return;
        double t=Math.Clamp(time-c.At,0,c.Length);
        double intro=a.Enter=="None"?0:c.EnterSeconds,exit=a.Exit=="None"?0:c.ExitSeconds;
        double scale=Math.Min(1,c.Length/Math.Max(1e-8,intro+exit));
        intro*=scale;exit*=scale;
        bool timed=scene.Times.Length==n && scene.Times[^1]<c.Length;
        int index=timed?Array.FindLastIndex(scene.Times,x=>x<=t):
            Math.Min(n-1,(int)(t*n/c.Length));
        for(int i=0;i<n;i++){
            var (tile,ink)=scene.Tiles[i];
            if(a.Unit=="One word" && i!=index){tile.Visibility=Visibility.Hidden;continue;}
            tile.Visibility=Visibility.Visible;
            string fx=t<intro?a.Enter:t>c.Length-exit?a.Exit:"None";
            bool entering=t<intro;
            double len=entering?intro:exit;
            double span=entering?t:c.Length-t;
            int rank=entering?i:n-1-i;
            int parts=n;
            if(a.Unit=="One word"){
                double left=timed?scene.Times[i]:i*c.Length/n;
                double right=i==n-1?c.Length:timed?scene.Times[i+1]:(i+1)*c.Length/n;
                double q=Math.Min(1,(right-left)/Math.Max(1e-8,intro+exit));
                entering=t-left<intro*q;
                fx=entering?a.Enter:right-t<exit*q?a.Exit:"None";
                span=entering?t-left:right-t;len=q*(entering?intro:exit);rank=0;parts=1;
            }
            double delay=a.Delay>0?Math.Min(a.Delay,len/parts):len/(parts+1);
            double p=fx=="None"?1:Math.Clamp((span-rank*delay)/Math.Max(1e-8,len-(parts-1)*delay),0,1);
            if(c.Ease)p=p*p*(3-2*p);
            double phase=t*Math.Tau/a.Period;
            double beat=Math.Sin(phase);
            if(ink!=null)ink.Opacity=a.Unit=="Karaoke"?(i==index?1:0):(fx=="Highlight"?p:a.Enter=="Highlight"?1:0);
            double x=0,y=0,zoom=1,angle=0,alpha=1,k=a.Strength;
            if(fx is "Typewriter" or "Word reveal")alpha=span>=rank*(a.Delay>0?delay:len/parts)?1:0;
            else if(fx is not ("None" or "Highlight" or "Wipe"))alpha=p;
            if(fx=="Slide"){
                var d=(entering?1:-1)*(1-p)*k;
                x=scene.Size.Width*d*(a.Direction=="Left"?1:a.Direction=="Right"?-1:0);
                y=scene.Size.Height*d*(a.Direction=="Up"?1:a.Direction=="Down"?-1:0);
            }
            if(fx=="Rise")y=tile.Height*.8*k*(1-p);
            if(fx=="Bounce")y=-tile.Height*k*(1-p)*Math.Abs(Math.Cos(8*p));
            if(fx=="Pop")zoom=.1+.9*p+Math.Sin(Math.PI*p)*.66*k;
            if(fx=="Zoom")zoom=1-.35*k*(1-p);
            if(fx=="Rotate")angle=(1-p)*-45*k;
            if(fx=="Glitch" || a.Loop=="Glitch"){
                double g=Math.Sin(713*Math.Floor(t*24)+41*i);
                if(Math.Abs(g)>.6)x+=g*10*k*(fx=="Glitch"?1-p:1);
            }
            if(fx=="Neon flicker" || a.Loop=="Flicker")alpha*=Math.Sin(85*t+2*i)<-.5?.3:1;
            if(a.Loop=="Float")y+=tile.Height*.075*k*beat;
            if(a.Loop=="Pulse")zoom*=1+.08*k*beat;
            if(a.Loop=="Bounce")y-=tile.Height*.15*k*Math.Abs(beat);
            if(a.Loop=="Spin")angle+=phase*180/Math.PI;
            var matrix=Matrix.Identity;
            matrix.Scale(zoom,zoom);matrix.Rotate(angle);matrix.Translate(x,y);
            tile.RenderTransform=new MatrixTransform(matrix);tile.Opacity=alpha;
            tile.Effect=fx=="Blur"?new BlurEffect{Radius=(1-p)*15*k}:null;
            double w=tile.Width,h=tile.Height;
            tile.Clip=fx=="Wipe"?new RectangleGeometry(a.Direction switch{
                "Up"=>new Rect(0,h*(1-p),w,h*p),"Down"=>new Rect(0,0,w,h*p),
                "Left"=>new Rect(w*(1-p),0,w*p,h),_=>new Rect(0,0,w*p,h)}):null;
        }
    }
}

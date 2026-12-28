using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

static partial class Engine
{
    // Render vector artwork directly at output density. Keep its transform separate
    // so animation, rotation and opacity use the same pipeline as media clips.
    static void RasterizeLayer(Clip c,int pw,int ph,int width,int height,string path){
        var b=c.Bounds(pw,ph);
        var key=new GraphicKey(c.Kind,c.Art,b.W,b.H,pw,ph,width,height,Artwork.FontRevision);
        if(TryGraphic(key,out var cached)){File.WriteAllBytes(path,cached);return;}
        var size=new Size(b.W,b.H);
        var layer=Composition.Layout(c,b with{X=0,Y=0,Rotation=0,Opacity=1});
        layer.Measure(size);
        layer.Arrange(new Rect(size));
        layer.UpdateLayout();
        int w=Math.Max(2,(int)Math.Round(b.W*width/pw)),h=Math.Max(2,(int)Math.Round(b.H*height/ph));
        if((long)w*h>32_000_000)throw new InvalidDataException("Reduce the layer dimensions of "+c.Name);
        var bitmap=new RenderTargetBitmap(w,h,96*w/b.W,96*h/b.H,PixelFormats.Pbgra32);
        bitmap.Render(layer);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=new MemoryStream();
        png.Save(file);
        var data=file.ToArray();
        File.WriteAllBytes(path,data);
        RememberGraphic(key,data);
    }

    static (string motion,string shift,string lift) MotionFilters(Clip c,int index,int width,double offset,bool freeze,int fps){
        if(freeze || (c.Enter=="None" && c.Exit=="None"))return ("","","");
        double enter=c.Enter=="None"?0:c.EnterSeconds,exit=c.Exit=="None"?0:c.ExitSeconds;
        double factor=Math.Min(1,c.Length/(enter+exit));
        // Express the amount still displaced from the base transform. abs() gives
        // clamp(x,0,1) without commas in nested filter expressions.
        string Amount(bool incoming,string variable){
            string time=$"({variable}+{Seconds(offset)})";
            string elapsed=incoming?time:$"({Seconds(c.Length)}-{time})";
            var x=$"({elapsed}/{Seconds((incoming?enter:exit)*factor)})";
            var p=$"((1-abs({x})+abs({x}-1))/2)";
            return c.Ease?$"({p}*{p}*(3-2*{p}))":p;
        }
        string AmountFor(string effect,string variable,string sign="+"){
            string a=c.Enter==effect?Amount(true,variable):"0";
            string b=c.Exit==effect?Amount(false,variable):"0";
            return $"({a}{sign}{b})";
        }
        bool Has(string effect)=>c.Enter==effect || c.Exit==effect;
        string move=Has("Slide")?$"-{width}*{AmountFor("Slide","t","-")}":"";
        string lift="";
        if(Has("Shake"))move+=$"+{width}*0.04*{AmountFor("Shake","t")}*sin(26*{AmountFor("Shake","t")})";
        if(Has("Rise"))lift+=$"+{width}*2*{AmountFor("Rise","t")}";
        if(Has("Drop"))lift+=$"-{width}*2*{AmountFor("Drop","t")}";
        if(Has("Bounce")){
            var a=AmountFor("Bounce","t");
            lift+=$"-{width}*0.32*{a}*abs(cos(9*(1-{a})))";
        }
        bool soft=Has("Pop") || Has("Spin") || Has("Bounce") || Has("Flip");
        if(!soft && !Has("Fade") && !Has("Zoom") && !Has("Swing"))return ("",move,lift);
        // Extend still graphics and short source tails so each frame evaluates at the selected rate.
        string filter=$",tpad=stop_mode=clone:stop=-1,fps={fps}";
        if(Has("Fade") || soft){
            var name="colorchannelmixer@alpha"+index;
            string opacity="1-"+AmountFor("Fade","T");
            foreach(var effect in new[]{"Pop","Spin","Bounce","Flip"}){
                if(!Has(effect))continue;
                var a=AmountFor(effect,"T");
                opacity+=$"-((abs(4*{a}-3)+4*{a}-3)/2)";
            }
            filter+=$",sendcmd=c='0 [expr] {name} aa {opacity}',{name}=aa=1";
        }
        if(Has("Spin") || Has("Swing")){
            var swing=AmountFor("Swing","t");
            var angle=$"-2*PI*{AmountFor("Spin","t","-")}+55*PI/180*{swing}*sin(10*{swing})";
            filter+=$",rotate={angle}:ow=ceil(hypot(iw\\,ih)):oh=ow:c=black@0";
        }
        if(Has("Zoom") || Has("Pop") || Has("Flip")){
            string pop=AmountFor("Pop","t");
            var scale=$"(1-0.1*{AmountFor("Zoom","t")}-0.92*{pop}+0.58*sin(PI*{pop}))";
            filter+=$",scale=w='max(1,round(iw*{scale}*(1-0.98*{AmountFor("Flip","t")})))':h='max(1,round(ih*{scale}))':eval=frame,format=rgba";
        }
        return (filter,move,lift);
    }

    static async Task ValidateOutput(string path,int width,int height,long frames,CancellationToken token,int fps){
        using var doc=JsonDocument.Parse(await Execute("ffprobe",token,"-v","error","-count_packets","-show_entries",
            "format=duration:stream=codec_type,width,height,nb_read_packets,sample_rate,channels","-of","json",path));
        var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video=streams.Single(s=>s.GetProperty("codec_type").GetString()=="video");
        var audio=streams.Single(s=>s.GetProperty("codec_type").GetString()=="audio");
        if(video.GetProperty("width").GetInt32()!=width || video.GetProperty("height").GetInt32()!=height ||
            video.GetProperty("nb_read_packets").GetString()!=frames.ToString(CultureInfo.InvariantCulture) ||
            audio.GetProperty("sample_rate").GetString()!="48000" || audio.GetProperty("channels").GetInt32()!=2 ||
            !double.TryParse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString(),
                NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds) || Math.Abs(seconds-frames/(double)fps)>.04)
            throw new InvalidDataException("The rendered video failed its size, audio or duration check. The previous file is unchanged.");
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Luma;
static partial class Engine
{
    internal static async Task CheckRender106(string dir,Clip video,Action<bool,string> check){
        string Output(string name)=>Path.Combine(dir,name+".mp4");
        var backdrop=new Clip("",2,false,0,2){Kind="Background"};
        Clip Card(double at,string color)=>new("",.5,false,0,.5){
            At=at,Kind="Caption",Art=new ArtSpec(" ",Background:color),Track=1,Box=new(0,0,320,180)};
        var items=new[]{backdrop,Card(.5,"#FF0000"),Card(1,"#00FF00")};
        var range=new ExportOptions("CPU",24,.25,1.75);
        check(Plan(items,range,true).cuts.SequenceEqual(new long[]{6,42}),"batch caption boundaries within selected range");
        var many=Enumerable.Range(0,300).Select(i=>Card(i*.5,"#FFFFFF")).ToArray();
        check(Plan(many,new(),true).cuts.Length<30,"bounded batches for 300 subtitles");
        var path=Output("range106");
        await Render(items,path,320,180,"#000000","High",options:range);
        var rgb=Path.Combine(dir,"range106.rgb");
        await Execute("ffmpeg",default,"-y","-v","error","-i",path,"-vf","scale=1:1","-pix_fmt","rgb24","-f","rawvideo",rgb);
        var pixels=File.ReadAllBytes(rgb);
        check(pixels.Length==36*3 && Enumerable.Range(0,36).All(i=>
            Math.Abs(pixels[3*i]-(i>=6 && i<18?255:0))<30 &&
            Math.Abs(pixels[3*i+1]-(i>=18 && i<30?255:0))<30),"frame-accurate batched cues, gaps and custom range");
        int passes=0;
        var pair=new[]{video with{End=1},video with{At=1,Start=1}};
        await Render(pair,Output("parallel106"),320,180,options:new("CPU",50,.2,1.8),
            waitIfPaused:token=>{passes++;return Task.CompletedTask;});
        check(passes>=2,"50 fps ordered segments with pause checkpoints");
        foreach(var gpu in (await HardwareExport.AvailableAsync(default)).Where(n=>n!="CPU")){
            string actual="";
            await Render(pair,Output(gpu+"106"),640,360,options:new(gpu,60,.5,1.5,true),reportEncoder:s=>actual=s);
            check(actual==gpu,"60 fps hardware segment joins on "+gpu);
        }
        var animated=Card(0,"#112233") with{Art=new ArtSpec("Animated",FontSize:28),Animation=new TextAnimation(Enter:"Fade"),End=1.5,Duration=1.5};
        await Render([animated],Output("text106"),320,180,options:new("CPU",25,.2,1.4));
        check(File.Exists(Output("text106")),"25 fps animated title subrange");
    }
}

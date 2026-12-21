using System;
using System.Globalization;

namespace Luma;
static partial class Engine
{
    static string TransitionGraph(Clip c,string left,string right,int index,double duration,double offset){
        // Planar GBR keeps the color and geometry expressions independent of chroma subsampling.
        string p=c.TransitionEase?"((1-P)*(1-P)*(1+2*P))":"(1-P)";
        bool vertical=c.Direction is "Up" or "Down";
        bool reverse=c.Direction is "Down" or "Right";
        string v=vertical?"Y":"X",n=vertical?"H":"W";
        string coord=reverse?$"({n}-1-{v})":v;
        string sample(string source,string x,string y)=>
            $"if(eq(PLANE,0),{source}0({x},{y}),if(eq(PLANE,1),{source}1({x},{y}),{source}2({x},{y})))";
        string slide(string which,string shift){
            string pos=$"{v}"+(reverse?"-":"+")+$"({shift})*{n}";
            return sample(which,vertical?"X":pos,vertical?pos:"Y");
        }
        string zoom(string source,string scale)=>sample(source,$"W/2+(X-W/2)/({scale})",$"H/2+(Y-H/2)/({scale})");
        string front=$"gte({coord},{n}*(1-{p}))";
        string mix=$"A*(1-{p})+B*{p}";
        string intensity=Seconds(Math.Clamp(c.Intensity,0,1));
        var color=TransitionFx.ColorHex(c);
        int channel(int start)=>int.Parse(color.AsSpan(start,2),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        string rgb=$"if(eq(PLANE,0),{channel(3)},if(eq(PLANE,1),{channel(5)},{channel(1)}))";
        string flash=$"((1-abs(1-2*{p}))*{intensity})";
        string axis=c.Direction=="Vertical"?"Y/H":"X/W";
        string radius="((pow(X-W/2,2)+pow(Y-H/2,2))*4/(W*W+H*H))";
        var expr=c.Transition switch{
            "Fade" or "Fade to black" or "Fade to white"=>$"if(lt({p},0.5),A,B)*abs(1-2*{p})+{rgb}*(1-abs(1-2*{p}))",
            "Flash"=>$"({mix})*(1-{flash})+{rgb}*{flash}",
            "Circle"=>c.Direction=="In"?$"if(gte({radius},pow(1-{p},2)),B,A)":$"if(lte({radius},pow({p},2)),B,A)",
            "Split"=>$"if(lte(abs({axis}-0.5)*2,{p}),B,A)",
            "Wipe"=>$"if({front},B,A)",
            "Push" or "Slide"=>$"if({front},{slide("b",p+"-1")},{(c.Transition=="Push"?slide("a",p):"A")})",
            "Zoom"=>c.Direction=="Out"?$"A*(1-{p})+{zoom("b","2-"+p)}*{p}":$"{zoom("a","1+"+p)}*(1-{p})+B*{p}",
            _=>mix
        };
        string blur="";
        if(c.Transition=="Blur" && c.Intensity>0){
            // Blur only around the cut, keeping the first and final frames sharp.
            var weight=$"max(0,1-abs(1-2*(T-({Seconds(offset)}))/{Seconds(duration)}))";
            blur=$",split=2[clean{index}][soft{index}];[soft{index}]gblur=sigma={Seconds(c.Intensity*14)}[blur{index}];"+
                 $"[clean{index}][blur{index}]blend=all_expr='A*(1-{weight})+B*{weight}'";
        }
        return $"{left}format=gbrp[ga{index}];{right}format=gbrp[gb{index}];[ga{index}][gb{index}]"+
            $"xfade=transition=custom:duration={Seconds(duration)}:offset={Seconds(offset)}:expr='{expr}'{blur},format=yuv420p[fx{index}]";
    }
}

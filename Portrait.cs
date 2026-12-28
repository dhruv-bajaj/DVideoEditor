using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

// Source-time centers at three samples per second, stored compactly so cuts reuse the same path.
public sealed record PortraitPath(double Start,string Centers){
    internal const int Rate=3;
    internal int Count=>Centers.Length/8;
    internal bool Valid=>Start>=0 && double.IsFinite(Start) && Centers is {Length:>=8 and <=7208} &&
        Centers.Length%8==0 && Centers.All(Uri.IsHexDigit);
    double Axis(int index,int offset)=>ushort.Parse(Centers.AsSpan(8*index+offset,4),NumberStyles.HexNumber,CultureInfo.InvariantCulture)/65535d;
    internal TransformSpec At(TransformSpec b,double sourceTime){
        double p=Math.Clamp((sourceTime-Start)*Rate,0,Count-1);
        int i=(int)p;
        double X(int offset,double size){
            double v=Axis(i,offset);
            return Math.Clamp(v+(Axis(Math.Min(i+1,Count-1),offset)-v)*(p-i)-size/2,0,1-size);
        }
        return b with{CropX=X(0,b.CropW),CropY=X(4,b.CropH)};
    }

    // Balanced expressions keep filter depth logarithmic even for five minutes of samples.
    internal string Filter(TransformSpec b,double sourceTime,double speed){
        static string N(double n)=>n.ToString("0.########",CultureInfo.InvariantCulture);
        double start=(sourceTime-Start)*Rate;
        string coord=$"clip({N(start)}+t*{N(speed*Rate)},0,{Count-1})";
        string Expr(int lo,int hi,int offset){
            if(lo==hi){
                double a=Axis(lo,offset),delta=Axis(Math.Min(lo+1,Count-1),offset)-a;
                return delta==0?N(a):$"({N(a)}+({coord}-{lo})*{N(delta)})";
            }
            int mid=(lo+hi)/2;
            return $"if(lt({coord},{mid+1}),{Expr(lo,mid,offset)},{Expr(mid+1,hi,offset)})";
        }
        string Pos(int offset,double size)=>size>=1?"0":$"clip({Expr(0,Count-1,offset)}-{N(size/2)},0,{N(1-size)})";
        return $"crop=iw*{N(b.CropW)}:ih*{N(b.CropH)}:'iw*{Pos(0,b.CropW)}':'ih*{Pos(4,b.CropH)}',";
    }
}

public partial class Editor {
    const int SampleW=160,SampleH=90,SampleBytes=SampleW*SampleH*3;
    sealed record PortraitResult(PortraitPath Path,double Zoom,double Ratio,byte[] Pixels);
    static bool CanAnalyze(Clip c)=>c.Kind=="Video" && !c.Missing && c.End-c.Start<=300+Eps && c.Length<=300+Eps;
    static async Task<PortraitResult> AnalyzePortrait(Clip c,CancellationToken token){
        if(!CanAnalyze(c))throw new InvalidOperationException("Trim the clip to five minutes or less before analysis.");
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".rgb");
        try{
            await Engine.Execute("ffmpeg",token,"-nostdin","-v","error","-ss",Sec(c.Start),"-t",Sec(c.End-c.Start),"-i",c.FilePath,
                "-map","0:V:0","-vf","fps=3:round=up,scale=160:90:flags=area","-frames:v","900","-pix_fmt","bgr24","-f","rawvideo",file);
            var pixels=await File.ReadAllBytesAsync(file,token);
            if(pixels.Length<SampleBytes)throw new IOException("Video contained no readable frames.");
            double ratio=(double)c.Poster!.PixelWidth/c.Poster.PixelHeight;
            return await Task.Run(()=>TrackSubject(pixels,ratio,c.Start,token),token);
        }finally{try{File.Delete(file);}catch(IOException){}}
    }
    static PortraitResult TrackSubject(byte[] bytes,double ratio,double start,CancellationToken token){
        int n=bytes.Length/SampleBytes;
        var centers=new Point[n];
        var spreads=new double[n];
        // Favor local detail and moving subjects over static edges and letterboxing.
        for(int k=0;k<n;k++){
            token.ThrowIfCancellationRequested();
            double sx=0,sy=0,xx=0,yy=0,total=0;
            for(int y=3;y<SampleH-3;y++)
            for(int x=3;x<SampleW-3;x++){
                int p=SampleBytes*k+(y*SampleW+x)*3;
                int Difference(int d)=>Math.Abs(bytes[p]-bytes[p-d])+Math.Abs(bytes[p+1]-bytes[p+1-d])+Math.Abs(bytes[p+2]-bytes[p+2-d]);
                double edge=Math.Max(0,Difference(3)+Difference(SampleW*3)-44);
                double motion=k==0?0:Math.Max(0,Difference(SampleBytes)-65);
                double weight=Math.Min(800,edge)*(1+Math.Min(340,motion)/130)+Math.Min(340,motion)*.035;
                double u=(x+.5)/SampleW,v=(y+.5)/SampleH;
                weight*=1-.9*((u-.5)*(u-.5)+(v-.5)*(v-.5));
                sx+=u*weight;sy+=v*weight;xx+=u*u*weight;yy+=v*v*weight;total+=weight;
            }
            if(total<1){centers[k]=k==0?new(.5,.5):centers[k-1];spreads[k]=1;continue;}
            double cx=sx/total,cy=sy/total;
            centers[k]=new(cx,cy);
            spreads[k]=Math.Max(Math.Sqrt(Math.Abs(xx/total-cx*cx))*ratio*16/9,Math.Sqrt(Math.Abs(yy/total-cy*cy)));
        }
        var points=new System.Text.StringBuilder();
        static string Hex(double t)=>((int)Math.Round(Math.Clamp(t,0,1)*65535)).ToString("X4");
        for(int i=0;i<n;i++){
            var a=centers[Math.Max(0,i-1)];var b=centers[i];var d=centers[Math.Min(n-1,i+1)];
            if(i==n-1 || (b-a).Length>.3)a=b;
            if((d-b).Length>.3)d=b;
            points.Append(Hex((a.X+2*b.X+d.X)/4)).Append(Hex((a.Y+2*b.Y+d.Y)/4));
        }
        // Continue consistent motion through the final fraction of a sample interval.
        if(n>=3){
            var velocity=centers[^1]-centers[^2];
            var previous=centers[^2]-centers[^3];
            if(velocity.Length<.25 && (velocity-previous).Length<.07){
                var end=centers[^1]+velocity;
                points.Append(Hex(end.X)).Append(Hex(end.Y));
            }
        }
        Array.Sort(spreads);
        double zoom=Math.Clamp(1.38-spreads[(int)((n-1)*.8)]*1.55,1,1.32);
        return new(new(start,points.ToString()),zoom,ratio,bytes);
    }
    static TransformSpec PortraitBox(PortraitResult result,double zoom,double time){
        double fraction=(9d/16)/result.Ratio;
        return result.Path.At(new(0,0,1080,1920,Cover:true,CropW:Math.Min(1,fraction)/zoom,CropH:Math.Min(1,1/fraction)/zoom),time);
    }
    async Task CheckPortrait(string dir,Action<bool,string> check){
        var camera=await Engine.Probe(Path.Combine(dir,"camera.mp4"));
        check(CanAnalyze(camera with{End=300}) && !CanAnalyze(camera with{End=300.01}),"Smart 9:16 five-minute boundary");
        string input=Path.Combine(dir,"subject.mp4");
        await Engine.Execute("ffmpeg",default,"-nostdin","-y","-v","error","-f","lavfi","-i","color=black:s=640x360:r=30:d=2",
            "-f","lavfi","-i","color=white:s=50x90:r=30:d=2","-filter_complex","[0:v][1:v]overlay=x=80+210*t:y=120","-c:v","libx264",input);
        var clip=await Engine.Probe(input);
        var result=await AnalyzePortrait(clip,default);
        var box=PortraitBox(result,result.Zoom,0);
        var path=result.Path;
        check(path.Valid && box.IsValid() && box.CropX<.25 && path.At(box,1.8).CropX>.5,$"portrait framing follows a moving subject ({box.CropX:0.00} to {path.At(box,1.8).CropX:0.00})");
        var smart=clip with{Box=box,Portrait=path};
        ApplyProject([clip],[smart]);
        check(await CheckProjects(dir),"portrait path project round trip");
        await Engine.Render([smart],Path.Combine(dir,"portrait-track.mp4"),180,320,"#000000","High",default,1080,1920);
        string pixels=Path.Combine(dir,"portrait-check.gray");
        await Engine.Execute("ffmpeg",default,"-nostdin","-y","-v","error","-i",Path.Combine(dir,"portrait-track.mp4"),
            "-vf","scale=1:1","-pix_fmt","gray","-f","rawvideo",pixels);
        var samples=File.ReadAllBytes(pixels);
        check(samples.Length==60 && samples.All(x=>x>4),"moving subject visible through all exported portrait frames");
    }

    void PortraitClick(object sender,RoutedEventArgs e){
        if(!CanEdit() || Current is not {Kind:"Video",Poster:not null} c || c.PositionLocked || TrackBy(c.Track).Hidden){
            Status.Text="Select a visible, unlocked video first.";return;
        }
        if(!CanAnalyze(c)){Status.Text="Use a video clip up to 5 minutes. Trim a longer source first.";return;}
        Pause();
        var dialog=PanelDialog("Smart 9:16",out var body,540);
        var note=new TextBlock{Text="Analyzing motion and detail across the clip on this PC…",Style=(Style)FindResource("Note")};
        var progress=new ProgressBar{Height=5,IsIndeterminate=true,Margin=new(5)};
        var view=new Viewbox{Height=Math.Clamp(SystemParameters.WorkArea.Height-390,165,380)};
        var seek=new Slider{Minimum=0,Maximum=1,IsSnapToTickEnabled=true,TickFrequency=1,IsEnabled=false,ToolTip="Review the framing throughout the clip"};
        var zoom=new Slider{Minimum=1,Maximum=3,Value=1,IsEnabled=false,ToolTip="Adjust the automatic zoom"};
        var label=new TextBlock{Margin=new(4)};
        var buttons=new WrapPanel();
        foreach(var element in new FrameworkElement[]{note,progress,view,seek,label,zoom,buttons})body.Children.Add(element);
        using var cancel=new CancellationTokenSource();
        PortraitResult? result=null;
        bool copy=projectWidth*16!=projectHeight*9;
        var apply=AddAction(buttons,copy?"Save portrait copy…":"Apply to video",()=>dialog.DialogResult=true);
        apply.Style=(Style)FindResource("Primary");apply.IsEnabled=false;
        AddAction(buttons,"Cancel",dialog.Close).IsCancel=true;
        void Paint(){
            if(result==null)return;
            int i=(int)seek.Value;
            double t=i/(double)PortraitPath.Rate;
            var b=PortraitBox(result,zoom.Value,c.Start+t);
            var bmp=new WriteableBitmap(SampleW,SampleH,96,96,PixelFormats.Bgr24,null);
            bmp.WritePixels(new Int32Rect(0,0,SampleW,SampleH),result.Pixels,SampleW*3,i*SampleBytes);
            view.Child=new Image{Width=270,Height=480,Stretch=Stretch.Fill,Source=new CroppedBitmap(bmp,new Int32Rect(
                (int)(SampleW*b.CropX),(int)(SampleH*b.CropY),Math.Max(1,(int)(SampleW*b.CropW)),Math.Max(1,(int)(SampleH*b.CropH))))};
            label.Text=$"{Clock(t/c.Speed)}   ·   Zoom {zoom.Value:0.00}×";
        }
        seek.ValueChanged+=(_,_)=>Paint();zoom.ValueChanged+=(_,_)=>Paint();
        dialog.Closed+=(_,_)=>cancel.Cancel();
        dialog.Loaded+=async (_,_)=>{
            try{
                var analyzed=await AnalyzePortrait(c,cancel.Token);
                if(cancel.IsCancellationRequested)return;
                result=analyzed;
                seek.Maximum=result.Pixels.Length/SampleBytes-1;zoom.Value=result.Zoom;
                seek.IsEnabled=zoom.IsEnabled=apply.IsEnabled=true;
                note.Text="Scrub to check the automatic framing. Motion and detail guide the crop. Adjust zoom before applying.";
                Paint();
            }catch(OperationCanceledException){}catch(Exception ex){note.Text="Could not analyze video. "+ex.Message;}
            finally{progress.Visibility=Visibility.Collapsed;}
        };
        if(dialog.ShowDialog()!=true || result==null || !ReferenceEquals(Current,c))return;
        var box=PortraitBox(result,zoom.Value,c.Start) with{Opacity=c.Bounds(projectWidth,projectHeight).Opacity};
        var next=c with{Box=box,Frame=null,Portrait=result.Path,CircleCrop=false,FrameShape="Rectangle"};
        if(copy){
            var doc=Reframed(1080,1920);
            doc.Timeline[Index]=next;
            OpenCopy(doc);
        }else ModifyCurrent(next with{Box=box with{W=projectWidth,H=projectHeight}});
    }
}

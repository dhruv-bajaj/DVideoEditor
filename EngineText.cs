using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Luma;

static partial class Engine
{
    // One local raw video input per animated layer. Pipe backpressure bounds the
    // frame queue without creating an image sequence on disk.
    sealed class TextInput
    {
        readonly Clip clip;
        readonly TransformSpec box;
        readonly int width,height,fps;
        readonly long first,stop;
        readonly string name="DVideoEditorText-"+Guid.NewGuid().ToString("N");

        public TextInput(Clip c,int pw,int ph,int w,int h,long start,long end,int fps){
            this.fps=fps;
            clip=c;first=start;stop=end;
            box=c.Bounds(pw,ph) with{X=0,Y=0,Rotation=0,Opacity=1};
            width=Math.Max(2,(int)Math.Round(box.W*w/pw));
            height=Math.Max(2,(int)Math.Round(box.H*h/ph));
            if((long)width*height>32_000_000)
                throw new InvalidDataException("Reduce the layer dimensions of "+c.Name);
        }

        public void AddArguments(List<string> args){
            args.AddRange(["-thread_queue_size","2","-f","rawvideo","-pixel_format","bgra",
                "-video_size",$"{width}x{height}","-framerate",fps.ToString(),"-i",@"\\.\pipe\"+name]);
        }

        public async Task StreamFrames(CancellationToken token){
            using var pipe=new NamedPipeServerStream(name,PipeDirection.Out,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(token);
            var layer=Composition.Layout(clip,box);
            var size=new Size(box.W,box.H);
            var bitmap=new RenderTargetBitmap(width,height,96*width/box.W,96*height/box.H,PixelFormats.Pbgra32);
            var pixels=new byte[width*height*4];
            var motion=clip.Animation!;
            bool settled=false;
            for(long f=first;f<stop;f++){
                token.ThrowIfCancellationRequested();
                // The compositor applies the base transform and opacity once, after this local pass.
                double time=f/(double)fps,local=time-clip.At;
                bool resting=motion.Loop=="None" && motion.Unit is not ("One word" or "Karaoke") &&
                    local>=(motion.Enter=="None"?0:clip.EnterSeconds) &&
                    local<=clip.Length-(motion.Exit=="None"?0:clip.ExitSeconds);
                if(resting && settled){
                    await pipe.WriteAsync(pixels.AsMemory(),token);
                    continue;
                }
                settled=resting;
                TextMotion.Apply(layer,clip,time);
                layer.Measure(size);
                layer.Arrange(new Rect(size));
                layer.UpdateLayout();
                bitmap.Clear();
                bitmap.Render(layer);
                // WPF uses premultiplied pixels. FFmpeg's overlay expects straight alpha.
                new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0).CopyPixels(pixels,width*4,0);
                await pipe.WriteAsync(pixels.AsMemory(),token);
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }
    }

    static async Task RenderSegment(List<TextInput> inputs,CancellationToken token,string[] args,Action<long> progress){
        if(inputs.Count==0){
            await ExecuteCore("ffmpeg",token,args,progress);
            return;
        }
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        // Failure on either side must unblock all peers, including unopened pipes.
        async Task Guard(Task work){
            try{await work;}
            catch{stop.Cancel();throw;}
        }
        var tasks=inputs.Select(input=>Guard(input.StreamFrames(stop.Token))).ToList();
        var encoder=Guard(ExecuteCore("ffmpeg",stop.Token,args,progress));
        tasks.Insert(0,encoder);
        try{await Task.WhenAll(tasks);}
        catch when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
    }
}

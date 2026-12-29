using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

// One bounded producer per active source. FFmpeg normalizes media timestamps
// to the editing clock. No decode or pipe reads run on the WPF dispatcher.
internal sealed class GpuPreviewStream : IDisposable
{
    readonly string path,graphics;
    readonly int width,height;
    readonly bool hardware;
    readonly object gate=new();
    readonly Queue<(long frame,BitmapSource pixels)> frames=new();
    readonly SemaphoreSlim consumed=new(0,1);
    CancellationTokenSource? run;
    long wanted=-1,current=-1;
    bool single,finished,disposed,failed;
    BitmapSource? picture;
    string backend="Starting";
    internal GpuPreviewStream(string path,int width,int height,string graphics,bool hardware){
        this.path=path;this.width=width;this.height=height;
        this.graphics=graphics;this.hardware=hardware;
        if(width<1 || height<1 || (long)width*height>16_777_216)failed=true;
    }
    internal static int WpfTier=>RenderCapability.Tier>>16;
    internal static string AdapterSummary=>GpuPreviewDevice.Devices.Count==0?"No hardware adapter":
        string.Join(" · ",GpuPreviewDevice.Devices.Select(x=>x.Name));
    internal long CurrentFrame {get{lock(gate)return current;}}
    internal bool Failed {get{lock(gate)return failed;}}
    internal string Backend {get{lock(gate)return backend;}}
    internal bool IsHw=>Backend.Contains("D3D",StringComparison.Ordinal);
    internal void Pause(){
        lock(gate){
            var previous=run;
            run=null;
            if(finished || failed)previous?.Dispose();
            else previous?.Cancel();
            frames.Clear();finished=false;
        }
    }
    public void Dispose(){
        lock(gate){Pause();disposed=true;picture=null;}
    }

    internal BitmapSource? FrameAt(double sourceSeconds,double speed){
        if(!double.IsFinite(sourceSeconds) || sourceSeconds<0)return null;
        long index=(long)Math.Floor(sourceSeconds*30+.000001);
        lock(gate){
            if(disposed || failed)return null;
            bool paused=speed<=0;
            if(paused && picture!=null && index==current){if(!single)Pause();return picture;}
            if(run==null || single!=paused || index<wanted || index-wanted>(paused?0:30)){
                Pause();
                picture=null;current=-1;single=paused;wanted=index;
                var owner=run=new CancellationTokenSource();
                _=Task.Run(()=>Produce(owner,index,paused));
            }
            wanted=index;
            bool advanced=false;
            while(frames.TryPeek(out var head) && head.frame<=index){
                (current,picture)=frames.Dequeue();advanced=true;
            }
            if(advanced && consumed.CurrentCount==0)consumed.Release();
            // A paused seek must never expose the preceding cut. During playback
            // hold at most two frames when the reader is momentarily behind.
            if(current==index || !paused && index-current<=2)return picture;
            if(finished && frames.Count==0 && current<index-2)failed=true;
            return null;
        }
    }

    async Task Produce(CancellationTokenSource owner,long first,bool once){
        var token=owner.Token;
        try{
            if(once)await Task.Delay(20,token).ConfigureAwait(false);
            foreach(var choice in GpuPreviewDevice.Candidates(graphics,hardware)){
                token.ThrowIfCancellationRequested();
                try{
                    await Pump(choice,first,once,token).ConfigureAwait(false);
                    lock(gate){if(run==owner)finished=true;}
                    return;
                }catch(Exception ex) when(ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception){
                    if(token.IsCancellationRequested)return;
                    Debug.WriteLine("Preview "+choice.Description+": "+ex.Message);
                    lock(gate){if(run!=owner)return;first=wanted;frames.Clear();}
                }
            }
            lock(gate){if(run==owner){failed=true;backend="Unavailable";}}
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){
            Debug.WriteLine(ex);
            lock(gate){if(run==owner){failed=true;backend="Unavailable";}}
        }finally{
            // A completed run still holds its last still and is not restarted on every UI tick.
            lock(gate){if(run!=owner)owner.Dispose();}
        }
    }

    static Process Start(string file,double seconds,GpuPreviewDevice.Pipeline pipeline,string filter,string[] tail){
        var info=new ProcessStartInfo(Engine.Resolve("ffmpeg")){
            UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true
        };
        string[] args=["-nostdin","-v","error","-filter_threads","2","-threads","3",..pipeline.Input,
            "-ss",seconds.ToString("0.########",CultureInfo.InvariantCulture),"-i",file,"-map","0:V:0","-an","-sn",
            "-vf",filter,"-threads","1",..tail,"pipe:1"];
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException("Cannot start preview decoder.");
    }
    static void Kill(Process decoder){
        try{if(!decoder.HasExited)decoder.Kill();}
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
    }
    async Task Pump(GpuPreviewDevice.Pipeline pipeline,long first,bool once,CancellationToken token){
        string filter=(once?"":"fps=30:start_time=0:round=near,")+pipeline.Filter($"{width}:{height}")+",format=bgra";
        string[] tail=[..once?new[]{"-frames:v","1"}:Array.Empty<string>(),"-fps_mode","passthrough","-f","rawvideo","-pix_fmt","bgra"];
        using var decoder=Start(path,first/30d,pipeline,filter,tail);
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
        using var stop=lifetime.Token.Register(()=>Kill(decoder));
        var errors=decoder.StandardError.ReadToEndAsync();
        int bytes=checked(width*height*4);
        int ahead=Math.Clamp((24*1024*1024)/bytes,2,5);
        var raw=new byte[bytes];
        long next=first;
        try{
            while(true){
                token.ThrowIfCancellationRequested();
                bool full;
                lock(gate)full=frames.Count>=ahead;
                if(full){
                    await consumed.WaitAsync(token).ConfigureAwait(false);
                    continue;
                }
                lifetime.CancelAfter(next==first?4000:3000);
                int count=await decoder.StandardOutput.BaseStream.ReadAtLeastAsync(raw,bytes,false,lifetime.Token).ConfigureAwait(false);
                lifetime.CancelAfter(Timeout.Infinite);
                if(count!=bytes){
                    await decoder.WaitForExitAsync(token).ConfigureAwait(false);
                    if(next==first || decoder.ExitCode!=0 || count!=0)throw new IOException(await errors.ConfigureAwait(false));
                    return;
                }
                long n=next++;
                lock(gate){if(n<wanted-1)continue;}
                var frame=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,raw,width*4);
                frame.Freeze();
                lock(gate){
                    token.ThrowIfCancellationRequested();
                    backend=pipeline.Description;
                    frames.Enqueue((n,frame));
                }
                if(once)return;
            }
        }finally{Kill(decoder);}
    }

    internal static async Task<BitmapSource> Still(string path,double start,int maxEdge,string graphics,bool hardware,CancellationToken token){
        int edge=Math.Clamp(maxEdge,2,4096);
        string dims=$"'max(2,trunc(iw*min(1,{edge}/max(iw,ih))/2)*2)':'max(2,trunc(ih*min(1,{edge}/max(iw,ih))/2)*2)'";
        foreach(var pipeline in GpuPreviewDevice.Candidates(graphics,hardware)){
            token.ThrowIfCancellationRequested();
            try{
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(pipeline.Hardware?4000:8000);
                using var proc=Start(path,start,pipeline,pipeline.Filter(dims)+",format=bgra",
                    ["-frames:v","1","-c:v","bmp","-f","image2pipe"]);
                using var kill=timeout.Token.Register(()=>Kill(proc));
                var error=proc.StandardError.ReadToEndAsync();
                try{
                    using var memory=new MemoryStream();
                    await proc.StandardOutput.BaseStream.CopyToAsync(memory,timeout.Token).ConfigureAwait(false);
                    await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    if(proc.ExitCode!=0 || memory.Length==0)throw new IOException(await error.ConfigureAwait(false));
                    memory.Position=0;
                    var image=BitmapFrame.Create(memory,BitmapCreateOptions.IgnoreImageCache,BitmapCacheOption.OnLoad);
                    image.Freeze();
                    return image;
                }finally{Kill(proc);}
            }catch(Exception ex) when(pipeline.Hardware && (ex is IOException or OperationCanceledException or FileFormatException)){
                token.ThrowIfCancellationRequested();Debug.WriteLine(ex.Message);
            }
        }
        throw new IOException("No preview decoder available.");
    }
}

public partial class Editor
{
    Task<BitmapSource> DecodePreviewStill(string path,double start,int maxEdge,CancellationToken token)=>
        GpuPreviewStream.Still(path,start,maxEdge,Perf.Graphics,Perf.HardwareDecode,token);
}

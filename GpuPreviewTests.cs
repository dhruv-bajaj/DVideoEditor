using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Luma;
public partial class Editor
{
    async Task CheckGpu111(string dir,Action<bool,string> check){
        string file=Path.Combine(dir,"camera.mp4");
        async Task<BitmapSource> Read(GpuPreviewStream decoder,double at,double speed){
            var wait=Stopwatch.StartNew();
            while(!decoder.Failed && wait.Elapsed.TotalSeconds<12){
                var frame=decoder.FrameAt(at,speed);
                if(frame!=null && decoder.CurrentFrame==(long)Math.Floor(at*30+.000001))return frame;
                await Task.Delay(10);
            }
            throw new Exception($"Preview did not return a frame at {at} via {decoder.Backend}");
        }
        foreach(var choice in new[]{"CPU","Auto","NVIDIA","AMD","Intel"}){
            using var decoder=new GpuPreviewStream(file,320,180,choice,true);
            var frame=await Read(decoder,.1,1);
            check(frame.PixelWidth==320 && frame.PixelHeight==180 && frame.IsFrozen &&
                (choice!="CPU" || !decoder.IsHw),"preview "+choice+" → "+decoder.Backend);
            if(choice!="Auto" && choice!="CPU")continue;
            for(int i=4;i<11;i++)await Read(decoder,i/30d,1);
            check(decoder.CurrentFrame==10,"continuous preview "+decoder.Backend);
            decoder.Pause();
            check(decoder.FrameAt(1,0)==null,"no stale frame after seek");
            await Read(decoder,1,0);
            await Read(decoder,0,.5);
            check(decoder.CurrentFrame==0,"backward seek restarts stream");
        }
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var still=await GpuPreviewStream.Still(file,.2,320,"Auto",true,deadline.Token);
        check(still.PixelWidth==320 && still.PixelHeight==180 && still.IsFrozen,"aspect-preserving GPU or CPU still");
        using var off=new GpuPreviewStream(file,320,180,"NVIDIA",false);
        await Read(off,.2,1);
        check(!off.IsHw,"hardware decoding disabled");
    }
}

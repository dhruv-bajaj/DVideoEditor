using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;
public partial class Editor
{
    async Task CheckProxy111(string dir,Action<bool,string> check){
        var originalPrefs=Perf;
        var root=Path.Combine(dir,"proxy-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var source=Path.Combine(root,"Source video.mp4");
        File.Copy(Path.Combine(dir,"camera.mp4"),source);
        var clip=await Engine.Probe(source);
        try{
            Perf=Perf with{CacheRoot=root,AutoProxy=true,UseProxies=true,ProxyHeight=360,ProxyThreshold=1080};
            var settings=ProxySettings;
            check(await ProxyMedia.Prepare(source,settings,false,true,false,default)==null,"small source skips automatic proxy");
            check(await ProxyMedia.Prepare(source,settings,false,false,false,default)==null,"auto disabled does not generate");
            using var cancel=new CancellationTokenSource();
            cancel.Cancel();
            try{await ProxyMedia.Prepare(source,settings,true,false,false,cancel.Token);check(false,"proxy cancellation");}
            catch(OperationCanceledException){check(true,"proxy cancellation");}
            var original=ProxyMedia.Stamp.Read(source);
            var result=await ProxyMedia.Prepare(source,settings,true,false,false,default);
            check(result!=null && result.Valid() && original==ProxyMedia.Stamp.Read(source),"manual proxy preserves the source");
            var info=await ProxyMedia.ReadInfo(result!.FileName,default);
            check(info.Audio && info.Width==640 && info.Height==360 && Math.Abs(info.Duration-2)<.15,"seekable 360p proxy retains sound and length");
            var reused=await ProxyMedia.Prepare(source,settings,false,false,false,default);
            check(reused==result,"reopen reuses complete proxy");
            readyProxies[source]=result;
            check(PreviewSource(clip)==result.FileName && PreviewSource(clip with{Kind="Audio"})==source &&
                  clip.FilePath==source,"video-only proxy routing retains original media reference");
            Perf=Perf with{UseProxies=false};
            check(PreviewSource(clip)==source,"original preview toggle");
            Perf=Perf with{UseProxies=true};
            check(RejectProxy(clip,result.FileName) && PreviewSource(clip)==source,"failed decoder falls back to source");
            readyProxies[source]=result;
            File.SetLastWriteTimeUtc(source,File.GetLastWriteTimeUtc(source).AddMinutes(-1));
            check(PreviewSource(clip)==source && !result.Valid(),"source replacement invalidates proxy");
            var unrelated=Path.Combine(settings.Folder,"keep.mp4");
            await File.WriteAllTextAsync(unrelated,"unrelated");
            ProxyMedia.Clear(settings.Folder,[source]);
            check(!File.Exists(result.FileName) && File.Exists(source) && File.Exists(unrelated),"proxy cleanup never deletes source or unrelated files");
            var portrait=Path.Combine(root,"Portrait.mp4");
            await Engine.Execute("ffmpeg",default,"-nostdin","-v","error","-f","lavfi","-i","color=green:s=900x1600:r=24:d=0.5",
                "-threads","2","-c:v","libx264",portrait);
            var reduced=await ProxyMedia.Prepare(portrait,settings with{Threshold=720},false,true,false,default);
            var size=await ProxyMedia.ReadInfo(reduced!.FileName,default);
            check(size is {Width:360,Height:640,Audio:false},"auto proxy respects portrait aspect and threshold");
            try{
                await ProxyMedia.Prepare(portrait,settings with{Limit=10},true,false,true,default);
                check(false,"proxy storage cap");
            }catch(IOException){check(reduced.Valid(),"quota refusal retains prior proxy");}
            ProxyMedia.Clear(settings.Folder,[portrait]);
            check(!Directory.EnumerateFiles(settings.Folder,"*.part.mp4").Any(),"no partial proxy after generation");
        }finally{readyProxies.Remove(source);Perf=originalPrefs;}
    }
}

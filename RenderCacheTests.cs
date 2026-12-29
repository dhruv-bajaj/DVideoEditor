using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;
public partial class Editor
{
    async Task CheckRenderCache111(string dir,Action<bool,string> check){
        var root=Path.Combine(dir,"composites-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var original=Path.Combine(root,"source.mp4");
        File.Copy(Path.Combine(dir,"camera.mp4"),original);
        var clip=await Engine.Probe(original);
        var before=RenderStamp.Read(original);
        var current=clip with{Audio=false,End=2,Transition="Dissolve",TransitionSeconds=.25};
        var incoming=current with{At=2,Transition="None"};
        var title=new Clip("",1,false,0,1){Track=1,At=.5,Kind="Text",Art=new("Example")};
        var scene=new RenderScene(Path.Combine(root,"Renders"),640,360,"#202020",0,4,
            [current,title,incoming],new(StringComparer.OrdinalIgnoreCase){original},1024*1024*1024L);
        Dictionary<int,RenderPart> Map(params Clip[] items)=>IndexSections(scene with{Layers=items},default);
        var index=IndexSections(scene,default);
        check(index.Count==2 && index[0].Complex && !index[1].Complex &&
              index[0].Inputs.Contains(incoming),"cache tracks transition across a section boundary");
        var changed=Map(current,title with{Art=new("Changed")},incoming);
        check(index[0].Path!=changed[0].Path && index[1].Path==changed[1].Path,
            "caption edit invalidates only affected render sections");
        check(Map(current,title,incoming with{Start=.125})[0].Path!=index[0].Path,
            "changed incoming frame invalidates outgoing dissolve");
        check(Map(current with{Volume=.5,LabelColor="#FF0000"},title,incoming)[0].Path==index[0].Path,
            "metadata and live mix changes reuse visual cache");
        check(CacheResolution(1080,1920)==(720,1280) && CacheResolution(1920,1080)==(1280,720),
            "bounded composition preview sizes");
        using(var stop=new CancellationTokenSource()){
            stop.Cancel();
            try{await WriteSection(scene,index[0],stop.Token);check(false,"render cache cancellation");}
            catch(OperationCanceledException){check(!File.Exists(index[0].Path),"cancelled render does not publish a partial section");}
        }
        await WriteSection(scene,index[0],default);
        var reopened=IndexSections(scene,default);
        var rendered=await Engine.Probe(reopened[0].Path);
        check(reopened[0].Ready && !reopened[1].Ready && rendered.Kind=="Video" && Math.Abs(rendered.Duration-2)<.06 &&
              before==RenderStamp.Read(original),"durable two-second composite leaves original media unchanged");
        var previous=renderParts;
        try{
            renderParts=reopened;
            check(CachedSection(1.99,out double start)==reopened[0].Path && start==0 &&
                  CachedSection(2,out double next)==null && next==2 && RenderCacheState(.5)==3,
                "render section lookup switches at the exact cut");
            renderParts[1].Manual=true;
            check(RenderCacheState(2.5)==1,"manual render includes a simple shot");
        }finally{renderParts=previous;}
        File.SetLastWriteTimeUtc(original,before.Modified>TimeSpan.TicksPerMinute?
            new DateTime(before.Modified-TimeSpan.TicksPerMinute,DateTimeKind.Utc):DateTime.UtcNow);
        check(!index[0].Current() && IndexSections(scene,default)[0].Path!=index[0].Path,
            "media replacement invalidates rendered sections");
        var keep=Path.Combine(scene.Folder,"keep.mp4");
        await File.WriteAllTextAsync(keep,"other file");
        scene.Protected.Add(index[0].Path);
        check(!TrimRenders(scene,0).Any() && File.Exists(index[0].Path),"render cleanup protects imported cache files");
        scene.Protected.Remove(index[0].Path);
        check(TrimRenders(scene,1).Contains(index[0].Path) && File.Exists(keep) && File.Exists(original),"render budget removes only generated files");
    }
}

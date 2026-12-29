using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Luma;

public partial class Editor
{
    sealed record ProxyRequest(string Source,bool Manual,bool Rebuild);
    readonly Dictionary<string,ProxyMedia.Entry> readyProxies=new(StringComparer.OrdinalIgnoreCase);
    readonly List<ProxyRequest> pendingProxies=[];
    ProxyRequest? activeProxy;
    CancellationTokenSource? proxyStop;
    ProxyMedia.Options ProxySettings=>new(Perf.CacheRoot,Perf.ProxyHeight,Perf.ProxyThreshold,(long)Perf.ProxyGB*1024*1024*1024);
    string proxyResult="";
    string ProxyStatus=>activeProxy is {} job?
        $"Preparing {Path.GetFileName(job.Source)} · {pendingProxies.Count} waiting":
        $"{readyProxies.Count} ready"+(proxyResult.Length==0?"":" · "+proxyResult);
    static bool CanProxy(Clip c)=>c.Kind=="Video" && !c.Missing && c.FilePath.Length>0;
    string PreviewSource(Clip c){
        if(!CanProxy(c) || !Perf.UseProxies || !readyProxies.TryGetValue(c.FilePath,out var entry))return c.FilePath;
        if(entry.Valid())return entry.FileName;
        readyProxies.Remove(c.FilePath);
        return c.FilePath;
    }
    bool RejectProxy(Clip c,string attemptedPath){
        if(c.FilePath.Equals(attemptedPath,StringComparison.OrdinalIgnoreCase))return false;
        if(readyProxies.TryGetValue(c.FilePath,out var entry) &&
            entry.FileName.Equals(attemptedPath,StringComparison.OrdinalIgnoreCase))readyProxies.Remove(c.FilePath);
        proxyResult="Unreadable proxy · using original";
        return true;
    }
    void QueueAutoProxies(){
        if(testing || !Perf.UseProxies)return;
        QueueProxyFiles(assets,false);
    }
    bool ProxyQueued(string path)=>proxyStop?.IsCancellationRequested!=true && activeProxy?.Source.Equals(path,StringComparison.OrdinalIgnoreCase)==true ||
        pendingProxies.Any(p=>p.Source.Equals(path,StringComparison.OrdinalIgnoreCase));
    void QueueProxyFiles(IEnumerable<Clip> items,bool manual){
        foreach(string path in items.Where(CanProxy).Select(c=>c.FilePath).Distinct(StringComparer.OrdinalIgnoreCase)){
            bool known=readyProxies.TryGetValue(path,out var entry) && entry.Valid();
            if(ProxyQueued(path) || (known && !manual))continue;
            var job=new ProxyRequest(path,manual,manual && known);
            if(manual)pendingProxies.Insert(0,job);else pendingProxies.Add(job);
        }
        if(activeProxy==null && pendingProxies.Count>0)RunProxyQueue();
        if(manual)Status.Text=ProxyStatus;
    }
    async void RunProxyQueue(){
        while(pendingProxies.Count>0){
            var job=activeProxy=pendingProxies[0];
            pendingProxies.RemoveAt(0);
            using var stop=proxyStop=new CancellationTokenSource();
            var settings=ProxySettings;
            bool auto=Perf.AutoProxy;
            try{
                var protectedFiles=assets.Select(a=>a.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var result=await Task.Run(()=>ProxyMedia.Prepare(job.Source,settings,job.Manual,auto,job.Rebuild,stop.Token,protectedFiles),stop.Token);
                if(result==null || stop.IsCancellationRequested || settings!=ProxySettings || !result.Valid() ||
                    !assets.Any(a=>a.FilePath.Equals(job.Source,StringComparison.OrdinalIgnoreCase)))continue;
                readyProxies[job.Source]=result;
                proxyResult="";
                if(job.Manual)Status.Text=$"Proxy ready · {Path.GetFileName(job.Source)}"+
                    (Perf.UseProxies?"":" · Enable proxies in Performance to use it");
                if(Perf.UseProxies)ProxyReady(job.Source);
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!stop.IsCancellationRequested){
                    proxyResult=ex.Message.Split('\n')[0];
                    if(proxyResult.Length>140)proxyResult=proxyResult[..140]+"…";
                    if(job.Manual)Status.Text="Using original · "+proxyResult;
                }
            }finally{activeProxy=null;proxyStop=null;}
        }
    }
    void CancelProxies(IEnumerable<Clip> items){
        var sources=items.Select(c=>c.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!sources.Any(ProxyQueued))return;
        pendingProxies.RemoveAll(job=>sources.Contains(job.Source));
        if(activeProxy!=null && sources.Contains(activeProxy.Source))proxyStop?.Cancel();
        Status.Text="Proxy generation cancelled";
    }
    void StopProxies(){
        pendingProxies.Clear();
        proxyStop?.Cancel();
        readyProxies.Clear();
        proxyResult="";
    }
    void DeleteProxies(){
        StopProxies();
        try{
            int retained=ProxyMedia.Clear(ProxySettings.Folder,assets.Concat(clips).Select(a=>a.FilePath).Distinct().ToArray());
            proxyResult=retained==0?"Proxies deleted":$"{retained} protected or in use";
        }catch(Exception ex){proxyResult="Could not clear proxies · "+ex.Message.Split('\n')[0];}
        Status.Text=proxyResult;
    }
    void ProxyMenu(ContextMenu menu,IEnumerable<Clip> source){
        var clipsToProcess=source.Where(CanProxy).ToArray();
        if(clipsToProcess.Length==0)return;
        bool requested=clipsToProcess.Any(c=>ProxyQueued(c.FilePath));
        bool ready=clipsToProcess.All(c=>readyProxies.TryGetValue(c.FilePath,out var entry) && entry.Valid());
        var item=new MenuItem{Header=requested?"Cancel proxy generation":ready?"Rebuild proxy":"Create proxy",
            ToolTip=requested?ProxyStatus:$"{Perf.ProxyHeight}p editing copy · Export always uses the original"};
        item.Click+=(_,_)=>{
            if(requested)CancelProxies(clipsToProcess);
            else QueueProxyFiles(clipsToProcess,true);
        };
        menu.Items.Add(item);
    }
}

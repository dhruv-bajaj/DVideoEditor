using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luma;
public partial class Editor
{
    record MediaStamp(string Path,long Bytes,DateTime Changed);
    record ExportJob(Guid Id,SavedProject Doc,int Width,int Height,string Quality,string Path){
        public MediaStamp[]? Sources {get;set;}
        public DateTime Started {get;init;}=DateTime.Now;
        public DateTime Updated {get;set;}=DateTime.Now;
        public string State {get;set;}="Queued";
        public string Error {get;set;}="";
        public double Progress {get;set;}
        public bool Active=>State is "Queued" or "Validating" or "Rendering" or "Packaging";
    }
    readonly List<ExportJob> jobs=new();
    static string JobPath=>Path.Combine(DataDir,"exports.json");
    void SaveJobs(){
        if(testing)return;
        try{AtomicWrite(JobPath,jobs);}
        catch(Exception ex){Status.Text="Cannot save export history. "+ex.Message;}
    }
    void InitExportJobs(){
        if(!File.Exists(JobPath))return;
        try{
            var saved=JsonSerializer.Deserialize<List<ExportJob>>(File.ReadAllText(JobPath))??[];
            jobs.AddRange(saved.Where(j=>j?.Doc?.Timeline!=null && j.Doc.Media!=null && j.Path!=null)
                .DistinctBy(j=>j.Id).Take(20));
            if(jobs.Any(j=>j.Active)){
                foreach(var j in jobs.Where(j=>j.Active))j.State="Interrupted";
                SaveJobs();
                Status.Text="An export was interrupted. Open Export → History to retry.";
            }
        }catch(Exception){Status.Text="Export history could not be loaded.";}
    }
    void RetryExport(ExportJob old)=>ChooseOutput(new ExportJob(Guid.NewGuid(),old.Doc,old.Width,old.Height,old.Quality,old.Path){Sources=old.Sources});
    void ShowExportHistory(){
        var dialog=PanelDialog("Export history",out var body,580);
        var list=new ListBox{Height=280,Margin=new(0,0,0,12)};
        body.Children.Add(list);
        foreach(var j in jobs)list.Items.Add($"{j.Started:g}   {j.State}   {j.Doc.Name}   r{j.Doc.Revision}   {j.Width} × {j.Height}");
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap,Text=jobs.Count==0?"No exports yet.":"",MaxHeight=90};
        body.Children.Add(info);
        var row=new WrapPanel();body.Children.Add(row);
        var retry=AddAction(row,"Retry snapshot…",()=>{
            var job=jobs[list.SelectedIndex];dialog.Close();RetryExport(job);
        });
        retry.IsEnabled=false;
        var folder=AddAction(row,"Show in folder",()=>OpenResult(jobs[list.SelectedIndex],true));
        folder.IsEnabled=false;
        AddAction(row,"Close",()=>dialog.Close()).IsCancel=true;
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedIndex<0)return;
            var j=jobs[list.SelectedIndex];
            info.Text=$"{j.Path}\n{j.Quality}   {j.Error}";
            retry.IsEnabled=true;folder.IsEnabled=j.State=="Complete" && File.Exists(j.Path);
        };
        if(jobs.Count>0)list.SelectedIndex=0;
        dialog.ShowDialog();
    }
    void OpenResult(ExportJob job,bool folder){
        try{
            if(!File.Exists(job.Path))throw new IOException("The exported file is no longer available.");
            var start=folder?new ProcessStartInfo("explorer.exe",$"/select,\"{job.Path}\""):new ProcessStartInfo(job.Path);
            start.UseShellExecute=true;Process.Start(start);
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Export video");}
    }
    static MediaStamp[] Stamp(SavedProject doc)=>doc.Timeline.Where(c=>c.SourceFile)
        .Select(c=>c.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Select(path=>{
            var file=new FileInfo(path);
            if(!file.Exists)throw new IOException("Missing source file. "+path);
            return new MediaStamp(path,file.Length,file.LastWriteTimeUtc);
        }).ToArray();

    static void ValidateOutput(ExportJob job){
        var doc=job.Doc;
        var check=InspectExport(doc);
        if(check.error!="")throw new InvalidDataException(check.error);
        if(!Enumerable.Range(0,3).Any(i=>ExportSize(doc.Width,doc.Height,i)==(job.Width,job.Height)))
            throw new InvalidDataException("Invalid resolution for this snapshot.");
        var dir=Path.GetDirectoryName(job.Path)!;
        if(doc.Media.Concat(doc.Timeline).Any(c=>c.SourceFile &&
            string.Equals(Path.GetFullPath(c.FilePath),Path.GetFullPath(job.Path),StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Choose a different file to protect your source media.");
        using(var test=new FileStream(Path.Combine(dir,Guid.NewGuid()+".tmp"),FileMode.CreateNew,FileAccess.Write,
            FileShare.None,4096,FileOptions.DeleteOnClose)){}
        long bytes=EstimatedBytes(doc,job.Width,job.Height,job.Quality);
        long work=bytes+(long)(doc.Timeline.Max(c=>c.Until)*192000);
        string output=Path.GetPathRoot(dir)!,temp=Path.GetPathRoot(Path.GetTempPath())!;
        void Check(string root,long needed){
            if(root.StartsWith(@"\\"))return;
            if(new DriveInfo(root).AvailableFreeSpace<needed)
                throw new IOException($"Allow about {Math.Ceiling(needed/1e6)} MB free on {root} for this export.");
        }
        if(string.Equals(output,temp,StringComparison.OrdinalIgnoreCase))Check(output,bytes+work);
        else{Check(output,bytes);Check(temp,work);}
    }
    static Clip[] ExportClips(SavedProject doc){
        var tracks=doc.Tracks!.ToDictionary(t=>t.Id);
        bool solo=tracks.Values.Any(t=>t.Solo);
        return doc.Timeline.Select(c=>{
            var t=tracks[c.Track];
            return c with{Hidden=t.Hidden || c.LayerHidden,TrackMuted=t.Muted || (solo && !t.Solo)};
        }).ToArray();
    }
    async Task<bool> CheckExportJobs(string folder){
        if(!testing || exporting!=null)throw new InvalidOperationException();
        var clip=await Engine.Probe(Path.Combine(folder,"clip.mp4"));
        var doc=new SavedProject("test",1,"Export test","#101820",1920,1080,
            [clip],[clip],Tracks:[new(0,"Main video")]);
        var file=Path.Combine(folder,"job.mp4");
        await File.WriteAllTextAsync(file,"previous export");
        var first=new ExportJob(Guid.NewGuid(),doc,1280,720,"Medium",file);
        async Task Finish(){
            var monitor=exportMonitor;
            while(exporting!=null)await Task.Delay(50);
            monitor?.Close();
        }
        RunExport(first);
        exporting?.Cancel();
        await Finish();
        if(first.State!="Canceled" || File.ReadAllText(file)!="previous export")return false;
        first.State="Interrupted";
        var recovered=JsonSerializer.Deserialize<ExportJob>(JsonSerializer.Serialize(first))!;
        var second=new ExportJob(Guid.NewGuid(),recovered.Doc,recovered.Width,recovered.Height,
            recovered.Quality,recovered.Path){Sources=recovered.Sources};
        RunExport(second);
        doc.Timeline.Clear();
        await Finish();
        if(second.State!="Complete")throw new IOException("Export retry failed. "+second.Error);
        return second.Doc.Timeline.Count==1 && second.Progress==1 && new FileInfo(file).Length>1000;
    }
    async void RunExport(ExportJob job){
        if(exporting!=null || jobs.Any(j=>j.Id==job.Id))return;
        using var cancel=new CancellationTokenSource();
        var dialog=PanelDialog("Export video",out var body,478);
        exportMonitor=dialog;exporting=cancel;
        jobs.Insert(0,job);if(jobs.Count>20)jobs.RemoveAt(20);
        var doc=job.Doc;
        body.Children.Add(new TextBlock{Text=$"{doc.Name}   r{doc.Revision}   {job.Started:T}\n{job.Width} × {job.Height}   {job.Quality}",TextWrapping=TextWrapping.Wrap});
        var bar=new ProgressBar{Maximum=1,Height=6,IsIndeterminate=true,Margin=new(2,14,2,10)};
        body.Children.Add(bar);
        var state=new TextBlock{TextWrapping=TextWrapping.Wrap,MaxHeight=150,Margin=new(3,4,3,10)};
        body.Children.Add(state);
        var actions=new WrapPanel();body.Children.Add(actions);
        var stop=AddAction(actions,"Cancel export",cancel.Cancel);
        AddAction(actions,"Keep editing",dialog.Hide);
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape && job.Active)cancel.Cancel();};
        dialog.Closing+=(_,e)=>{if(job.Active){e.Cancel=true;dialog.Hide();}};
        using var registration=cancel.Token.Register(()=>Dispatcher.InvokeAsync(()=>{
            if(job.Active){stop.IsEnabled=false;state.Text="Canceling…";}
        }));
        void Set(string phase,double progress=0){
            bool changed=phase!=job.State;
            job.State=phase;job.Progress=progress;job.Updated=DateTime.Now;
            state.Text=phase+(progress is >0 and <1?$"   {progress:P0}":"");
            Status.Text=$"Export   {state.Text}   {Path.GetFileName(job.Path)}";
            bar.IsIndeterminate=job.Active && (progress==0 || phase=="Packaging");
            bar.Value=progress;
            if(changed || phase=="Queued")SaveJobs();
        }
        try{
            dialog.Show();Set("Queued");
            Set("Validating");
            var prior=Stamp(doc);
            job.Sources??=prior;
            void CheckSources(){
                cancel.Token.ThrowIfCancellationRequested();
                if(!job.Sources.SequenceEqual(Stamp(doc)))
                    throw new IOException("Source media changed. Check your project and export the latest revision.");
            }
            ValidateOutput(job);
            CheckSources();
            Set("Rendering");
            var progress=new Progress<double>(value=>{
                if(!job.Active || cancel.IsCancellationRequested || value<job.Progress)return;
                Set(value>=1?"Packaging":"Rendering",Math.Clamp(value,0,1));
            });
            await Engine.Render(ExportClips(doc),job.Path,job.Width,job.Height,doc.Background,job.Quality,
                cancel.Token,doc.Width,doc.Height,progress,CheckSources);
            Set("Complete",1);
        }catch(OperationCanceledException) when(cancel.IsCancellationRequested){Set("Canceled");}
        catch(Exception ex){job.Error=ex.Message;Set("Failed");}
        finally{exporting=null;exportMonitor=null;}
        actions.Children.Clear();
        if(job.State=="Complete"){
            var file=new FileInfo(job.Path);
            state.Text=$"Complete   {(file.Exists?file.Length/1e6:0):0.0} MB\n{job.Path}";
            AddAction(actions,"Open file",()=>OpenResult(job,false));
            AddAction(actions,"Show in folder",()=>OpenResult(job,true));
        }else{
            state.Text=job.State+"  "+job.Error;
            AddAction(actions,"Retry snapshot…",()=>{dialog.Close();RetryExport(job);});
        }
        AddAction(actions,"Export latest…",()=>{dialog.Close();Export(this,new RoutedEventArgs());});
        AddAction(actions,"Close",dialog.Close);
        if(!dialog.IsVisible){dialog.ShowActivated=false;dialog.Show();}
    }
}

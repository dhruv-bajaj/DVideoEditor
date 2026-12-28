using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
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
        public ExportOptions Options {get;init;}=new();
        public string ActualEncoder {get;set;}="";
        public double ElapsedSeconds {get;set;}
        [JsonIgnore] public MediaStamp? PreviousOutput {get;set;}
        public MediaStamp[]? Sources {get;set;}
        public DateTime Started {get;init;}=DateTime.Now;
        public DateTime Updated {get;set;}=DateTime.Now;
        public string State {get;set;}="Queued";
        public string Error {get;set;}="";
        public double Progress {get;set;}
        [JsonIgnore] public bool Active=>State is "Queued" or "Validating" or "Rendering" or "Paused" or "Packaging";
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
            jobs.AddRange(saved.Where(j=>j?.Doc?.Timeline!=null && j.Doc.Media!=null && j.Path!=null && j.Options!=null)
                .DistinctBy(j=>j.Id).Take(20));
            if(jobs.Any(j=>j.Active)){
                foreach(var j in jobs.Where(j=>j.Active))j.State="Interrupted";
                SaveJobs();
                Status.Text="An export was interrupted. Open the export queue to retry.";
            }
        }catch(Exception){Status.Text="Export history could not be loaded.";}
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
        CheckStorage(job);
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
            recovered.Quality,recovered.Path){Sources=recovered.Sources,Options=new(Encoder:"CPU")};
        ExportJob Pending(string label)=>new(Guid.NewGuid(),recovered.Doc,1280,720,"Medium",
            Path.Combine(folder,label+"-"+Guid.NewGuid().ToString("N")+".mp4")){Options=new(Encoder:"CPU",End:.5)};
        var removed=Pending("removed");
        var changed=Pending("changed");
        var third=Pending("queued");
        RunExport(second);
        ToggleJobPause();
        RunExport(removed);
        RunExport(changed);
        RunExport(third);
        CancelWaiting(removed);
        await File.WriteAllTextAsync(changed.Path,"keep this file");
        doc.Timeline.Clear();
        for(int i=0;second.State=="Rendering" && i<40;i++)await Task.Delay(25);
        if(second.State!="Paused" || third.State!="Queued" || removed.State!="Canceled" || File.Exists(removed.Path))
            throw new IOException("Pause or queue removal failed.");
        ToggleJobPause();
        await Finish();
        if(second.State!="Complete")throw new IOException("Export retry failed. "+second.Error);
        if(changed.State!="Failed" || File.ReadAllText(changed.Path)!="keep this file" ||
           third.State!="Complete" || third.Updated<changed.Updated || changed.Updated<second.Updated ||
           third.ElapsedSeconds<=0 || string.IsNullOrWhiteSpace(third.ActualEncoder) || !JobStats(third).Contains("speed"))
            throw new IOException($"Export queue recovery or output protection failed: {changed.State}, {third.State} {third.Error} {third.ActualEncoder}");
        var active=Pending("stop");
        var waiting=Pending("never-start");
        RunExport(active);
        ToggleJobPause();
        RunExport(waiting);
        await Task.Delay(50);
        StopExportQueue();
        while(exporting!=null)await Task.Delay(50);
        closingQueue=false;
        if(active.State!="Canceled" || waiting.State!="Canceled" || File.Exists(waiting.Path) || File.Exists(active.Path))
            throw new IOException("Closing the queue must stop both paused and waiting jobs.");
        return second.Doc.Timeline.Count==1 && second.Progress==1 && new FileInfo(file).Length>1000;
    }

    // One render at a time. The persisted history is newest first, so the oldest
    // queued item is always the next snapshot, even when the user changes project.
    ExportJob? runningJob;
    TaskCompletionSource? pauseGate;
    bool closingQueue;
    readonly Stopwatch renderTime=new();

    void RetryExport(ExportJob old)=>ChooseOutput(new ExportJob(Guid.NewGuid(),old.Doc,old.Width,old.Height,old.Quality,old.Path){
        Sources=old.Sources,Options=old.Options
    });

    static MediaStamp? OutputStamp(string path){
        var file=new FileInfo(path);
        return file.Exists?new MediaStamp(file.FullName,file.Length,file.LastWriteTimeUtc):null;
    }

    void RunExport(ExportJob job){
        if(closingQueue){Status.Text="Canceling exports before closing the editor.";return;}
        if(jobs.Any(j=>j.Id==job.Id))return;
        try{
            if(jobs.Count(j=>j.Active)>=20)throw new IOException("Wait for a job to finish or remove a queued export. The queue holds 20 jobs.");
            if(jobs.Any(j=>j.Active && string.Equals(j.Path,job.Path,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Another export is using this destination. Choose a different file.");
            job.Sources??=Stamp(job.Doc);
            job.PreviousOutput=OutputStamp(job.Path);
        }catch(Exception ex){
            if(testing)throw;
            MessageBox.Show(this,ex.Message,"Export video");return;
        }
        jobs.Insert(0,job);
        if(jobs.Count>20)jobs.RemoveAt(jobs.FindLastIndex(j=>!j.Active));
        SaveJobs();
        if(exporting!=null){
            Status.Text=$"Queued {Path.GetFileName(job.Path)}   ·   {jobs.Count(j=>j.Active)} jobs";
            ShowExportMonitor();return;
        }
        ProcessExports();
    }

    void CancelWaiting(ExportJob job){
        if(job.State!="Queued" || ReferenceEquals(job,runningJob))return;
        job.State="Canceled";job.Updated=DateTime.Now;
        SaveJobs();
    }
    void RequestQueueClose(){
        if(closingQueue)return;
        if(MessageBox.Show(this,"Cancel the active export and all waiting jobs? You can retry them from export history.",
            "Exports in progress",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        StopExportQueue();
        CloseAfterQueue();
    }
    void StopExportQueue(){
        closingQueue=true;
        foreach(var pending in jobs.Where(j=>j.State=="Queued")){
            pending.State="Canceled";
            pending.Updated=DateTime.Now;
        }
        exporting?.Cancel();
        SaveJobs();
    }
    async void CloseAfterQueue(){
        // Closing is still on the stack if rendering finished inside the confirmation prompt.
        do{await Task.Delay(100);}while(exporting!=null && IsLoaded);
        closingQueue=false;
        if(IsLoaded)Close();
    }

    void ToggleJobPause(){
        if(runningJob is not {State:"Rendering" or "Paused"} job || exporting?.IsCancellationRequested!=false)return;
        if(pauseGate==null)pauseGate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        else{
            var gate=pauseGate;pauseGate=null;
            if(job.State=="Paused"){job.State="Rendering";renderTime.Start();}
            gate.TrySetResult();
        }
    }
    async Task WaitForResume(CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(!Dispatcher.CheckAccess()){
            await Dispatcher.InvokeAsync(()=>WaitForResume(token)).Task.Unwrap();return;
        }
        while(pauseGate is {} gate && runningJob is {} job){
            renderTime.Stop();
            job.State="Paused";
            Status.Text="Export paused   ·   "+Path.GetFileName(job.Path);
            await gate.Task.WaitAsync(token);
        }
        token.ThrowIfCancellationRequested();
    }

    async void ProcessExports(){
        var dialog=PanelDialog("Export video",out var body,550);
        exportMonitor=dialog;
        var summary=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(3),MaxHeight=66};
        var state=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(3),FontSize=15,FontWeight=FontWeights.SemiBold};
        var bar=new ProgressBar{Maximum=1,Height=7,Margin=new(3,6,3,8)};
        var metrics=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(3,3,3,10)};
        var row=new WrapPanel();
        foreach(UIElement item in new UIElement[]{summary,state,bar,metrics,row})body.Children.Add(item);
        var pause=AddAction(row,"Pause",ToggleJobPause);
        var stop=AddAction(row,"Cancel export",()=>exporting?.Cancel());
        AddAction(row,"Queue",ShowExportHistory);
        AddAction(row,"Keep editing",dialog.Hide);
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape && exportMonitor==dialog){e.Handled=true;exporting?.Cancel();}};
        dialog.Closing+=(_,e)=>{if(exportMonitor==dialog){e.Cancel=true;dialog.Hide();}};
        void Refresh(){
            if(runningJob is not {} job)return;
            var waiting=jobs.Count(x=>x.State=="Queued" && x!=job);
            job.ElapsedSeconds=renderTime.Elapsed.TotalSeconds;
            var label=exporting?.IsCancellationRequested==true?"Canceling…":
                job.State=="Rendering" && pauseGate!=null?"Pausing at next segment…":job.State;
            state.Text=label+(job.Progress is >0 and <1?$"   {job.Progress:P0}":"")+$"   ·   {waiting} waiting";
            bar.IsIndeterminate=job.Active && (job.Progress==0 || job.State=="Packaging") && job.State!="Paused";
            bar.Value=job.Progress;
            metrics.Text=JobStats(job);
            pause.IsEnabled=(job.State is "Rendering" or "Paused") && exporting?.IsCancellationRequested==false;
            pause.Content=pauseGate==null?"Pause":"Resume";
            pause.ToolTip="Pause between segments. Work already rendering will finish first.";
            stop.IsEnabled=exporting?.IsCancellationRequested==false;
        }
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        timer.Tick+=(_,_)=>Refresh();
        ExportJob? last=null;
        try{
            timer.Start();
            while(!closingQueue && jobs.LastOrDefault(j=>j.State=="Queued") is {} job){
                using var cancel=new CancellationTokenSource();
                exporting=cancel;
                if(last==null)dialog.Show();
                runningJob=last=job;
                renderTime.Restart();
                summary.Text=$"{job.Doc.Name}   r{job.Doc.Revision}   ·   {Path.GetFileName(job.Path)}\n{job.Width} × {job.Height}   ·   {job.Quality}   ·   {job.Options.Fps} fps";
                await RenderJob(job,cancel.Token,Refresh);
                renderTime.Stop();
                pauseGate?.TrySetResult();pauseGate=null;
                job.ElapsedSeconds=renderTime.Elapsed.TotalSeconds;
                SaveJobs();
                if(!testing && job.State is "Complete" or "Failed"){
                    if(job.Options.Notify)NotifyExport(job);
                    if(job.Options.OpenFolder && job.State=="Complete")OpenResult(job,true);
                }
            }
        }finally{
            timer.Stop();
            runningJob=null;exporting=null;exportMonitor=null;
        }
        if(last==null || !dialog.IsVisible || closingQueue){dialog.Close();return;}
        row.Children.Clear();
        pause.IsEnabled=stop.IsEnabled=false;
        state.Text=last.State;
        metrics.Text=JobStats(last)+"\n"+(last.State=="Complete"?last.Path:last.Error);
        if(last.State=="Complete"){
            var file=new FileInfo(last.Path);
            if(file.Exists)state.Text+="   ·   "+SizeLabel(file.Length);
            AddAction(row,"Open file",()=>OpenResult(last,false));
            AddAction(row,"Show in folder",()=>OpenResult(last,true));
        }else AddAction(row,"Retry snapshot…",()=>{dialog.Close();RetryExport(last);});
        AddAction(row,"History",()=>{dialog.Close();ShowExportHistory();});
        AddAction(row,"Export latest…",()=>{dialog.Close();Export(this,new());});
        AddAction(row,"Close",dialog.Close);
    }

    async Task RenderJob(ExportJob job,CancellationToken token,Action refresh){
        var doc=job.Doc;
        void Set(string phase,double progress=0){
            bool changed=phase!=job.State;
            job.State=phase;job.Progress=progress;job.Updated=DateTime.Now;
            Status.Text=$"Export   {phase}   {(progress is >0 and <1?progress.ToString("P0"):"")}   {Path.GetFileName(job.Path)}";
            if(changed)refresh();
        }
        try{
            Set("Validating");
            void CheckSources(){
                token.ThrowIfCancellationRequested();
                if(job.Sources==null || !job.Sources.SequenceEqual(Stamp(doc)))
                    throw new IOException("Source media changed. Check your project and export the latest revision.");
                if(job.PreviousOutput!=OutputStamp(job.Path))
                    throw new IOException("Destination changed after you chose it. Retry with a new filename.");
            }
            ValidateOutput(job);
            CheckSources();
            Set("Rendering");
            await Task.Yield();
            await WaitForResume(token);
            var progress=new Progress<double>(value=>{
                if(!job.Active || token.IsCancellationRequested || !double.IsFinite(value))return;
                Set(job.State=="Paused"?"Paused":value>=1?"Packaging":"Rendering",Math.Clamp(value,0,1));
            });
            await Engine.Render(ExportClips(doc),job.Path,job.Width,job.Height,doc.Background,job.Quality,
                token,doc.Width,doc.Height,progress,CheckSources,job.Options,encoder=>job.ActualEncoder=encoder,WaitForResume);
            Set("Complete",1);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){Set("Canceled");}
        catch(Exception ex){job.Error=ex.Message;Set("Failed");}
    }
}

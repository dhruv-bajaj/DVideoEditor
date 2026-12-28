using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luma;
public partial class Editor
{
    static string JobStats(ExportJob job){
        static string ClockText(double seconds){
            if(!double.IsFinite(seconds) || seconds<0 || seconds>86400*7)return "—";
            int n=(int)Math.Round(seconds);
            return $"{n/3600:00}:{n/60%60:00}:{n%60:00}";
        }
        var settings=job.Options;
        double end=settings.End>0?settings.End:job.Doc.Timeline.Select(c=>c.Until).DefaultIfEmpty().Max();
        double duration=Math.Max(0,end-settings.Start);
        string encoder=string.IsNullOrWhiteSpace(job.ActualEncoder)?settings.Encoder:job.ActualEncoder;
        string summary=$"{encoder}    ·    Elapsed {ClockText(job.ElapsedSeconds)}";
        if(job.ElapsedSeconds>0 && job.Progress>0){
            summary+=$"    ·    {duration*job.Progress/job.ElapsedSeconds:0.00}× speed";
            if(job.Progress<1 && job.Active)
                summary+="\nEstimated remaining   "+ClockText(job.ElapsedSeconds*(1-job.Progress)/job.Progress);
        }
        return summary;
    }

    void ShowExportMonitor(){
        if(exportMonitor is not {} dialog)return;
        dialog.Show();dialog.WindowState=WindowState.Normal;dialog.Activate();
    }

    void ShowExportHistory(){
        var dialog=PanelDialog("Export queue and history",out var body,630);
        var list=new ListBox{Height=Math.Clamp(SystemParameters.WorkArea.Height-435,130,275),Margin=new(0,0,0,12),
            Background=(Brush)FindResource("Field"),Foreground=(Brush)FindResource("Ink"),BorderBrush=(Brush)FindResource("Line")};
        body.Children.Add(list);
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap,Text=jobs.Count==0?"No exports yet.":"",Margin=new(3,0,3,9)};
        body.Children.Add(new ScrollViewer{Content=info,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=146});
        var row=new WrapPanel();body.Children.Add(row);
        ExportJob? Selected()=>list.SelectedItem is ListBoxItem {Tag:ExportJob job}?job:null;
        var current=AddAction(row,"Active export",()=>{dialog.Close();ShowExportMonitor();});
        var cancel=AddAction(row,"Cancel job",()=>{
            if(Selected() is not {} job)return;
            if(job==runningJob)exporting?.Cancel();else CancelWaiting(job);
        });
        var retry=AddAction(row,"Retry snapshot…",()=>{
            if(Selected() is {Active:false} job){dialog.Close();RetryExport(job);}
        });
        var folder=AddAction(row,"Show in folder",()=>{
            if(Selected() is {State:"Complete"} job)OpenResult(job,true);
        });
        AddAction(row,"Close",dialog.Close).IsCancel=true;
        // The modal history prevents enqueueing more jobs while open. Keep the
        // selected row anchored to its job even as the queue advances.
        var items=new List<ListBoxItem>();
        foreach(var job in jobs.Where(j=>j.Active).Reverse().Concat(jobs.Where(j=>!j.Active))){
            var item=new ListBoxItem{Tag=job,Padding=new(6,5,6,5),ToolTip=job.Path};
            items.Add(item);
            list.Items.Add(item);
        }
        void Refresh(){
            foreach(var item in items){
                var job=(ExportJob)item.Tag;
                string percent=job.Active && job.Progress>0?$" {job.Progress:P0}":"";
                string label=$"{job.State}{percent}   ·   {job.Started:g}   ·   {job.Doc.Name}   r{job.Doc.Revision}   ·   {Path.GetFileName(job.Path)}";
                if(!Equals(item.Content,label))item.Content=label;
            }
            var j=Selected();
            current.IsEnabled=exporting!=null;
            retry.IsEnabled=j is {Active:false};
            cancel.IsEnabled=j is {Active:true};
            cancel.Content=j?.State=="Queued"?"Remove from queue":"Cancel job";
            folder.IsEnabled=j?.State=="Complete" && File.Exists(j.Path);
            if(j==null)return;
            var options=j.Options;
            string range=options.Start==0 && options.End==0?"Full timeline":
                $"{options.Start:0.###}s – "+(options.End==0?"end":$"{options.End:0.###}s");
            info.Text=$"{j.Path}\n{j.Width} × {j.Height}   ·   {j.Quality}   ·   {options.Fps} fps   ·   {range}\n{JobStats(j)}"
                +(string.IsNullOrEmpty(j.Error)?"":"\n"+j.Error);
        }
        list.SelectionChanged+=(_,_)=>Refresh();
        if(items.Count>0)list.SelectedIndex=0;
        Refresh();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>Refresh();
        timer.Start();
        try{dialog.ShowDialog();}finally{timer.Stop();}
    }
}

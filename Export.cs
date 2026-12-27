using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;

public partial class Editor
{
    CancellationTokenSource? exporting;
    Window? exportMonitor;

    static (int width,int height) ExportSize(int w,int h,int choice){
        if((w,h) is not ((1920,1080) or (1080,1920) or (1080,1080)))
            throw new ArgumentException("Unsupported project dimensions.");
        int scale=choice switch{0=>3,1=>2,2=>4,_=>throw new ArgumentOutOfRangeException(nameof(choice))};
        return (w*scale/3,h*scale/3);
    }
    static long EstimatedBytes(SavedProject doc,int width,int height,string quality){
        double rate=quality switch{"High"=>16,"Medium"=>8,_=>4};
        return (long)Math.Ceiling((rate*width*height/(1920*1080)+.2)*125000*doc.Timeline.Select(c=>c.Until).DefaultIfEmpty().Max());
    }
    static (int index,string error,string[] warnings) InspectExport(SavedProject doc){
        var warnings=new HashSet<string>();
        if(doc.Timeline.Count==0)return (-1,"Add a clip before exporting.",[]);
        if(doc.Tracks==null || doc.Tracks.Count>20)return (-1,"Use at most 20 tracks.",[]);
        if(doc.Tracks.Any(t=>t.Solo))warnings.Add("Solo is active. Only solo tracks can be heard.");
        var tracksById=doc.Tracks.ToDictionary(t=>t.Id);
        var audio=new List<(double at,double gain)>();
        for(int i=0;i<doc.Timeline.Count;i++){
            var c=doc.Timeline[i];
            if(!string.IsNullOrEmpty(c.Slot))return (i,$"Replace the media placeholder for {c.Name}.",[]);
            if(c.SourceFile && (c.Missing || !File.Exists(c.FilePath)))
                return (i,$"Relink {c.Name} in the media library.",[]);
            if(!tracksById.TryGetValue(c.Track,out var t) || c.Box?.IsValid()==false ||
               !double.IsFinite(c.Until) || c.At<0 || c.Start<0 || c.End>c.Duration+.01 ||
               c.Length<1d/30-Eps || c.Speed is not (.5 or 1 or 1.5 or 2))
                return (i,$"Check timing and source bounds for {c.Name}.",[]);
            if(c.Until>MaxSeconds+Eps)return (i,"Trim the timeline to four hours or less.",[]);
            if(c.Transition!="None" && !doc.Timeline.Any(n=>TransitionFx.Adjacent(c,n)))
                warnings.Add("A transition without an adjacent clip will be skipped.");
            if(c.Art is ArtSpec art && !Artwork.FontsAvailable.Contains(art.FontFamily,StringComparer.OrdinalIgnoreCase))
                warnings.Add("Missing fonts will use Segoe UI.");
            if(!t.Muted && (t.Solo || !doc.Tracks.Any(x=>x.Solo)) && AudioMix.Audible(c)){
                audio.Add((c.At,c.Volume));audio.Add((c.Until,-c.Volume));
            }
        }
        double level=0;
        foreach(var point in audio.OrderBy(x=>x.at).ThenBy(x=>x.gain)){
            level+=point.gain;
            if(level>1+Eps){warnings.Add("Overlapping audio may clip. Check the mix.");break;}
        }
        double end=0;
        foreach(var c in doc.Timeline.Where(c=>c.Track==0).OrderBy(c=>c.At)){
            if(c.At>end+Eps)warnings.Add("The main track has gaps.");
            end=c.Until;
        }
        if(end<doc.Timeline.Max(c=>c.Until)-Eps)warnings.Add("The main track has gaps.");
        ValidateTracks(doc);
        ExportSize(doc.Width,doc.Height,0);
        return (-1,"",warnings.ToArray());
    }
    void Export(object sender,RoutedEventArgs e){
        try{
            if(exporting!=null){
                if(exportMonitor!=null){exportMonitor.Show();exportMonitor.WindowState=WindowState.Normal;exportMonitor.Activate();}
                return;
            }
            var doc=Snapshot() with{Revision=dirty?revision+1:revision};
            var check=InspectExport(doc);
            var dialog=PanelDialog("Export video",out var body,458);
            ComboBox Choice(string title,string[] items,int selected=0){
                body.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new(2,4,0,3)});
                var box=new ComboBox{ItemsSource=items,SelectedIndex=selected,Padding=new(9,5,9,5),
                    Foreground=Brushes.Black,Margin=new(2,0,2,6)};
                AutomationProperties.SetName(box,title);
                body.Children.Add(box);return box;
            }
            var format=Choice("Format",["MP4     H.264 + AAC","MOV    H.264 + AAC","WebM   VP9 + Opus"]);
            var size=Choice("Resolution",new[]{"Project","Smaller","2K"}.Select((label,i)=>{
                var (w,h)=ExportSize(doc.Width,doc.Height,i);return $"{label}    {w} × {h}";
            }).ToArray());
            var quality=Choice("Quality",["Low","Medium","High"],1);
            var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=(Brush)FindResource("Muted"),Margin=new(3,4,3,6)};
            body.Children.Add(hint);
            void Describe(){
                var (w,h)=ExportSize(doc.Width,doc.Height,size.SelectedIndex);
                double mb=EstimatedBytes(doc,w,h,(string)quality.SelectedItem)/1e6;
                string estimate=mb>=1000?$"{mb/1000:0.0} GB":$"{mb:0.0} MB";
                hint.Text=$"{Clock(Duration)}   •   30 fps   •   Stereo 48 kHz\nEstimated size   {estimate}"+(format.SelectedIndex==2?"\nWebM may take longer to encode.":"");
            }
            Describe();
            quality.SelectionChanged+=(_,_)=>Describe();
            format.SelectionChanged+=(_,_)=>Describe();
            size.SelectionChanged+=(_,_)=>Describe();
            if(check.error!="" || check.warnings.Length>0)
                body.Children.Add(new TextBlock{Text=check.error!=""?check.error:string.Join("\n",check.warnings),
                    TextWrapping=TextWrapping.Wrap,Foreground=(Brush)FindResource("Warning"),Margin=new(3,2,3,6)});
            var row=new WrapPanel();body.Children.Add(row);
            var save=AddAction(row,"Choose destination…",()=>dialog.DialogResult=true);
            save.Style=(Style)FindResource("Primary");save.IsDefault=true;save.IsEnabled=check.error=="";
            AddAction(row,"History",()=>{dialog.Close();ShowExportHistory();});
            AddAction(row,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
            if(check.index>=0)AddAction(body,"Go to clip",()=>{dialog.Close();Select(check.index);});
            if(dialog.ShowDialog()!=true)return;
            var ext=format.SelectedIndex switch{1=>".mov",2=>".webm",_=>".mp4"};
            string stem=string.Concat(doc.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim().TrimEnd('.');
            var (width,height)=ExportSize(doc.Width,doc.Height,size.SelectedIndex);
            ChooseOutput(new ExportJob(Guid.NewGuid(),doc,width,height,(string)quality.SelectedItem,(stem.Length>0?stem:"Video")+ext));
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Export video");}
    }
    void ChooseOutput(ExportJob job){
        if(exporting!=null)return;
        try{
            string ext=Path.GetExtension(job.Path).ToLowerInvariant();
            if(ext is not (".mp4" or ".mov" or ".webm"))throw new InvalidDataException("Invalid video format.");
            var save=new SaveFileDialog{FileName=Path.GetFileName(job.Path),Filter=$"{ext[1..].ToUpperInvariant()} video|*{ext}",
                DefaultExt=ext,AddExtension=true,OverwritePrompt=true};
            if(Path.IsPathFullyQualified(job.Path))save.InitialDirectory=Path.GetDirectoryName(job.Path);
            save.FileOk+=(_,args)=>{
                if(!save.FileName.EndsWith(ext,StringComparison.OrdinalIgnoreCase) ||
                    assets.Concat(job.Doc.Media).Any(c=>string.Equals(c.FilePath,save.FileName,StringComparison.OrdinalIgnoreCase))){
                    args.Cancel=true;
                    MessageBox.Show($"Choose a new {ext} filename, separate from your source media.","Export video");
                }
            };
            if(save.ShowDialog(this)==true)RunExport(job with{Path=save.FileName});
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Export video");}
    }
}

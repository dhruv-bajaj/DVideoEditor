using System;
using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Windows.Controls.Primitives;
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
    sealed record ExportPreferences(int Format=0,int Size=0,int Quality=1,ExportOptions? Options=null);
    static string PreferencesPath=>Path.Combine(DataDir,"export-preferences.json");
    static readonly int[] OutputRates=[24,25,30,50,60];
    static ExportPreferences SafePreferences(ExportPreferences? saved){
        var p=saved??new();
        var o=p.Options??new();
        return new(p.Format is >=0 and <=2?p.Format:0,p.Size is >=0 and <=2?p.Size:0,p.Quality is >=0 and <=2?p.Quality:1,
            o with{Start=0,End=0,Fps=OutputRates.Contains(o.Fps)?o.Fps:30,Encoder=HardwareExport.Choices.Contains(o.Encoder)?o.Encoder:"Auto"});
    }
    ExportPreferences ReadExportPreferences(){
        try{
            if(!testing && File.Exists(PreferencesPath))
                return SafePreferences(JsonSerializer.Deserialize<ExportPreferences>(File.ReadAllText(PreferencesPath)));
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
        return SafePreferences(null);
    }
    // Use the same 30 fps clock as the timeline. Output FPS affects encoding only.
    static bool ParseExportPosition(string value,out double seconds){
        seconds=0;
        var parts=value.Trim().Split(':');
        if(parts.Length>4)return false;
        for(int i=0;i<parts.Length;i++){
            bool fraction=i==parts.Length-1 && parts.Length<4;
            if(!double.TryParse(parts[i].Replace(',','.'),fraction?NumberStyles.AllowDecimalPoint:NumberStyles.None,
                CultureInfo.InvariantCulture,out double n) || !double.IsFinite(n) || n<0 ||
                (i>0 && n>=60) || (i==3 && n>=30))return false;
            seconds=i==3?seconds+n/30:seconds*60+n;
        }
        if(seconds>MaxSeconds+Eps)return false;
        seconds=Frame(seconds);return true;
    }
    static string SizeLabel(long bytes)=>bytes>=1e9?$"{bytes/1e9:0.0} GB":$"{bytes/1e6:0.0} MB";
    static (long output,long temp) ExportSpace(double duration,int width,int height,string quality,int fps){
        double rate=quality switch{"High"=>16,"Medium"=>8,_=>4};
        long output=(long)Math.Ceiling((rate*width*height/(1920*1080)*Math.Sqrt(fps/30d)+.2)*125000*duration);
        return (output,output+(long)Math.Ceiling(duration*192000));
    }
    static void CheckStorage(ExportJob job){
        var o=job.Options;
        double end=job.Doc.Timeline.Max(c=>c.Until);
        double stop=o.End==0?end:o.End;
        if(!double.IsFinite(o.Start) || !double.IsFinite(stop) || o.Start<0 || stop>end+Eps ||
           stop<=o.Start || !OutputRates.Contains(o.Fps))
            throw new InvalidDataException("Check the export range and frame rate.");
        var (bytes,work)=ExportSpace(stop-o.Start,job.Width,job.Height,job.Quality,o.Fps);
        string output=Path.GetPathRoot(job.Path)!,temp=Path.GetPathRoot(Path.GetTempPath())!;
        static void Check(string root,long needed){
            if(root.StartsWith(@"\\"))return; // UNC paths have no drive letter.
            long free=new DriveInfo(root).AvailableFreeSpace;
            if(free<needed)throw new IOException($"Allow approximately {SizeLabel(needed)} free on {root} for this export. {SizeLabel(free)} available.");
        }
        if(string.Equals(output,temp,StringComparison.OrdinalIgnoreCase))Check(output,bytes+work);
        else{Check(output,bytes);Check(temp,work);}
    }
    static bool CheckExportDialog106(){
        var p=SafePreferences(new(-1,8,9,new("Unknown",23,17,32)));
        var sizes=ExportSpace(5,1920,1080,"Medium",30);
        return p==new ExportPreferences(0,0,1,new()) && sizes.output==5125000 && sizes.temp==6085000 &&
            ParseExportPosition("01:02:03:15",out double a) && a==3723.5 &&
            ParseExportPosition("2:03.5",out double b) && b==123.5 &&
            ParseExportPosition("4:00:00:00",out double c) && c==MaxSeconds &&
            !ParseExportPosition("00:00:00:30",out _) && !ParseExportPosition("4:00:01",out _) &&
            !ParseExportPosition("1:60",out _) && !ParseExportPosition("NaN",out _) &&
            !ParseExportPosition("-1",out _) && !ParseExportPosition("",out _);
    }
    void Export(object sender,RoutedEventArgs e){
        try{
            var doc=Snapshot() with{Revision=dirty?revision+1:revision};
            var check=InspectExport(doc);
            var prefs=ReadExportPreferences();
            var defaults=prefs.Options!;
            double duration=doc.Timeline.Select(c=>c.Until).DefaultIfEmpty().Max();
            var selected=selection.Where(i=>i>=0 && i<doc.Timeline.Count).Select(i=>doc.Timeline[i]).ToArray();
            var dialog=PanelDialog("Export video",out var body,540);
            using var probe=new CancellationTokenSource();
            dialog.Closed+=(_,_)=>probe.Cancel();
            TextBlock Note(Panel parent,string text="",string color="Muted"){
                var block=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Foreground=(Brush)FindResource(color),
                    Margin=new(3,3,3,5),FontSize=12};
                parent.Children.Add(block);return block;
            }
            ComboBox Choice(Panel parent,string title,string[] items,int index=0){
                parent.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new(2,2,2,3)});
                var box=new ComboBox{ItemsSource=items,SelectedIndex=index,Padding=new(9,5,9,5),Margin=new(2,0,2,6)};
                AutomationProperties.SetName(box,title);parent.Children.Add(box);return box;
            }
            StackPanel Cell(Panel row){
                var panel=new StackPanel{Margin=new(0,0,4,0)};row.Children.Add(panel);return panel;
            }
            UniformGrid Pair(Panel parent){
                var row=new UniformGrid{Columns=2};parent.Children.Add(row);return row;
            }
            CheckBox Option(Panel parent,string text,bool current){
                var flag=new CheckBox{Content=text,IsChecked=current,Margin=new(3,5,3,4)};
                parent.Children.Add(flag);return flag;
            }
            var format=Choice(body,"Format",["MP4     H.264 + AAC","MOV    H.264 + AAC","WebM   VP9 + Opus"],prefs.Format);
            var size=Choice(body,"Resolution",new[]{"Project","Smaller","2K"}.Select((label,i)=>{
                var (w,h)=ExportSize(doc.Width,doc.Height,i);return $"{label}    {w} × {h}";
            }).ToArray(),prefs.Size);
            var quality=Choice(body,"Quality",["Low","Medium","High"],prefs.Quality);
            var lower=new StackPanel();
            body.Children.Add(new ScrollViewer{Content=lower,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                MaxHeight=Math.Clamp(SystemParameters.WorkArea.Height-440,120,485)});
            var encodeRow=Pair(lower);
            var fps=Choice(Cell(encodeRow),"Frame rate",OutputRates.Select(x=>x+" fps").ToArray(),Array.IndexOf(OutputRates,defaults.Fps));
            var names=HardwareExport.Choices;
            var encoder=Choice(Cell(encodeRow),"Encoding",names.Select(x=>x switch{
                "NVIDIA"=>"NVIDIA NVENC","AMD"=>"AMD AMF","Intel"=>"Intel Quick Sync",_=>x}).ToArray(),
                Array.IndexOf(names,defaults.Encoder));
            int h264Encoder=encoder.SelectedIndex;
            string[]? found=null;
            var hardware=Note(lower);
            var range=Choice(lower,"Export range",["Entire timeline","Selected clips · time span","5-second sample at playhead","Custom range"]);
            var custom=Pair(lower);
            TextBox Position(string label,string value){
                var pane=Cell(custom);
                Note(pane,label);
                var input=new TextBox{Text=value,Margin=new(2,0,2,3),ToolTip="Seconds, mm:ss or hh:mm:ss:ff (30 fps project)"};
                AutomationProperties.SetName(input,label);pane.Children.Add(input);return input;
            }
            var startBox=Position("From · project time",Clock(0));
            var endBox=Position("To · project time",Clock(duration));
            var rangeNote=Note(lower);
            var advanced=new StackPanel{Margin=new(12,3,0,5)};
            lower.Children.Add(new Expander{Header="Advanced settings",Content=advanced,Margin=new(3,3,3,5)});
            var decode=Option(advanced,"Use hardware decoding when supported",defaults.HardwareDecode);
            var parallel=Option(advanced,"Allow parallel rendering",defaults.Parallel);
            var notify=Option(advanced,"Notify me when the export finishes",defaults.Notify);
            var open=Option(advanced,"Open the destination folder on completion",defaults.OpenFolder);
            var details=Note(lower,"","Ink");
            var status=Note(lower,"","Warning");
            var actions=new WrapPanel{Margin=new(0,7,0,0)};body.Children.Add(actions);
            var save=AddAction(actions,exporting==null?"Choose destination…":"Add to queue…",()=>dialog.DialogResult=true);
            save.Style=(Style)FindResource("Primary");save.IsDefault=true;
            AddAction(actions,"Queue & history",()=>{dialog.Close();ShowExportHistory();});
            if(exporting!=null)AddAction(actions,"Current job",()=>{dialog.Close();ShowExportMonitor();});
            AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
            if(check.index>=0)AddAction(actions,"Go to clip",()=>{dialog.Close();Select(check.index);});

            string free="";
            try{
                string root=Path.GetPathRoot(Path.GetTempPath())!;
                if(!root.StartsWith(@"\\"))free=$"   ·   {SizeLabel(new DriveInfo(root).AvailableFreeSpace)} free on {root}";
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){}
            double start=0,end=0;
            int RateChoice()=>OutputRates[fps.SelectedIndex];
            string RequestedEncoder()=>format.SelectedIndex==2?"CPU":names[encoder.SelectedIndex];
            void Describe(){
                bool webm=format.SelectedIndex==2;
                if(webm && encoder.IsEnabled){
                    h264Encoder=encoder.SelectedIndex;
                    encoder.IsEnabled=false;encoder.SelectedIndex=Array.IndexOf(names,"CPU");
                }else if(!webm && !encoder.IsEnabled){
                    encoder.IsEnabled=true;encoder.SelectedIndex=h264Encoder;
                }
                string pick=RequestedEncoder();
                decode.IsEnabled=pick!="CPU";
                var gpus=found?.Where(x=>x!="CPU").ToArray();
                hardware.Text=webm?"WebM uses CPU encoding with VP9.":pick=="CPU"?"Software H.264 encoding.":
                    gpus==null?"Checking hardware encoders…":
                    pick!="Auto" && !gpus.Contains(pick)?$"{pick} unavailable. CPU fallback will be used.":
                    gpus.Length==0?"No compatible GPU encoder detected. Using CPU.":
                    pick=="Auto"?$"Auto uses {gpus[0]} or CPU for short segments.":
                    "Available   "+string.Join("  ·  ",gpus)+"  ·  CPU";
                custom.Visibility=range.SelectedIndex==3?Visibility.Visible:Visibility.Collapsed;
                start=0;end=duration;
                string problem="";
                switch(range.SelectedIndex){
                    case 1:
                        if(selected.Length==0)problem="Select clips in the timeline before choosing this range.";
                        else{start=selected.Min(c=>c.At);end=selected.Max(c=>c.Until);}
                        break;
                    case 2:
                        start=Frame(cursor);
                        if(start>=duration-Eps)start=Math.Max(0,duration-5);
                        end=Math.Min(start+5,duration);
                        break;
                    case 3:
                        if(!ParseExportPosition(startBox.Text,out start) || !ParseExportPosition(endBox.Text,out end))
                            problem="Use seconds, mm:ss or project timecode hh:mm:ss:ff.";
                        else if(end>duration && end<=Frame(duration)+Eps)end=duration;
                        break;
                }
                if(problem=="" && (end>duration+Eps || start>=end-Eps))
                    problem="Choose a start before the end, within the project.";
                rangeNote.Visibility=range.SelectedIndex>0 && problem==""?Visibility.Visible:Visibility.Collapsed;
                rangeNote.Text=problem==""?$"{Clock(start)}  –  {Clock(end)}   ·   Includes all layers in this range.":"";
                var (w,h)=ExportSize(doc.Width,doc.Height,size.SelectedIndex);
                var space=ExportSpace(Math.Max(0,end-start),w,h,(string)quality.SelectedItem,RateChoice());
                details.Text=problem==""?$"{Clock(end-start)}   ·   Estimated file   {SizeLabel(space.output)}   ·   Stereo 48 kHz\nTemporary space   ~{SizeLabel(space.temp)}"+free:"";
                status.Text=check.error!=""?check.error:problem!=""?problem:string.Join("\n",check.warnings);
                status.Visibility=status.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
                save.IsEnabled=check.error=="" && problem=="";
            }
            foreach(var control in new[]{quality,format,size,fps,range,encoder})control.SelectionChanged+=(_,_)=>Describe();
            startBox.TextChanged+=(_,_)=>Describe();endBox.TextChanged+=(_,_)=>Describe();
            dialog.Loaded+=async (_,_)=>{
                try{found=testing?["CPU"]:await HardwareExport.AvailableAsync(probe.Token);}
                catch(OperationCanceledException){return;}
                catch(Exception){found=["CPU"];}
                if(dialog.IsVisible)Describe();
            };
            Describe();
            if(dialog.ShowDialog()!=true)return;
            var ext=format.SelectedIndex switch{1=>".mov",2=>".webm",_=>".mp4"};
            string stem=string.Concat(doc.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim().TrimEnd('.');
            string suffix=range.SelectedIndex switch{0=>"",2=>" - sample",_=>" - range"};
            var (width,height)=ExportSize(doc.Width,doc.Height,size.SelectedIndex);
            var options=new ExportOptions(RequestedEncoder(),RateChoice(),start,range.SelectedIndex==0?0:end,
                decode.IsChecked==true,parallel.IsChecked==true,open.IsChecked==true,notify.IsChecked==true);
            var next=new ExportPreferences(format.SelectedIndex,size.SelectedIndex,quality.SelectedIndex,
                options with{Encoder=names[format.SelectedIndex==2?h264Encoder:encoder.SelectedIndex],Start=0,End=0});
            var job=new ExportJob(Guid.NewGuid(),doc,width,height,(string)quality.SelectedItem,(stem.Length>0?stem:"Video")+suffix+ext){Options=options};
            if(ChooseOutput(job) && !testing){
                try{AtomicWrite(PreferencesPath,next);}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                    Status.Text="Could not save export preferences. "+ex.Message;
                }
            }
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Export video");}
    }
    bool ChooseOutput(ExportJob job){
        try{
            string ext=Path.GetExtension(job.Path).ToLowerInvariant();
            if(ext is not (".mp4" or ".mov" or ".webm"))throw new InvalidDataException("Invalid video format.");
            var save=new SaveFileDialog{FileName=Path.GetFileName(job.Path),Filter=$"{ext[1..].ToUpperInvariant()} video|*{ext}",
                DefaultExt=ext,AddExtension=true,OverwritePrompt=true};
            if(Path.IsPathFullyQualified(job.Path))save.InitialDirectory=Path.GetDirectoryName(job.Path);
            save.FileOk+=(_,args)=>{
                try{
                    if(!save.FileName.EndsWith(ext,StringComparison.OrdinalIgnoreCase) ||
                        assets.Concat(job.Doc.Media).Concat(job.Doc.Timeline).Any(c=>string.Equals(c.FilePath,save.FileName,StringComparison.OrdinalIgnoreCase)))
                        throw new IOException($"Choose a new {ext} filename, separate from your source media.");
                    if(jobs.Any(j=>j.Active && string.Equals(j.Path,save.FileName,StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("Another export is using this file. Choose a different name.");
                    CheckStorage(job with{Path=save.FileName});
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException){
                    args.Cancel=true;MessageBox.Show(ex.Message,"Export video");
                }
            };
            if(save.ShowDialog(this)!=true)return false;
            RunExport(job with{Path=save.FileName});
            return true;
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Export video");return false;}
    }
}

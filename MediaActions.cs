using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;
public partial class Editor
{
    static string MediaSeconds(double n)=>n.ToString("0.#########",CultureInfo.InvariantCulture);
    static string DerivedPath(string folder,string label,string extension){
        Directory.CreateDirectory(folder);
        return Path.Combine(folder,$"{label}-{Guid.NewGuid():N}{extension}");
    }

    void MediaTask(string title,Func<CancellationToken,Action<string>,Task> work){
        var dialog=PanelDialog(title,out var body);
        var status=new TextBlock{Text="Preparing media…",TextWrapping=TextWrapping.Wrap};
        body.Children.Add(status);
        body.Children.Add(new ProgressBar{Height=6,IsIndeterminate=true,Margin=new(0,12,0,12)});
        using var stop=new CancellationTokenSource();
        var cancel=AddAction(body,"Cancel",()=>stop.Cancel());
        bool finished=false;
        dialog.Closing+=(_,e)=>{
            if(finished)return;
            e.Cancel=true;
            stop.Cancel();cancel.IsEnabled=false;status.Text="Cancelling…";
        };
        dialog.Loaded+=async (_,_)=>{
            try{await work(stop.Token,s=>status.Text=s);}
            catch(OperationCanceledException){Status.Text=title+" cancelled.";}
            catch(Exception ex){Status.Text=title+" failed.";MessageBox.Show(dialog,ex.Message,title);}
            finally{finished=true;dialog.Close();}
        };
        dialog.ShowDialog();
    }

    void ExportCurrentFrame(object sender,RoutedEventArgs e){
        Pause();
        if(clips.Count==0){Status.Text="Add media before exporting a frame.";return;}
        var save=new SaveFileDialog{
            Title="Export current frame",FileName=$"Frame-{(int)(PreviewTime*30):000000}",
            Filter="PNG image|*.png|JPEG image|*.jpg;*.jpeg",AddExtension=true,OverwritePrompt=true
        };
        if(save.ShowDialog(this)!=true)return;
        var doc=Snapshot();
        double time=PreviewTime;
        MediaTask("Export current frame",async (token,update)=>{
            update($"Rendering {doc.Width} × {doc.Height}…");
            await WriteFrame(doc,time,save.FileName,token);
            Status.Text="Frame saved to "+save.FileName;
        });
    }

    static async Task WriteFrame(SavedProject doc,double time,string file,CancellationToken token){
        if(Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg"))
            throw new IOException("Choose a PNG or JPEG file.");
        if(doc.Media.Any(a=>string.Equals(Path.GetFullPath(a.FilePath),Path.GetFullPath(file),StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Choose a new file to protect your original media.");
        double duration=doc.Timeline.Max(c=>c.Until);
        double start=Math.Clamp(Math.Floor(time*30+Eps)/30,0,Math.Max(0,Frame(duration)-1d/30));
        var options=new ExportOptions(Encoder:"CPU",Start:start,End:Math.Min(duration,start+1d/30),Parallel:false);
        await Engine.Render(ExportClips(doc),file,doc.Width,doc.Height,doc.Background,"High",token,options:options);
    }

    void FreezeFrame(){
        if(!CanEdit() || Current is not {Kind:"Video"} c)return;
        if(cursor<c.At-Eps || cursor>c.Until+Eps){Status.Text="Move the playhead onto the selected video.";return;}
        var dialog=PanelDialog("Freeze frame",out var body);
        body.Children.Add(new TextBlock{Text="Hold duration (seconds)",Margin=new(0,0,0,5)});
        var duration=new TextBox{Text="2",Padding=new(6),Margin=new(0,0,0,8)};
        body.Children.Add(duration);
        var note=new TextBlock{Text="Insert a silent still at the playhead. Later clips on this track move right. Other tracks stay in place.",TextWrapping=TextWrapping.Wrap};
        body.Children.Add(note);
        var row=new WrapPanel{Margin=new(0,10,0,0)};body.Children.Add(row);
        double length=0;
        AddAction(row,"Insert freeze",()=>{
            if(!double.TryParse(duration.Text,out var n) || !double.IsFinite(n) || n<1d/30-Eps || n>MaxSeconds){
                note.Text="Enter at least one frame (0.034 seconds) and at most four hours.";return;
            }
            length=Frame(n);
            dialog.DialogResult=true;
        }).IsDefault=true;
        AddAction(row,"Cancel",dialog.Close).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        MediaTask("Freeze frame",(token,_)=>InsertStill(c,length,Path.Combine(DataDir,"Derived"),token));
    }

    async Task InsertStill(Clip c,double length,string folder,CancellationToken token){
        var edits=clips.ToList();
        for(int i=0;i<edits.Count;i++){
            var other=edits[i];
            if(other.Track!=c.Track || other.At<c.At-Eps)continue;
            if(Locked(other) || other.GroupId!=null || other.LinkId!=null)
                throw new IOException("Unlock, unlink or ungroup affected clips on this track before inserting a freeze.");
            if(other.Until+length>MaxSeconds+Eps)throw new IOException("The hold would exceed four hours.");
            if(i!=Index)edits[i]=other with{At=other.At+length};
        }
        double at=Math.Clamp(Frame(cursor),c.At,c.Until);
        if(at-c.At<1d/30-Eps)at=c.At;
        else if(c.Until-at<1d/30-Eps)at=c.Until;
        double cut=c.Start+(at-c.At)*c.Speed;
        double sample=Math.Clamp(cut,c.Start,Math.Max(c.Start,c.End-c.Speed/30));
        string file=DerivedPath(folder,"Freeze",".png");
        bool kept=false;
        try{
            await Engine.Execute("ffmpeg",token,"-v","error","-nostdin","-ss",MediaSeconds(sample),"-i",c.FilePath,
                "-map","0:V:0","-frames:v","1","-update","1",file);
            var still=await Engine.Probe(file,token);
            var box=c.Portrait?.At(c.Bounds(projectWidth,projectHeight),sample)??c.Box;
            var hold=WithSource(c with{Kind="Image",Duration=Math.Max(length,5)},still) with{
                At=at,Start=0,End=length,Speed=1,Box=box,Portrait=null,Markers=null,Enter="None",Exit="None",
                FadeIn=0,FadeOut=0,Transition=at==c.Until?c.Transition:"None"};
            edits.RemoveAt(Index);
            int active=Index;
            if(at>c.At)edits.Insert(active++,c with{End=cut,Transition="None",FadeOut=0,Exit="None",Markers=MarkersAtCut(c,cut,false)});
            edits.Insert(active,hold);
            if(at<c.Until)edits.Insert(active+1,c with{Start=cut,At=at+length,FadeIn=0,Enter="None",Markers=MarkersAtCut(c,cut,true)});
            token.ThrowIfCancellationRequested();
            if(!Commit(edits,active))return;
            kept=true;
            assets.Add(still);RefreshMedia();
            Status.Text=$"Inserted a {length:0.###} s freeze. Drag its edges to adjust the hold.";
        }finally{if(!kept)File.Delete(file);}
    }

    void ReverseVideo(){
        if(!CanEdit() || Current is not {Kind:"Video"} c)return;
        MediaTask("Reverse video",(token,update)=>ReverseSource(c,Path.Combine(DataDir,"Derived"),token,update));
    }

    async Task ReverseSource(Clip c,string folder,CancellationToken token,Action<string> update){
        string file=DerivedPath(folder,"Reverse",".mp4");
        bool kept=false;
        try{
            await ReverseRange(c,file,token,update);
            var asset=await Engine.Probe(file,token);
            double length=c.End-c.Start;
            if(asset.Duration+Eps<length || c.Audio && !asset.Audio)throw new IOException("Reversed media did not contain the expected duration or sound.");
            var replacement=WithSource(c,asset) with{Start=0,End=length,Markers=ReverseMarkers(c),Portrait=ReverseTracking(c)};
            token.ThrowIfCancellationRequested();
            if(!Replace(replacement))return;
            kept=true;
            assets.Add(asset);RefreshMedia();
            Status.Text="Reversed video and its embedded audio. Original media retained.";
        }finally{if(!kept)File.Delete(file);}
    }

    static PortraitPath? ReverseTracking(Clip c){
        if(c.Portrait is not {} path)return null;
        var points=new System.Text.StringBuilder();
        for(int i=0;i<=Math.Ceiling((c.End-c.Start)*PortraitPath.Rate);i++){
            var center=path.At(new TransformSpec(0,0,1,1,CropW:0,CropH:0),Math.Max(c.Start,c.End-1d/30-i/(double)PortraitPath.Rate));
            points.Append(((int)Math.Round(center.CropX*65535)).ToString("X4"));
            points.Append(((int)Math.Round(center.CropY*65535)).ToString("X4"));
        }
        return new PortraitPath(0,points.ToString());
    }

    // The ffmpeg reverse filters retain every input frame. Reverse short, fixed-rate
    // windows independently, then join in reverse order with one final AAC encode.
    static async Task ReverseRange(Clip c,string file,CancellationToken token,Action<string> update){
        string dir=Path.Combine(Path.GetDirectoryName(file)!,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            int total=Math.Max(1,(int)Math.Ceiling((c.End-c.Start)*30-Eps));
            var parts=new List<string>();
            var video="scale=w='min(iw,if(gt(iw,ih),2560,1440))':h='min(ih,if(gt(iw,ih),1440,2560))':force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1";
            for(int end=total;end>0;){
                token.ThrowIfCancellationRequested();
                int start=Math.Max(0,end-30);
                int count=end-start;
                string length=MediaSeconds(count/30d);
                string name=$"part{parts.Count}.mov";
                update($"Reversing {100*(total-end)/total}% · {c.Name}");
                var args=new List<string>{"-v","error","-nostdin","-ss",MediaSeconds(c.Start+start/30d),
                    "-t",MediaSeconds(Math.Min(c.End-c.Start,end/30d)-start/30d),"-i",c.FilePath,
                    "-map","0:V:0","-vf",$"{video},format=yuv420p,fps=30:eof_action=pass,tpad=stop_mode=clone:stop={count},trim=end_frame={count},reverse,setpts=N/30/TB",
                    "-c:v","libx264","-preset","veryfast","-crf","16","-bf","0","-threads","4"};
                if(c.Audio)args.AddRange(["-map","0:a:0","-af",$"aresample=48000,aformat=channel_layouts=stereo,apad=whole_len={count*1600},atrim=end_sample={count*1600},areverse,asetpts=N/SR/TB","-c:a","pcm_s16le"]);
                args.AddRange(["-t",length,Path.Combine(dir,name)]);
                await Engine.Execute("ffmpeg",token,args.ToArray());
                parts.Add("file "+name+"\nduration "+length);
                end=start;
            }
            string manifest=Path.Combine(dir,"parts.txt");
            await File.WriteAllLinesAsync(manifest,parts,token);
            await Engine.Execute("ffmpeg",token,"-v","error","-nostdin","-f","concat","-i",manifest,
                "-c:v","copy","-c:a","aac","-b:a","256k","-movflags","+faststart",file);
        }finally{Directory.Delete(dir,true);}
    }
}

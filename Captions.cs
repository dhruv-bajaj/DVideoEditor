using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;
public partial class Editor
{
    record Subtitle(int Number,double At,double End,string Text);
    static readonly UTF8Encoding CaptionEncoding=new(false,true);
    static readonly ArtSpec BaseCaption=new(FontSize:46,Bold:true,Background:"#B0000000",BackgroundFit:"Fit text");
    static string SrtTime(double seconds){
        long ms=(long)Math.Round(seconds*1000);
        return $"{ms/3600000:00}:{ms/60000%60:00}:{ms/1000%60:00},{ms%1000:000}";
    }
    static double SrtPosition(string value){
        if(!Regex.IsMatch(value,@"^[0-9]{2}:[0-5][0-9]:[0-5][0-9],[0-9]{3}$"))
            throw new FormatException("Use HH:MM:SS,mmm timestamps.");
        var p=value.Split(':',',');
        return Frame(int.Parse(p[0])*3600+int.Parse(p[1])*60+int.Parse(p[2])+int.Parse(p[3])/1000d);
    }
    static string CleanCaption(string value){
        var text=value.ReplaceLineEndings("\n").Trim();
        if(text.Length==0 || Regex.IsMatch(text,@"\n[ \t]*\n"))
            throw new FormatException("Enter caption text without blank lines.");
        return text;
    }
    static (List<Subtitle> cues,List<string> errors) ParseSrt(string raw){
        var cues=new List<Subtitle>();
        var errors=new List<string>();
        var blocks=Regex.Split(raw.TrimStart('\uFEFF').ReplaceLineEndings("\n").Trim(),@"\n(?:[ \t]*\n)+");
        for(int i=0;i<blocks.Length;i++){
            var lines=blocks[i].Split('\n',3);
            if(!int.TryParse(lines[0].Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int number)){
                errors.Add($"Block {i+1} has no valid cue number.");continue;
            }
            try{
                if(lines.Length<3)throw new FormatException("Missing times or text.");
                var range=lines[1].Split("-->",StringSplitOptions.TrimEntries);
                if(range.Length!=2)throw new FormatException("Expected a start and end separated by -->.");
                var a=SrtPosition(range[0]);var b=SrtPosition(range[1]);
                if(b<=a)throw new FormatException("End must be at least one frame after start.");
                cues.Add(new(number,a,b,CleanCaption(lines[2])));
            }catch(FormatException ex){errors.Add($"Cue {number} — {ex.Message}");}
        }
        cues.Sort((a,b)=>a.At.CompareTo(b.At));
        for(int i=1;i<cues.Count;i++)
            if(cues[i].At<cues[i-1].End-Eps)errors.Add($"Cues {cues[i-1].Number} and {cues[i].Number} overlap.");
        return (cues,errors);
    }
    static string SrtText(IEnumerable<Clip> source){
        var output=new StringBuilder();
        int n=0;
        foreach(var c in source.OrderBy(c=>c.At)){
            try{
                output.AppendLine((++n).ToString()).AppendLine($"{SrtTime(c.At)} --> {SrtTime(c.Until)}")
                      .AppendLine(CleanCaption(c.Art?.Text??"").ReplaceLineEndings()).AppendLine();
            }catch(FormatException ex){throw new FormatException($"Cue {n} — {ex.Message}");}
        }
        return output.ToString();
    }
    IEnumerable<Clip> CuesFor(int lane)=>clips.Where(c=>c.Track==lane && c.Kind=="Caption").OrderBy(c=>c.At);
    ArtSpec StyleFor(int lane)=>CuesFor(lane).FirstOrDefault(c=>!c.StyleOverride)?.Art??BaseCaption;
    static string CueName(string text)=>text.Split('\n')[0];
    Clip MakeCue(Subtitle cue,int lane,ArtSpec style){
        double dur=cue.End-cue.At;
        return new Clip("",dur,false,0,dur){At=cue.At,Kind="Caption",DisplayName=CueName(cue.Text),Track=lane,
            Art=style with{Text=cue.Text,Rich=""},Box=new TransformSpec(projectWidth*.08,projectHeight*.72,projectWidth*.84,projectHeight*.20)};
    }
    void StyleCaptions(ArtSpec style){
        if(Current is not Clip {Kind:"Caption"} active || Locked(active))return;
        var edits=clips.Select(c=>c.Kind=="Caption" && c.Track==active.Track && !c.StyleOverride && !Locked(c)
            ? c with{Art=style with{Text=c.Art!.Text,Rich=""}}:c).ToList();
        if(!edits.SequenceEqual(clips))Commit(edits,Index);
    }
    int CreateCaptionTrack(IEnumerable<Subtitle> cues){
        if(cues.Any(c=>c.End>MaxSeconds+Eps))throw new InvalidOperationException("Captions must end within four hours.");
        if(tracks.Count>=20)throw new InvalidOperationException("Remove a track before creating another.");
        Remember();
        int id=NewTrack(false);
        tracks[^1]=tracks[^1] with{Name=$"Captions {id}"};
        int first=clips.Count;
        foreach(var cue in cues)clips.Add(MakeCue(cue,id,BaseCaption));
        Select(first);TrackChanged();Rail.ScrollToTop();
        return id;
    }
    async Task<bool> CheckCaptions(string folder){
        const string sample="\uFEFF2\r\n00:00:01,010 --> 00:00:02,000\r\nEnd\r\n\r\n1\r\n00:00:00,000 --> 00:00:01,000\r\nHello\r\n世界\r\n";
        var (cues,errors)=ParseSrt(sample);
        if(errors.Count!=0 || cues.Count!=2 || cues[0].Text!="Hello\n世界" || cues[1].At!=1)return false;
        if(ParseSrt(sample.Replace("01,010","00,890")).errors.Count==0 || ParseSrt("1\nbad\ntext").errors.Count==0)return false;
        var path=Path.Combine(folder,"captions.srt");
        var edited=cues.Select(c=>MakeCue(c,1,BaseCaption)).ToArray();
        edited[1]=edited[1] with{Art=BaseCaption with{Text="Edited"}};
        await File.WriteAllTextAsync(path,SrtText(edited),CaptionEncoding);
        var roundtrip=ParseSrt(CaptionEncoding.GetString(await File.ReadAllBytesAsync(path)));
        return roundtrip.errors.Count==0 && roundtrip.cues[0]==(cues[0] with{Number=1}) && roundtrip.cues[1].Text=="Edited";
    }
    void ReviewClick(object sender,RoutedEventArgs e)=>ReviewCaptions();
    void CaptionsClick(object sender,RoutedEventArgs e){
        var originalSelection=Current;
        var dialog=PanelDialog("Captions",out var panel,630);
        var bar=new WrapPanel();
        var tracksBox=new ComboBox{Width=212,Padding=new Thickness(6),Margin=new Thickness(3)};
        bar.Children.Add(tracksBox);
        panel.Children.Add(bar);
        var list=new ListBox{Height=156,Margin=new Thickness(3,9,3,9)};
        panel.Children.Add(list);
        var times=new WrapPanel();
        panel.Children.Add(times);
        TextBox TimeField(string name){
            times.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5)});
            var f=new TextBox{Width=138,Padding=new Thickness(5)};
            times.Children.Add(f);return f;
        }
        var start=TimeField("Start");
        var end=TimeField("End");
        var text=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Height=76,Padding=new Thickness(7),Margin=new Thickness(3,9,3,9)};
        panel.Children.Add(text);
        var custom=new CheckBox{Content="Keep this cue’s style when changing the track style",Foreground=dialog.Foreground,Margin=new Thickness(4)};
        panel.Children.Add(custom);
        var buttons=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        panel.Children.Add(buttons);
        var note=new TextBlock{Text="Timing uses HH:MM:SS,mmm. A new track is created for each SRT import.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)};
        panel.Children.Add(note);
        int? LaneId()=>tracksBox.SelectedItem is ComboBoxItem {Tag:int id}?id:null;
        int CueIndex()=>list.SelectedItem is ListBoxItem {Tag:int idx}?idx:-1;
        void Prepare(double at){
            list.SelectedIndex=-1;start.Text=SrtTime(Frame(at));end.Text=SrtTime(Frame(at+2));
            text.Clear();custom.IsChecked=false;text.Focus();
        }
        void FillList(int focus=-1){
            list.Items.Clear();
            foreach(int i in Enumerable.Range(0,clips.Count).Where(i=>clips[i].Kind=="Caption" && clips[i].Track==LaneId()).OrderBy(i=>clips[i].At)){
                var c=clips[i];
                var row=new ListBoxItem{Tag=i,Content=$"{SrtTime(c.At)} → {SrtTime(c.Until)}     {CueName(c.Art!.Text)}",Padding=new Thickness(5)};
                list.Items.Add(row);
                if(i==focus)list.SelectedItem=row;
            }
            if(list.SelectedIndex<0 && list.Items.Count>0)list.SelectedIndex=0;
            if(list.SelectedIndex<0)Prepare(cursor);
            else list.ScrollIntoView(list.SelectedItem);
        }
        void FillTracks(int? focus,int index=-1){
            tracksBox.Items.Clear();
            foreach(var t in tracks.Where(t=>CuesFor(t.Id).Any()).OrderByDescending(t=>t.Id)){
                var item=new ComboBoxItem{Tag=t.Id,Content=t.Name+(t.Locked?" (locked)":"")};
                tracksBox.Items.Add(item);
                if(t.Id==focus)tracksBox.SelectedItem=item;
            }
            tracksBox.Items.Add(new ComboBoxItem{Content="New caption track"});
            if(tracksBox.SelectedIndex<0)tracksBox.SelectedIndex=0;
            FillList(index);
        }
        list.SelectionChanged+=(_,_)=>{
            if(CueIndex() is int i && i>=0){
                var c=clips[i];
                start.Text=SrtTime(c.At);end.Text=SrtTime(c.Until);
                text.Text=c.Art!.Text;custom.IsChecked=c.StyleOverride;
                Select(i);
            }
        };
        tracksBox.SelectionChanged+=(_,_)=>FillList();
        void ActionButton(Panel target,string name,Action action){
            AddAction(target,name,()=>{
                try{action();}
                catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Captions");}
            });
        }
        Action? follow=null;
        ActionButton(bar,"From video…",()=>{follow=()=>ImportEmbeddedSubtitles(originalSelection);dialog.Close();});
        ActionButton(bar,"Review cues",()=>{follow=ReviewCaptions;dialog.Close();});
        ActionButton(bar,"Import SRT…",()=>{
            var d=new OpenFileDialog{Filter="SubRip captions|*.srt"};
            if(d.ShowDialog(dialog)!=true)return;
            var (cues,errors)=ParseSrt(CaptionEncoding.GetString(File.ReadAllBytes(d.FileName)));
            if(errors.Count!=0){
                MessageBox.Show(dialog,$"{errors.Count} error(s). No changes made.\n"+string.Join("\n",errors.Take(12)),"Check the SRT file");
                return;
            }
            string summary=$"{cues.Count} cues through {SrtTime(cues[^1].End)}\n\n"+
                string.Join("\n",cues.Take(4).Select(c=>$"{SrtTime(c.At)}   {CueName(c.Text)}"))+"\n\nAdd all cues to a new track?";
            if(cues[^1].End>Duration+Eps)summary="These cues extend the project duration.\n\n"+summary;
            if(MessageBox.Show(dialog,summary,"Import preview",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            int lane=CreateCaptionTrack(cues);
            FillTracks(lane,Index);note.Text=$"Imported {cues.Count} cues.";
        });
        ActionButton(bar,"Export SRT…",()=>{
            if(LaneId() is not int id)throw new InvalidOperationException("Choose a caption track first.");
            var d=new SaveFileDialog{Filter="SubRip captions|*.srt",FileName="Captions.srt"};
            if(d.ShowDialog(dialog)!=true)return;
            if(!d.FileName.EndsWith(".srt",StringComparison.OrdinalIgnoreCase))throw new IOException("Use a .srt filename.");
            File.WriteAllText(d.FileName,SrtText(CuesFor(id)),CaptionEncoding);
            note.Text="Saved "+Path.GetFileName(d.FileName);
        });
        ActionButton(buttons,"New cue",()=>{
            double pos=LaneId() is int lane?CuesFor(lane).Last().Until:cursor;
            Prepare(pos);note.Text="Enter the times and caption, then choose Save cue.";
        });
        ActionButton(buttons,"Save cue",()=>{
            int index=CueIndex();
            var a=SrtPosition(start.Text.Trim());var b=SrtPosition(end.Text.Trim());
            if(b<=a)throw new FormatException("End must be at least one frame after start.");
            var cue=new Subtitle(0,a,b,CleanCaption(text.Text));
            if(LaneId() is not int lane){
                int id=CreateCaptionTrack([cue]);
                FillTracks(id,Index);note.Text="Created caption track.";return;
            }
            if(TrackBy(lane).Locked)throw new InvalidOperationException("Unlock this track first.");
            var next=MakeCue(cue,lane,StyleFor(lane)) with{StyleOverride=custom.IsChecked==true};
            var edits=clips.ToList();
            if(index>=0){
                var old=clips[index];
                var art=next.StyleOverride || !old.StyleOverride ?old.Art!:StyleFor(lane);
                if(Locked(old))throw new InvalidOperationException("Unlock this cue first.");
                edits[index]=next with{Id=old.Id,Box=old.Box,LabelColor=old.LabelColor,Animation=old.Animation,Art=art with{Text=cue.Text,Rich=art.Text==cue.Text?art.Rich:""},
                    Enter=old.Enter,Exit=old.Exit,EnterSeconds=old.EnterSeconds,ExitSeconds=old.ExitSeconds,Ease=old.Ease};
            }else{index=edits.Count;edits.Add(next);}
            if(!Commit(edits,index))throw new InvalidOperationException("Check for overlapping times on this track.");
            FillList(index);note.Text="Cue saved.";
        });
        ActionButton(buttons,"Edit style…",()=>{
            if(CueIndex()<0)throw new InvalidOperationException("Save or select a cue first.");
            Select(CueIndex());dialog.DialogResult=true;
        });
        ActionButton(buttons,"Apply style to all captions",()=>{
            if(CueIndex()<0 || Current?.Art is not {} style)
                throw new InvalidOperationException("Save or select a cue first.");
            if(Locked(Current) || TrackBy(Current.Track).Hidden)
                throw new InvalidOperationException("Unlock and show this caption first.");
            ApplyTextStyle(style,true);
            custom.IsChecked=Current.StyleOverride;
            note.Text=Status.Text;
        });
        ActionButton(buttons,"Delete",()=>{
            if(CueIndex()<0)return;
            int i=CueIndex();var c=clips[i];
            if(Locked(c))throw new InvalidOperationException("Unlock this track first.");
            var edits=clips.ToList();edits.RemoveAt(i);
            if(Commit(edits,-1))FillTracks(c.Track);
        });
        AddAction(buttons,"Close",()=>dialog.DialogResult=false).IsCancel=true;
        FillTracks(Current?.Track,Index);
        if(dialog.ShowDialog()==true){ShowStyle(this,new RoutedEventArgs());StyleGallery();}
        else follow?.Invoke();
    }
}

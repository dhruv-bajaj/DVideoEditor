using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;

public partial class Editor
{
    sealed record EmbeddedStream(int Index,string Codec,string Language,string Title)
    {
        public bool Bitmap=>Codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle" or "xsub";
        public bool Readable=>Codec is "ass" or "ssa" or "eia_608" or "jacosub" or "microdvd" or "mov_text" or "mpl2"
            or "pjs" or "realtext" or "sami" or "srt" or "stl" or "subrip" or "subviewer" or "subviewer1"
            or "text" or "vplayer" or "webvtt";
        public override string ToString()=>$"#{Index}   {Language}   ·   {Codec}"+
            (Title.Length>0?"   ·   "+Title:"")+(Bitmap?"   ·   Image subtitles":"");
    }

    static async Task<EmbeddedStream[]> EmbeddedTracks(string path,CancellationToken token){
        string json=await Engine.Execute("ffprobe",token,"-v","error","-protocol_whitelist","file",
            "-select_streams","s","-show_entries","stream=index,codec_name:stream_tags=language,title","-of","json",path);
        using var doc=JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("streams").EnumerateArray().Select(stream=>{
            string Tag(string name,string fallback)=>stream.TryGetProperty("tags",out var tags) &&
                tags.TryGetProperty(name,out var item) && item.GetString() is string value && value.Length>0
                ?value.ReplaceLineEndings(" "):fallback;
            return new EmbeddedStream(stream.GetProperty("index").GetInt32(),
                stream.TryGetProperty("codec_name",out var codec)?codec.GetString()??"unknown":"unknown",
                Tag("language","und"),Tag("title",""));
        }).ToArray();
    }

    static async Task<List<Subtitle>> ExtractEmbedded(string path,EmbeddedStream stream,Clip? clip,CancellationToken token){
        if(stream.Bitmap)throw new InvalidOperationException("Image subtitles need OCR before import. Choose a text track or import an SRT.");
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".srt");
        try{
            await Engine.Execute("ffmpeg",token,"-nostdin","-v","error","-n","-protocol_whitelist","file",
                "-i",path,"-map",$"0:{stream.Index}","-c:s","srt","-f","srt",temp);
            string text=await File.ReadAllTextAsync(temp,CaptionEncoding,token);
            if(string.IsNullOrWhiteSpace(text))throw new InvalidDataException("This subtitle stream contains no text.");
            var (cues,errors)=ParseSrt(text);
            if(errors.Count>0)throw new InvalidDataException("Cannot import this subtitle track. "+errors[0]);
            var result=new List<Subtitle>();
            foreach(var cue in cues){
                token.ThrowIfCancellationRequested();
                var a=cue.At;
                var b=cue.End;
                if(clip!=null){
                    if(b<=clip.Start || a>=clip.End)continue;
                    a=Math.Max(clip.At,Frame(clip.At+(Math.Max(a,clip.Start)-clip.Start)/clip.Speed));
                    b=Math.Min(clip.Until,Frame(clip.At+(Math.Min(b,clip.End)-clip.Start)/clip.Speed));
                    if(b-a<1d/30-Eps)continue;
                }
                // SRT styling emitted by FFmpeg is not part of the editable caption text.
                var words=Regex.Replace(cue.Text,@"</?(?:b|i|u|s|font)(?:\s+[^>]*)?>|\{\\an[1-9]\}","",RegexOptions.IgnoreCase);
                words=WebUtility.HtmlDecode(words).Trim();
                if(words.Length>0)result.Add(new(cue.Number,a,b,words));
            }
            if(result.Count==0)throw new InvalidDataException("No readable captions in this range. Try another track or the full video.");
            return result;
        }finally{
            try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    void ImportEmbeddedSubtitles()=>ImportEmbeddedSubtitles(Current);
    async void ImportEmbeddedSubtitles(Clip? original){
        Clip? clip=original is {Kind:"Video",Missing:false} selected && File.Exists(selected.FilePath)?selected:null;
        string? path=clip?.FilePath;
        await Run(async ()=>{
            using var cancel=new CancellationTokenSource();
            importing=cancel;
            try{
                while(true){
                    if(path==null){
                        var open=new OpenFileDialog{Title="Choose a video with embedded subtitles",
                            Filter="Videos|*.mp4;*.mkv;*.m4v;*.mov;*.webm;*.avi;*.ts;*.m2ts;*.mpg;*.mpeg;*.vob;*.wmv|All files|*.*"};
                        if(open.ShowDialog(this)!=true){Status.Text="Subtitle import canceled";return;}
                        path=open.FileName;
                    }
                    Status.Text="Reading subtitle tracks… Esc to cancel";
                    var streams=await EmbeddedTracks(path,cancel.Token);
                    var dialog=PanelDialog("Import embedded subtitles",out var panel,560);
                    panel.Children.Add(new TextBlock{Text=Path.GetFileName(path),TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=path});
                    panel.Children.Add(new TextBlock{Style=(Style)FindResource("Note"),Text=clip==null?
                        "Use the full video's timestamps from the start of the project.":
                        "Match the selected clip's position, trim and playback speed."});
                    var list=new ListBox{ItemsSource=streams,MaxHeight=210,Margin=new(3)};
                    if(streams.Length>0)panel.Children.Add(list);
                    var note=new TextBlock{Style=(Style)FindResource("Note")};
                    panel.Children.Add(note);
                    var buttons=new WrapPanel();
                    panel.Children.Add(buttons);
                    var accept=AddAction(buttons,"Import captions",()=>dialog.DialogResult=true);
                    accept.Style=(Style)FindResource("Primary");
                    bool browse=false;
                    AddAction(buttons,"Choose another video…",()=>{browse=true;dialog.Close();});
                    AddAction(buttons,"Cancel",dialog.Close).IsCancel=true;
                    void Describe(){
                        accept.IsEnabled=list.SelectedItem is EmbeddedStream {Readable:true};
                        note.Text=streams.Length==0?"No embedded subtitle tracks found. Text burned into a picture needs OCR.":
                            list.SelectedItem is EmbeddedStream {Bitmap:true}?"This track contains images. OCR is required to convert them to editable text.":
                            !accept.IsEnabled?"The bundled decoder cannot read this track. Choose another track or import an SRT.":
                            "Import plain text and timing onto a new editable caption track. Source styling is omitted.";
                    }
                    list.SelectionChanged+=(_,_)=>Describe();
                    list.SelectedItem=streams.FirstOrDefault(s=>s.Readable)??streams.FirstOrDefault();
                    Describe();
                    if(dialog.ShowDialog()!=true){
                        if(browse){path=null;clip=null;continue;}
                        Status.Text="Subtitle import canceled";return;
                    }
                    Status.Text="Extracting subtitles… Esc to cancel";
                    if(list.SelectedItem is not EmbeddedStream chosen)return;
                    var cues=await ExtractEmbedded(path,chosen,clip,cancel.Token);
                    cancel.Token.ThrowIfCancellationRequested();
                    CreateCaptionTrack(cues);
                    Status.Text=$"Imported {cues.Count} captions from {Path.GetFileName(path)}";
                    return;
                }
            }catch(OperationCanceledException){Status.Text="Subtitle import canceled";}
            finally{importing=null;}
        });
    }

    async Task CheckEmbedded(string dir,Action<bool,string> check){
        string camera=Path.Combine(dir,"camera.mp4");
        string source=Path.Combine(dir,"embedded-test.srt");
        string output=Path.Combine(dir,"embedded-test.mp4");
        await File.WriteAllTextAsync(source,"1\n00:00:00,000 --> 00:00:01,000\nHello 世界\n\n2\n00:00:01,000 --> 00:00:02,000\nSecond\n",CaptionEncoding);
        await Engine.Execute("ffmpeg",default,"-nostdin","-y","-v","error","-i",camera,"-i",source,
            "-map","0:v","-map","0:a","-map","1:s","-c","copy","-c:s","mov_text","-metadata:s:s:0","language=eng",output);
        check((await EmbeddedTracks(camera,default)).Length==0,"detect video without embedded subtitles");
        var track=(await EmbeddedTracks(output,default)).Single();
        check(track.Codec=="mov_text" && track.Language=="eng" && !track.Bitmap &&
            (track with{Codec="hdmv_pgs_subtitle"}).Bitmap,"subtitle language and image-track handling");
        var full=await ExtractEmbedded(output,track,null,default);
        check(full.Count==2 && full[0].Text=="Hello 世界" && full[1].End==2,"embedded UTF-8 text and full video timing");
        var video=(await Engine.Probe(output)) with{At=2,Start=.5,End=1.5,Speed=2};
        ApplyProject([video],[video]);
        int lane=CreateCaptionTrack(await ExtractEmbedded(output,track,video,default));
        var imported=CuesFor(lane).ToArray();
        check(imported.Length==2 && imported[0].At==2 && imported[1].Until==2.5 &&
            imported[0].Until==imported[1].At && imported[1].Art?.Text=="Second","embedded captions match trim, speed and placement");
        Undo(this,new RoutedEventArgs());
        check(clips.Count==1 && tracks.Count==1,"undo embedded caption track");
    }
}

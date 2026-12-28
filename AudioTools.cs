using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Luma;

static class AudioMix
{
    public static bool Audible(Clip c) => c.Audio && !c.Muted && !c.TrackMuted && c.Volume>0;
    static double Gain(Clip c,double time,IEnumerable<Clip> clips,Func<int,bool>? silent=null){
        bool duck=c.Duck && clips.Any(x=>!x.Duck && Audible(x) && !x.Missing && time>=x.At && time<x.Until && silent?.Invoke(x.Track)!=true);
        return Math.Clamp(c.Volume,0,1)*(duck?.25:1);
    }
    public static double Level(Clip c,double time,IEnumerable<Clip> clips,Func<int,bool> silent){
        double value=Gain(c,time,clips,silent);
        if(c.FadeIn>0)value*=Math.Clamp((time-c.At)/Math.Min(c.Length,c.FadeIn),0,1);
        if(c.FadeOut>0)value*=Math.Clamp((c.Until-time)/Math.Min(c.Length,c.FadeOut),0,1);
        return value;
    }

    // Each render segment already splits at every clip start/end. Carry fade phase
    // across unrelated cuts and sample foreground activity inside the first frame.
    public static string Filter(Clip c,IEnumerable<Clip> clips,double offset){
        static string N(double x)=>x.ToString("F9",CultureInfo.InvariantCulture);
        double gain=Gain(c,c.At+offset+1d/60,clips);
        if(c.FadeIn<=0 && c.FadeOut<=0)return gain==1?"":",volume="+N(gain);
        var exp=N(gain);
        if(c.FadeIn>0)exp+=$"*clip((t+{N(offset)})/{N(Math.Min(c.Length,c.FadeIn))},0,1)";
        if(c.FadeOut>0)exp+=$"*clip(({N(c.Length-offset)}-t)/{N(Math.Min(c.Length,c.FadeOut))},0,1)";
        return $",asetpts=PTS-STARTPTS,volume='{exp}':eval=frame";
    }
}

public partial class Editor
{
    bool TrackSilent(int id){
        var t=tracks.Find(x=>x.Id==id);
        return t?.Muted==true || (t?.Solo!=true && tracks.Any(x=>x.Solo));
    }
    void AudioSettings(){
        if(!CanEdit() || Current is not {Audio:true} c)return;
        var dialog=PanelDialog("Clip audio",out var body);
        TextBlock Label(string text){
            var label=new TextBlock{Text=text,Margin=new(3,6,3,3),TextWrapping=TextWrapping.Wrap};
            body.Children.Add(label);
            return label;
        }
        Slider Control(string name,double value,double max,string unit,double step){
            var label=Label("");
            var slider=new Slider{Maximum=max,Value=Math.Clamp(value,0,max),TickFrequency=step,IsSnapToTickEnabled=true,SmallChange=step,Margin=new(3,2,3,8)};
            void Update()=>label.Text=$"{name}   {slider.Value:0.##}{unit}";
            slider.ValueChanged+=(_,_)=>Update();
            Update();
            body.Children.Add(slider);
            return slider;
        }
        var volume=Control("Volume",c.Volume*100,100,"%",1);
        var fadeIn=Control("Fade in",c.FadeIn,c.Length," s",.01);
        var fadeOut=Control("Fade out",c.FadeOut,c.Length," s",.01);
        var duck=new CheckBox{Content="Duck background music",IsChecked=c.Duck,Margin=new(3,8,3,0)};
        body.Children.Add(duck);
        Label("Lower this clip to 25% of its volume while another unmuted foreground clip with audio overlaps.");
        if(c.Muted || TrackSilent(c.Track))Label("This clip is currently muted or excluded by solo.");
        AddAction(body,"Apply",()=>dialog.DialogResult=true).IsDefault=true;
        AddAction(body,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        Remember();
        clips[Index]=c with{Volume=volume.Value/100,FadeIn=fadeIn.Value,FadeOut=fadeOut.Value,Duck=duck.IsChecked==true};
        TrackChanged();
    }
    int? FreeAudioTrack(double at,double until){
        var free=tracks.FirstOrDefault(t=>t.Id<0 && !t.Locked && !TrackSilent(t.Id) &&
            !clips.Any(c=>c.Track==t.Id && c.At<until-Eps && c.Until>at+Eps));
        return free?.Id;
    }
    void DetachAudio(){
        if(!CanEdit() || Current is not {Kind:"Video",Audio:true} c)return;
        var lane=FreeAudioTrack(c.At,c.Until);
        if(lane==null && tracks.Count>=20){Status.Text="Free an audio track first";return;}
        Remember();
        clips[Index]=c with{Muted=true};
        clips.Add(c with{Kind="Audio",Portrait=null,Frame=null,Box=null,Look=null,CircleCrop=false,Muted=false,Track=lane??NewTrack(true),Poster=null,Transition="None"});
        Select(clips.Count-1,Math.Max(0,cursor-c.At));
        ProjectChanged();
        Rail.ScrollToBottom();
        Status.Text="Audio detached • Original video muted";
    }

    [DllImport("winmm.dll",CharSet=CharSet.Unicode)]
    static extern int mciSendString(string command,StringBuilder? result,int size,IntPtr callback);
    [DllImport("winmm.dll",CharSet=CharSet.Unicode)]
    static extern bool mciGetErrorString(int error,StringBuilder text,int size);

    bool recordingVoice;
    async void Voiceover(object sender,RoutedEventArgs e){
        double at=Frame(cursor);
        if(tracks.Count>=20 && FreeAudioTrack(at,double.MaxValue)==null){
            Status.Text="Free an audio track before recording";return;
        }
        var dialog=PanelDialog("Record voiceover",out var panel);
        var info=new TextBlock{Text=$"Record with your default microphone at {Clock(at)}. Playback will stay paused.",TextWrapping=TextWrapping.Wrap,Margin=new(4,2,4,12)};
        panel.Children.Add(info);
        string alias="voice"+Guid.NewGuid().ToString("N")[..10];
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".wav");
        bool opened=false;
        var clock=new Stopwatch();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        timer.Tick+=(_,_)=>info.Text=$"● Recording   {Clock(clock.Elapsed.TotalSeconds)}";
        void Command(string command){
            int error=mciSendString(command,null,0,IntPtr.Zero);
            if(error==0)return;
            var message=new StringBuilder(512);
            mciGetErrorString(error,message,message.Capacity);
            throw new IOException($"Microphone recording failed. {message} Check the default input and Windows microphone permissions.");
        }
        void CloseDevice(){
            timer.Stop();
            clock.Reset();
            if(opened)mciSendString("close "+alias,null,0,IntPtr.Zero);
            opened=false;
            recordingVoice=false;
        }
        Button? record=null;
        record=AddAction(panel,"Start recording",()=>{
            try{
                if(!opened){
                    Command($"open new type waveaudio alias {alias}");
                    opened=true;
                    // Some legacy drivers only support their default recording format.
                    mciSendString($"set {alias} format tag pcm channels 1 samplespersec 44100 bitspersample 16 alignment 2 bytespersec 88200",null,0,IntPtr.Zero);
                    Command("record "+alias);
                    recordingVoice=true;
                    clock.Start();
                    timer.Start();
                    info.Text="● Recording";
                    record!.Content="Stop and save…";
                }else{
                    Command("stop "+alias);
                    Command($"save {alias} \"{temp}\"");
                    CloseDevice();
                    dialog.DialogResult=true;
                }
            }catch(Exception ex){
                CloseDevice();
                info.Text=ex.Message;
                record!.Content="Start recording";
            }
        });
        AddAction(panel,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        dialog.Closed+=(_,_)=>CloseDevice();
        try{
            if(dialog.ShowDialog()!=true)return;
            var save=new SaveFileDialog{Filter="Wave audio|*.wav",FileName=$"Voiceover {DateTime.Now:yyyyMMdd-HHmmss}.wav",OverwritePrompt=false};
            while(save.ShowDialog(this)==true){
                if(File.Exists(save.FileName)){MessageBox.Show(this,"Choose a new filename to preserve existing media.");continue;}
                try{File.Copy(temp,save.FileName);}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                    MessageBox.Show(this,ex.Message,"Choose another location");
                    continue;
                }
                await Run(()=>AddVoiceover(save.FileName,at));
                break;
            }
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"Cannot save voiceover");}
        finally{
            CloseDevice();
            try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    readonly Dictionary<(string,string),byte[]> waveCache=new();
    async Task AddVoiceover(string path,double at){
        var c=await Engine.Probe(path);
        if(c.Length<1d/30)throw new IOException("Recording too short. Try recording again.");
        if(at+c.Length>MaxSeconds+Eps)throw new IOException("WAV saved. Trim it to fit within the four-hour timeline before importing.");
        var lane=FreeAudioTrack(at,at+c.Length);
        Remember();
        assets.Add(c);
        clips.Add(c with{At=at,Track=lane??NewTrack(true)});
        RefreshMedia();
        Select(clips.Count-1);
        ProjectChanged();
        Rail.ScrollToBottom();
        Status.Text="Voiceover added";
    }

    readonly SemaphoreSlim waveWorkers=new(2);
    readonly CancellationTokenSource waveStop=new();
    const int PeaksPerSecond=50;

    static async Task<byte[]> ReadPeaks(string path,CancellationToken token){
        var options=new ProcessStartInfo(Engine.Resolve("ffmpeg")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(string arg in new[]{"-nostdin","-v","error","-i",path,"-map","0:a:0","-ac","1","-ar","8000","-f","u8","pipe:1"})
            options.ArgumentList.Add(arg);
        using var ff=Process.Start(options)??throw new IOException("Waveform decoder unavailable");
        using var cancel=token.Register(()=>{
            try{if(!ff.HasExited)ff.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        });
        var errors=ff.StandardError.ReadToEndAsync();
        var peaks=new List<byte>();
        var data=new byte[16384];
        int samples=0,peak=0,count;
        while((count=await ff.StandardOutput.BaseStream.ReadAsync(data,token).ConfigureAwait(false))>0){
            for(int i=0;i<count;i++){
                peak=Math.Max(peak,Math.Abs(data[i]-128));
                if(++samples==8000/PeaksPerSecond){
                    peaks.Add((byte)peak);
                    samples=peak=0;
                }
            }
        }
        if(samples>0)peaks.Add((byte)peak);
        await ff.WaitForExitAsync(token).ConfigureAwait(false);
        await errors.ConfigureAwait(false);
        return peaks.ToArray();
    }
    async Task CachePeaks((string id,string path) key){
        var token=waveStop.Token;
        try{
            await waveWorkers.WaitAsync(token);
            try{
                var peaks=await Task.Run(()=>ReadPeaks(key.path,token),token);
                if(token.IsCancellationRequested)return;
                waveCache[key]=peaks;
                DrawLane();
            }finally{waveWorkers.Release();}
        }catch(OperationCanceledException){}
        catch(Exception ex){Debug.WriteLine(ex);}
    }
    void DrawWaveform(Grid strip,Clip c,double width,double visibleStart,double visibleEnd){
        if(!c.Audio || c.Missing || width<=0 || visibleEnd<=visibleStart)return;
        var key=(c.Id,c.FilePath);
        if(!waveCache.TryGetValue(key,out var peaks)){
            waveCache[key]=[];
            _=CachePeaks(key);
            return;
        }
        if(peaks.Length==0)return;
        bool audio=c.Kind=="Audio";
        bool quiet=TrackSilent(c.Track)||!AudioMix.Audible(c);
        double height=audio?Row-24:Math.Clamp(Row*.33,12,23);
        double center=height/2;
        var graph=new StreamGeometry();
        double offset=c.Start*PeaksPerSecond,step=(c.End-c.Start)*PeaksPerSecond/width;
        using(var g=graph.Open()){
            for(double x=Math.Floor(visibleStart/2)*2;x<visibleEnd;x+=2){
                int start=(int)(offset+x*step);
                int end=Math.Min(peaks.Length,(int)Math.Ceiling(offset+(x+2)*step));
                int peak=0;
                for(int i=start;i<end;i++)peak=Math.Max(peak,(int)peaks[i]);
                double h=Math.Max(.6,(center-1)*Math.Sqrt(peak/128d));
                g.BeginFigure(new(x,center-h),false,false);
                g.LineTo(new(x,center+h),true,false);
            }
        }
        graph.Freeze();
        strip.Children.Add(new Border{
            Height=height,VerticalAlignment=VerticalAlignment.Top,Background=audio?Brushes.Transparent:ColorOf("#990B1721"),
            Child=new System.Windows.Shapes.Path{Data=graph,Stroke=audio
                ?(quiet?LaneColor("#90A7A3","#677975"):LaneColor("#76EBB2","#13745B"))
                :ColorOf(quiet?"#9CAABA":"#A4D8FF"),StrokeThickness=1.5,Stretch=Stretch.None}
        });
    }
}

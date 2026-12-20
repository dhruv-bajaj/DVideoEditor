using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Luma;

public record Clip(string FilePath, double Duration, bool Audio, double Start, double End)
{
    [JsonIgnore] public BitmapImage? Poster {get; init;}
    public string Name => Path.GetFileName(FilePath);
    public double Length => End-Start;
    public string Label => $"{Length:0.0} s   •   {Start:0.0} – {End:0.0}";
}

public partial class Editor : Window
{
    readonly ObservableCollection<Clip> clips = new();
    readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(32) };
    bool playing, ready, advance;
    double sourceTime;
    int Index { get; set; } = -1;
    Clip? Current => Index>=0 && Index<clips.Count ? clips[Index] : null;
    double Position => Screen.Position.TotalSeconds;

    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        if(args.Length==3 && args[0]=="--test"){
            var sample=Engine.Probe(args[1]).GetAwaiter().GetResult();
            Engine.Render([sample with {End=0.6},sample with {Start=0.2,End=1}],args[2]).GetAwaiter().GetResult();
            return;
        }
        var app=new Application();
        var window=new Editor();
        if(args.Length==2 && args[0]=="--preview-test"){
            window.Loaded+=async (_,_)=>{
                await window.LoadVideos([args[1]]);
                for(int i=0;i<50 && !window.ready;i++)await Task.Delay(100);
                window.StartPlayback();
                await Task.Delay(500);
                bool ok=window.ready && window.Position>0;
                window.Pause();
                window.SeekProject(.5);
                window.Split(window,new RoutedEventArgs());
                app.Shutdown(ok && window.CheckTimeline()?0:1);
            };
        }
        Environment.ExitCode=app.Run(window);
    }
    public Editor()
    {
        InitializeComponent();
        SetupTimeline();
        timer.Tick+=(_,_)=>{
            if(!ready || Current is not Clip c)return;
            if(playing && Position>=c.End){ Next(); return; }
            if(playing){
                sourceTime=Math.Clamp(Position,c.Start,c.End);
                ShowHead(true);
            }
        };
        timer.Start();
    }

    async Task Run(Func<Task> action)
    {
        Workspace.IsEnabled=false;
        AllowDrop=false;
        Pause();
        try { await action(); }
        catch(Exception ex){ Status.Text="Action failed"; MessageBox.Show(this,ex.Message,"Luma Studio"); }
        finally { Workspace.IsEnabled=true; AllowDrop=true; }
    }

    async void Import(object sender,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Multiselect=true,Filter="Video|*.mp4;*.mov;*.m4v;*.wmv;*.avi;*.mkv;*.webm|All files|*.*"};
        if(d.ShowDialog()==true) await LoadVideos(d.FileNames);
    }
    async void Dropped(object sender, DragEventArgs e)
    {
        if(e.Data.GetData(DataFormats.FileDrop) is string[] files) await LoadVideos(files);
    }
    Task LoadVideos(string[] paths)=>Run(async ()=>{
        foreach(var path in paths){
            Status.Text="Importing "+Path.GetFileName(path);
            var c=await Engine.Probe(path);
            Library.Items.Add(c);
            clips.Add(c);
            if(Index<0) Select(0);
        }
        Status.Text="Imported "+paths.Length+" video(s)";
    });
    void AddAgain(object sender,MouseButtonEventArgs e)
    {
        if(Library.SelectedItem is Clip c){ clips.Add(c with {}); Select(clips.Count-1); }
    }
    void Select(int i, double offset=0, bool play=false)
    {
        Pause();
        Index=i;
        advance=play;
        sourceTime=Current is Clip selected ? selected.Start+Math.Clamp(offset,0,selected.Length) : 0;
        DrawLane();
        ShowHead(true);
        ready=false;
        Screen.Close();
        Screen.Source=null;
        Welcome.Visibility=Current==null?Visibility.Visible:Visibility.Hidden;
        Caption.Text=Current?.Name??"Preview";
        if(Current is not Clip c)return;
        Screen.Source=new Uri(c.FilePath);
        Screen.Pause();
    }
    void Opened(object sender,RoutedEventArgs e)
    {
        if(Current is not Clip c)return;
        Screen.Position=TimeSpan.FromSeconds(sourceTime);
        ready=true;
        if(advance){ advance=false; StartPlayback(); }
    }
    void Failed(object sender,ExceptionRoutedEventArgs e)
    {
        ready=advance=false;
        Pause();
        Status.Text="Preview unavailable. Try H.264 MP4.";
    }
    void Pause(){advance=playing=false; Screen.Pause(); PlayButton.Content="▶";}
    void StartPlayback(){playing=true; Screen.Play(); PlayButton.Content="Ⅱ";}
    void Play(object sender,RoutedEventArgs e)
    {
        if(!ready || Current is not Clip c)return;
        if(playing){Pause();return;}
        if(sourceTime>=c.End-.001){
            Select(Index==clips.Count-1?0:Index+1,0,true);
            return;
        }
        StartPlayback();
    }
    void Ended(object sender,RoutedEventArgs e){if(playing)Next();}
    void Next()
    {
        Pause();
        if(Index+1<clips.Count)Select(Index+1,0,true);
        else if(Current is Clip c){sourceTime=c.End; ShowHead(true);}
    }
    void Keys(object sender,KeyEventArgs e)
    {
        if(!Workspace.IsEnabled || Lane.IsMouseCaptured)return;
        switch(e.Key){
            case Key.Space: Play(this,e); break;
            case Key.S: Split(this,e); break;
            case Key.Delete: Remove(this,e); break;
            case Key.Left: SeekProject(ProjectTime-1d/30); break;
            case Key.Right: SeekProject(ProjectTime+1d/30); break;
            default:return;
        }
        e.Handled=true;
    }
    void MoveTo(int target){
        if(Index<0 || target<0 || target>=clips.Count || target==Index)return;
        clips.Move(Index,target);
        Select(target);
    }
    void LeftClip(object sender,RoutedEventArgs e)=>MoveTo(Index-1);
    void RightClip(object sender,RoutedEventArgs e)=>MoveTo(Index+1);
    void Remove(object sender,RoutedEventArgs e)
    {
        int i=Index;
        if(i<0)return;
        clips.RemoveAt(i);
        Select(Math.Min(i,clips.Count-1));
    }
    void Duplicate(object sender,RoutedEventArgs e)
    {
        if(Current is Clip c){int i=Index+1; clips.Insert(i,c with {});Select(i);}
    }
    void Replace(Clip c)
    {
        int i=Index;
        Select(-1);
        clips[i]=c;
        Select(i);
    }
    void Split(object sender,RoutedEventArgs e)
    {
        double t=sourceTime;
        if(Current is Clip c && t-c.Start>.05 && c.End-t>.05){
            int i=Index+1;
            Replace(c with {End=t});
            clips.Insert(i,c with {Start=t});
            Select(i);
        }else Status.Text="Move the playhead inside a clip to split.";
    }
    void TrimStart(object sender,RoutedEventArgs e){
        if(Current is Clip c && c.End-sourceTime>.05)Replace(c with {Start=sourceTime});
    }
    void TrimEnd(object sender,RoutedEventArgs e){
        if(Current is Clip c && sourceTime-c.Start>.05)Replace(c with {End=sourceTime});
    }
    void Reset(object sender,RoutedEventArgs e){
        if(Current is Clip c)Replace(c with {Start=0,End=c.Duration});
    }
    async void Save(object sender,RoutedEventArgs e)
    {
        var d=new SaveFileDialog{Filter="Luma project|*.luma"};
        if(d.ShowDialog()==true)await Run(async ()=>{
            await File.WriteAllTextAsync(d.FileName,JsonSerializer.Serialize(clips));
            Status.Text="Project saved";
        });
    }
    async void Open(object sender,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Filter="Luma project|*.luma"};
        if(d.ShowDialog()!=true)return;
        if(clips.Count>0 && MessageBox.Show("Replace the timeline and discard unsaved edits?","Open project",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        await Run(async ()=>{
            Status.Text="Opening project…";
            var saved=JsonSerializer.Deserialize<Clip[]>(await File.ReadAllTextAsync(d.FileName))??throw new InvalidDataException();
            var assets=new Dictionary<string,Clip>();
            foreach(var c in saved){
                if(!assets.ContainsKey(c.FilePath))assets[c.FilePath]=await Engine.Probe(c.FilePath);
                if(c.Start<0 || c.End<=c.Start || c.End>assets[c.FilePath].Duration+.01)throw new InvalidDataException("Invalid trim range");
            }
            Select(-1); clips.Clear(); Library.Items.Clear();
            foreach(var asset in assets.Values)Library.Items.Add(asset);
            foreach(var c in saved)clips.Add(assets[c.FilePath] with {Start=c.Start,End=c.End});
            if(clips.Count>0)Select(0);
            Status.Text="Project loaded";
        });
    }
    async void Export(object sender,RoutedEventArgs e)
    {
        if(clips.Count==0){Status.Text="Import video first";return;}
        var d=new SaveFileDialog{Filter="MP4 video|*.mp4",FileName="My video.mp4"};
        if(d.ShowDialog()!=true)return;
        await Run(async ()=>{
            if(Library.Items.Cast<Clip>().Any(c=>string.Equals(c.FilePath,d.FileName,StringComparison.OrdinalIgnoreCase)))throw new IOException("Choose a different file from your source.");
            Status.Text="Exporting 1080p…";
            await Engine.Render(clips.ToArray(),d.FileName);
            Status.Text="Exported "+Path.GetFileName(d.FileName);
        });
    }
}

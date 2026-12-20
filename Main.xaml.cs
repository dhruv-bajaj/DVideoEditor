using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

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
    public string Kind {get; init;}="Video";
    public string Id {get; init;}=Guid.NewGuid().ToString("N");
    public bool Missing {get; init;}
    public string? DisplayName {get; init;}
    [JsonIgnore] public string Name => DisplayName??Path.GetFileName(FilePath);
    [JsonIgnore] public double Length => End-Start;
    [JsonIgnore] public string Label => Missing ? "Missing • Relink" : $"{Kind}   •   {Length:0.##} s";
}

public partial class Editor : Window
{
    readonly ObservableCollection<Clip> clips = new();
    readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(32) };
    bool playing, ready, advance;
    double sourceTime;
    int Index { get; set; } = -1;
    Clip? Current => Index>=0 && Index<clips.Count ? clips[Index] : null;
    readonly Stopwatch stillClock=new();
    bool staticFrame => Current?.Kind is "Image" or "Background";
    double stillStart;
    double Position => staticFrame ? stillStart+stillClock.Elapsed.TotalSeconds : Screen.Position.TotalSeconds;
    readonly bool testing;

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
        var window=new Editor(args.Length>0 && args[0] is "--preview-test" or "--r1-test");
        if(args.Length==2 && args[0]=="--r1-test")window.Loaded+=async (_,_)=>await window.TestR1(args[1]);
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
    public Editor(bool smoke=false)
    {
        testing=smoke;
        InitializeComponent();
        SetupTimeline();
        SetupLibrary();
        UpdateStage();
        if(!testing)InitProjects();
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
        catch(Exception ex){ if(testing)throw; Status.Text="Action failed"; MessageBox.Show(this,ex.Message,"Luma Studio"); }
        finally { Workspace.IsEnabled=true; AllowDrop=true; }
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
        Still.Source=null;
        Welcome.Visibility=Current==null?Visibility.Visible:Visibility.Hidden;
        Caption.Text=Current?.Name??"Preview";
        if(Current is not Clip c)return;
        if(c.Missing || (c.Kind!="Background" && !File.Exists(c.FilePath))){
            Status.Text="Missing media • Select the item in Media and choose Relink";
            Caption.Text="Missing • "+c.Name;
            return;
        }
        if(staticFrame){
            if(c.Kind=="Image")Still.Source=PreviewStill(c);
            ready=true;
            if(advance)StartPlayback();
            return;
        }
        Screen.Source=new Uri(c.FilePath);
        Screen.Pause();
    }
    // Load only the selected still at preview size. Thumbnails stay inexpensive in history.
    static BitmapImage? PreviewStill(Clip image){
        try{
            using var stream=File.OpenRead(image.FilePath);
            var frame=new BitmapImage();
            frame.BeginInit();
            frame.CacheOption=BitmapCacheOption.OnLoad;
            if(image.Poster?.PixelWidth>=image.Poster?.PixelHeight)frame.DecodePixelWidth=1920;
            else frame.DecodePixelHeight=1920;
            frame.StreamSource=stream;
            frame.EndInit();
            frame.Freeze();
            return frame;
        }catch(Exception){return image.Poster;}
    }

    void Opened(object sender,RoutedEventArgs e)
    {
        if(Current is not Clip c || staticFrame)return;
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
    void Pause(){advance=playing=false; stillClock.Stop(); if(Screen.Source!=null)Screen.Pause(); PlayButton.Content="▶";}
    void StartPlayback(){advance=false; playing=true; if(staticFrame){ stillStart=sourceTime; stillClock.Restart(); } else Screen.Play(); PlayButton.Content="Ⅱ";}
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
        if(e.Key==Key.Escape && importing!=null){importing.Cancel();return;}
        if(!Workspace.IsEnabled || Lane.IsMouseCaptured || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)return;
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){
            switch(e.Key){
                case Key.Z when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift):case Key.Y: Redo(this,e);break;
                case Key.Z: Undo(this,e);break;
                case Key.S when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): Save(this,e);break;
                case Key.S: SaveNow(this,e);break;
                case Key.N: NewProject(this,e);break;
                case Key.O: Open(this,e);break;
                default:return;
            }
            e.Handled=true;
            return;
        }
        switch(e.Key){
            case Key.Space: Play(this,e); break;
            case Key.S: Split(this,e); break;
            case Key.Back: case Key.Delete: Remove(this,e); break;
            case Key.Left: SeekProject(ProjectTime-1d/30); break;
            case Key.Right: SeekProject(ProjectTime+1d/30); break;
            default:return;
        }
        e.Handled=true;
    }
    void MoveTo(int target){
        if(Index<0 || target<0 || target>=clips.Count || target==Index)return;
        Remember();
        clips.Move(Index,target);
        Select(target);
    }
    void LeftClip(object sender,RoutedEventArgs e)=>MoveTo(Index-1);
    void RightClip(object sender,RoutedEventArgs e)=>MoveTo(Index+1);
    void Remove(object sender,RoutedEventArgs e)
    {
        int i=Index;
        if(i<0)return;
        Remember();
        clips.RemoveAt(i);
        Select(Math.Min(i,clips.Count-1));
    }
    void Duplicate(object sender,RoutedEventArgs e)
    {
        if(Current is Clip c){Remember();int i=Index+1; clips.Insert(i,c with {});Select(i);}
    }
    void Replace(Clip c)
    {
        Remember();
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
    async void Export(object sender,RoutedEventArgs e)
    {
        if(clips.Count==0){Status.Text="Add media first";return;}
        var d=new SaveFileDialog{Filter="MP4 video|*.mp4",FileName="My video.mp4"};
        if(d.ShowDialog()!=true)return;
        await Run(async ()=>{
            if(!d.FileName.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase))throw new IOException("Choose a filename ending in .mp4.");
            if(clips.Any(c=>c.Missing || (c.Kind!="Background" && !File.Exists(c.FilePath))))throw new IOException("Relink missing media before exporting.");
            if(assets.Any(c=>string.Equals(c.FilePath,d.FileName,StringComparison.OrdinalIgnoreCase)))throw new IOException("Choose a different file from your source.");
            Status.Text=$"Exporting {projectWidth} × {projectHeight}…";
            await Engine.Render(clips.ToArray(),d.FileName,projectWidth,projectHeight,background);
            Status.Text="Exported "+Path.GetFileName(d.FileName);
        });
    }
}

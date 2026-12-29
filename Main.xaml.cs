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

public record TrackInfo(int Id,string Name,bool Locked=false,bool Hidden=false,bool Muted=false,bool Solo=false);

public record Clip(string FilePath, double Duration, bool Audio, double Start, double End)
{
    public TransformSpec? Box {get;init;}
    public Framing? Frame {get;init;}
    public MediaDecor? Decor {get;init;}
    public PortraitPath? Portrait {get;init;}
    public VisualAdjustments? Look {get;init;}
    public bool CircleCrop {get;init;}
    public string FrameShape {get;init;}="Rectangle";
    public int? LayerOrder {get;init;}
    public bool LayerHidden {get;init;}
    public bool PositionLocked {get;init;}
    public Guid? GroupId {get;init;}
    public Guid? LinkId {get;init;}
    [JsonIgnore] public int ZOrder=>LayerOrder??(Track*65536);
    public double GifPeriod {get;init;}
    public ArtSpec? Art {get;init;}
    public TextAnimation? Animation {get;init;}
    public bool StyleOverride {get;init;}
    public string LabelColor {get;init;}="";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public EditMarker[]? Markers {get;init;}
    public string Slot {get;init;}="";
    public string Enter {get;init;}="None";
    public string Exit {get;init;}="None";
    public double EnterSeconds {get;init;}=.5;
    public double ExitSeconds {get;init;}=.5;
    public bool Ease {get;init;}=true;
    public bool IsLocked {get;init;}
    public double Volume {get;init;}=1;
    public double FadeIn {get;init;}
    public double FadeOut {get;init;}
    public bool Duck {get;init;}
    public string Transition {get;init;}="None";
    public double TransitionSeconds {get;init;}=.5;
    public string Direction {get;init;}="Left";
    public string FadeColor {get;init;}="#000000";
    public double Intensity {get;init;}=1;
    public bool TransitionEase {get;init;}
    [JsonIgnore] public bool Graphic=>Kind is "Text" or "Shape" or "Caption";
    [JsonIgnore] public bool SourceFile=>Kind is "Video" or "Audio" or "Image";
    public TransformSpec Bounds(int width,int height)=>Box??new(0,0,width,height);
    [JsonIgnore] public BitmapImage? Poster {get; init;}
    public string Kind {get; init;}="Video";
    public string Id {get; init;}=Guid.NewGuid().ToString("N");
    public bool Missing {get; init;}
    public string? DisplayName {get; init;}
    [JsonIgnore] public string Name => DisplayName??Path.GetFileName(FilePath);
    public double Speed {get; init;}=1;
    public int Track {get; init;}
    public double At {get; init;}
    public bool Muted {get; init;}
    [JsonIgnore] public bool Hidden {get; init;}
    [JsonIgnore] public bool TrackMuted {get; init;}
    [JsonIgnore] public double Length => (End-Start)/Speed;
    [JsonIgnore] public double Until => At+Length;
    [JsonIgnore] public string Label => Missing ? "Missing • Relink" : $"{Kind}   •   {Length:0.##} s";
}

public partial class Editor : Window
{
    internal const double MaxSeconds=4*60*60;
    readonly ObservableCollection<Clip> clips = new();
    readonly List<TrackInfo> tracks=[new(0,"Main video")];
    readonly HashSet<int> selection=new();
    double cursor;
    int Index {get;set;}=-1;
    Clip? Current=>Index>=0 && Index<clips.Count?clips[Index]:null;
    double sourceTime=>Current is Clip c?Math.Clamp(c.Start+(cursor-c.At)*c.Speed,c.Start,c.End):0;
    readonly bool testing;

    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        if(args.Length==2 && args[0]=="--duration-test"){
            var path=Path.Combine(args[1],"four-hours.mp4");
            if(File.Exists(path))throw new IOException("Choose a fresh test directory.");
            var still=new Clip("",MaxSeconds,false,0,MaxSeconds){Kind="Background"};
            Engine.Render([still],path,64,36,"#316494","Low").GetAwaiter().GetResult();
            return;
        }
        if(args.Length==3 && args[0]=="--test"){
            var sample=Engine.Probe(args[1]).GetAwaiter().GetResult();
            Engine.Render([sample with {End=0.6},sample with {At=.6,Start=0.2,End=1}],args[2]).GetAwaiter().GetResult();
            return;
        }
        var app=new Application();
        InstallTheme(app);
        int suite=args.Length==2?Array.IndexOf(new[]{"--r2-test","--r3-test","--r4-test","--r5-test","--r6-test","--r7-test"},args[0]):-1;
        bool visualTest=args.Length==2 && args[0] is "--r8-test" or "--r9-test";
        string? project=args.Length==1 && args[0].EndsWith(".dvideo",StringComparison.OrdinalIgnoreCase)?args[0]:null;
        var window=new Editor(visualTest || suite>=0 || (args.Length>0 && args[0]=="--preview-test"),project);
        if(visualTest)window.Loaded+=async (_,_)=>await window.TestVisuals(args[1],args[0]=="--r9-test");
        if(suite>=0)window.Loaded+=async (_,_)=>await window.TestR3(args[1],suite>=2,suite>=3,suite>=4,suite>=5);
        if(args.Length==2 && args[0]=="--preview-test"){
            window.Loaded+=async (_,_)=>{
                await window.LoadVideos([args[1]]);
                for(int i=0;i<50 && !window.ready;i++)await Task.Delay(100);
                window.StartPlayback();
                await Task.Delay(500);
                bool ok=window.ready && window.cursor>0;
                window.Pause();
                window.SeekProject(.5);
                window.Split(window,new RoutedEventArgs());
                app.Shutdown(ok && window.clips.Count==2 && window.clips[1].At==.5?0:1);
            };
        }
        Environment.ExitCode=app.Run(window);
    }
    public Editor(bool smoke=false,string? project=null)
    {
        testing=smoke;
        LoadPalette();
        InitializeComponent();
        SetupStudio();
        SetupCanvasTools();
        SetupTitles();
        SetupComposition();
        SetupGestures();
        SetupPerformance();
        SetupPlayback();
        SetupTimeline();
        SetupLibrary();
        UpdateStage();
        if(!testing){InitProjects(project);InitExportJobs();}

    }

    async Task Run(Func<Task> action)
    {
        Workspace.IsEnabled=false;
        AllowDrop=false;
        Pause();
        try { await action(); }
        catch(Exception ex){ if(testing)throw; Status.Text="Action failed"; MessageBox.Show(this,ex.Message,"DVideoEditor"); }
        finally { Workspace.IsEnabled=true; AllowDrop=true; }
    }

    void Select(int i,double offset=0){
        Pause();
        selection.Clear();
        Index=i;
        if(Current is Clip c){
            selection.Add(i);
            cursor=c.At+Math.Clamp(offset,0,c.Length);
        }else cursor=Math.Min(cursor,Duration);
        DrawLane();
        UpdateInspector();
        ShowHead(true);
        RefreshPreview(true);
    }
    static BitmapSource? PreviewStill(Clip image)=>StillCache.Get(image);

    void Keys(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape && exporting!=null && exportMonitor?.IsVisible==true){exporting.Cancel();return;}
        if(e.Key==Key.Escape && importing!=null){importing.Cancel();return;}
        if(!Workspace.IsEnabled || Lane.IsMouseCaptured || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)return;
        if(Keyboard.FocusedElement is ComboBox {IsDropDownOpen:true})return;
        if(CanvasKey(e)){e.Handled=true;return;}
        if(Shortcut(e)){e.Handled=true;return;}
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
            case Key.Home: SeekProject(0);break;
            case Key.End: SeekProject(Duration);break;
            case Key.F10: TogglePreview(this,e);break;
            case Key.F11: Fullscreen(this,e);break;
            case Key.Space: Play(this,e); break;
            case Key.S: Split(this,e); break;
            case Key.Back: case Key.Delete: Remove(this,e); break;
            case Key.Left: SeekProject(cursor-1d/30); break;
            case Key.Right: SeekProject(cursor+1d/30); break;
            default:return;
        }
        e.Handled=true;
    }
}

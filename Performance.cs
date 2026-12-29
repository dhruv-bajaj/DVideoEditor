using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luma;

internal sealed record PerformancePrefs {
    public string Quality {get;init;}="Auto";
    public string Graphics {get;init;}="Auto";
    public bool HardwareDecode {get;init;}=true;
    public bool FullPaused {get;init;}=true;
    public bool Monitor {get;init;}=true;
    public bool Compatibility {get;init;}
    public bool AutoProxy {get;init;}=true;
    public bool UseProxies {get;init;}=true;
    public int ProxyHeight {get;init;}=720;
    public int ProxyThreshold {get;init;}=1080;
    public bool BackgroundCache {get;init;}=true;
    public int RamMB {get;init;}=DefaultRam;
    public int DiskGB {get;init;}=10;
    public int ProxyGB {get;init;}=10;
    public string CacheRoot {get;init;}=DefaultRoot;
    internal static int DefaultRam=>GC.GetGCMemoryInfo().TotalAvailableMemoryBytes>=16L*1024*1024*1024?2048:512;
    internal static string DefaultRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DVideoEditor","PreviewCache");
}

public partial class Editor {
    PerformancePrefs Perf=new();
    static readonly string[] PreviewQualities=["Auto","Full","Half","Quarter"];
    static readonly string[] Adapters=["Auto","NVIDIA","AMD","Intel","CPU"];
    static string PerfFile=>Path.Combine(DataDir,"performance.json");
    bool performanceReady,changingQuality;
    readonly DispatcherTimer statsTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    static PerformancePrefs NormalizePerf(PerformancePrefs p){
        bool ValidRoot(string path)=>!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
            string.Equals(Path.GetFileName(path),"PreviewCache",StringComparison.OrdinalIgnoreCase);
        return p with{
            Quality=PreviewQualities.Contains(p.Quality)?p.Quality:"Auto",
            Graphics=Adapters.Contains(p.Graphics)?p.Graphics:"Auto",
            RamMB=p.RamMB is 128 or 256 or 512 or 1024 or 2048 or 4096?p.RamMB:PerformancePrefs.DefaultRam,
            DiskGB=p.DiskGB is 1 or 5 or 10 or 20 or 50?p.DiskGB:10,
            ProxyGB=p.ProxyGB is 1 or 5 or 10 or 20 or 50?p.ProxyGB:10,
            ProxyHeight=p.ProxyHeight is 360 or 540 or 720 or 1080?p.ProxyHeight:720,
            ProxyThreshold=p.ProxyThreshold is 720 or 1080 or 1440 or 2160?p.ProxyThreshold:1080,
            CacheRoot=ValidRoot(p.CacheRoot)?p.CacheRoot:PerformancePrefs.DefaultRoot
        };
    }
    void SetupPerformance(){
        if(testing)Perf=Perf with{Compatibility=true,AutoProxy=false,BackgroundCache=false,UseProxies=false,HardwareDecode=false};
        else try{
            if(File.Exists(PerfFile))Perf=NormalizePerf(JsonSerializer.Deserialize<PerformancePrefs>(File.ReadAllText(PerfFile))??new());
        }catch(Exception){Status.Text="Could not read performance settings. Using defaults.";}
        QualityPick.ItemsSource=PreviewQualities;
        QualityPick.SelectedItem=Perf.Quality;
        QualityPick.SelectionChanged+=(_,_)=>{
            if(changingQuality || QualityPick.SelectedItem is not string q)return;
            Perf=Perf with{Quality=q};autoLevel=1;SavePerf();UpdatePreviewQuality(true);
        };
        InitializeRenderCache();
        performanceReady=true;
        statsTimer.Tick+=(_,_)=>DisplayPerformance();
        statsTimer.Start();
        Closed+=(_,_)=>{
            performanceReady=false;statsTimer.Stop();StopProxies();StopRenderCache();ResetSection();
        };
        DisplayPerformance();
    }
    void SavePerf(){
        if(testing)return;
        try{AtomicWrite(PerfFile,Perf);}
        catch(Exception ex){Status.Text="Performance changes apply until exit. "+ex.Message;}
    }
    void ResetPreviewPlayers(){
        ResetSection();
        foreach(var l in layers.Values.Concat(upcoming.Values))ReleaseLayer(l);
        layers.Clear();upcoming.Clear();
        ClearVideoFrames();
        RefreshPreview(true);
    }
    void ProxyReady(string original){
        if(!playing && performanceReady && Perf.UseProxies && !Perf.FullPaused &&
           layers.Values.Any(l=>l.Clip.FilePath==original))ResetPreviewPlayers();
    }
    void InstallPerformance(PerformancePrefs next){
        Pause();StopProxies();
        Perf=NormalizePerf(next);
        changingQuality=true;QualityPick.SelectedItem=Perf.Quality;changingQuality=false;
        autoLevel=1;SavePerf();
        ResetPreviewPlayers();
        RenderCacheChanged();QueueAutoProxies();DisplayPerformance();DrawLane();
    }
    void ShowPerformance(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("Performance",out var body,Math.Min(740,SystemParameters.WorkArea.Width-24));
        var content=new StackPanel();
        body.Children.Add(new ScrollViewer{Content=content,MaxHeight=Math.Max(295,SystemParameters.WorkArea.Height-210),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var cols=new UniformGrid{Columns=2,Rows=1};content.Children.Add(cols);
        StackPanel Column(){
            var stack=new StackPanel{Margin=new(0,0,12,0)};cols.Children.Add(stack);return stack;
        }
        var left=Column();var right=Column();
        void Heading(Panel p,string text)=>p.Children.Add(new TextBlock{Text=text,Style=(Style)FindResource("Section"),Margin=new(3,7,3,4)});
        TextBlock Hint(Panel p,string text){
            var hint=new TextBlock{Text=text,Style=(Style)FindResource("Note")};p.Children.Add(hint);return hint;
        }
        ComboBox Choice(Panel p,string title,string[] items){
            var row=new DockPanel{Margin=new(3,3,2,3)};
            var select=new ComboBox{ItemsSource=items,Width=134,Padding=new(6,4,6,4),ToolTip=title};
            System.Windows.Automation.AutomationProperties.SetName(select,title);
            DockPanel.SetDock(select,Dock.Right);row.Children.Add(select);
            row.Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});
            p.Children.Add(row);return select;
        }
        CheckBox Toggle(Panel p,string title){
            var box=new CheckBox{Content=title,Margin=new(3,5,3,5),Foreground=dialog.Foreground};p.Children.Add(box);return box;
        }
        Heading(left,"Preview");
        var quality=Choice(left,"Playback quality",PreviewQualities);
        var graphics=Choice(left,"Video decoder",Adapters);
        var hardware=Toggle(left,"Hardware decoding when available");
        var full=Toggle(left,"Full quality when paused");
        var stats=Toggle(left,"Show FPS and dropped frames");
        var compatible=Toggle(left,"Use Windows compatibility player");
        Hint(left,"Auto adapts to playback speed. Compatibility uses the Windows video player. It bypasses the streaming decoder and rendered sections.");
        Heading(left,"Render cache");
        var idle=Toggle(left,"Render complex sections while idle");
        var ram=Choice(left,"Video frame memory",["128 MB","256 MB","512 MB","1024 MB","2048 MB","4096 MB"]);
        string[] limits=["1 GB","5 GB","10 GB","20 GB","50 GB"];
        var disk=Choice(left,"Rendered sections",limits);
        Heading(right,"Proxy editing");
        var use=Toggle(right,"Use available proxies");
        var generate=Toggle(right,"Generate proxies automatically");
        var height=Choice(right,"Proxy size",["360p","540p","720p","1080p"]);
        var threshold=Choice(right,"Source above",["720p","1080p","1440p","2160p"]);
        var quota=Choice(right,"Proxy storage",limits);
        Hint(right,"Original files are always used for export. Use a clip’s context menu to create a proxy manually.");
        Heading(right,"Storage");
        var location=Hint(right,"");location.MaxHeight=57;
        string root=Perf.CacheRoot;
        void SetRoot(string path){root=path;location.ToolTip=location.Text=path;}
        AddAction(right,"Choose cache folder…",()=>{
            var picker=new Microsoft.Win32.OpenFolderDialog{Title="Choose a location for the PreviewCache folder"};
            if(picker.ShowDialog(dialog)==true)SetRoot(Path.Combine(picker.FolderName,"PreviewCache"));
        });
        var notice=Hint(content,"");
        var controls=new WrapPanel();content.Children.Add(controls);
        var actions=new WrapPanel{Margin=new(0,10,0,0)};body.Children.Add(actions);
        void Populate(PerformancePrefs p){
            quality.SelectedItem=p.Quality;graphics.SelectedItem=p.Graphics;
            full.IsChecked=p.FullPaused;stats.IsChecked=p.Monitor;hardware.IsChecked=p.HardwareDecode;compatible.IsChecked=p.Compatibility;
            use.IsChecked=p.UseProxies;generate.IsChecked=p.AutoProxy;
            height.SelectedItem=p.ProxyHeight+"p";threshold.SelectedItem=p.ProxyThreshold+"p";
            idle.IsChecked=p.BackgroundCache;ram.SelectedItem=p.RamMB+" MB";
            disk.SelectedItem=p.DiskGB+" GB";quota.SelectedItem=p.ProxyGB+" GB";SetRoot(p.CacheRoot);
        }
        Populate(Perf);
        static int Number(ComboBox b)=>int.Parse(((string)b.SelectedItem).TrimEnd('p').Split(' ')[0]);
        PerformancePrefs Draft()=>new(){
            Quality=(string)quality.SelectedItem,Graphics=(string)graphics.SelectedItem,HardwareDecode=hardware.IsChecked==true,
            FullPaused=full.IsChecked==true,Monitor=stats.IsChecked==true,Compatibility=compatible.IsChecked==true,
            AutoProxy=generate.IsChecked==true,UseProxies=use.IsChecked==true,BackgroundCache=idle.IsChecked==true,
            RamMB=Number(ram),DiskGB=Number(disk),ProxyGB=Number(quota),ProxyHeight=Number(height),
            ProxyThreshold=Number(threshold),CacheRoot=root
        };
        void UpdateEnabled(){
            graphics.IsEnabled=hardware.IsChecked==true && compatible.IsChecked!=true;
            hardware.IsEnabled=compatible.IsChecked!=true;
        }
        hardware.Click+=(_,_)=>UpdateEnabled();compatible.Click+=(_,_)=>UpdateEnabled();UpdateEnabled();
        async void Storage(){
            var path=Perf.CacheRoot;
            notice.Text="Checking cache…";
            try{
                long Bytes(string sub){
                    string folder=Path.Combine(path,sub);
                    if(!Directory.Exists(folder))return 0;
                    return new DirectoryInfo(folder).EnumerateFiles("*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint}).Sum(x=>x.Length);
                }
                var (p,c)=await Task.Run(()=>(Bytes("Proxies"),Bytes("Renders")));
                notice.Text=$"Current folder   ·   Proxies {p/1048576d:N1} MB   ·   Renders {c/1048576d:N1} MB   ·   Frames {pictureBytes/1048576d:N1} MB\n{ProxyStatus}   ·   {RenderCacheStatus}";
            }catch(Exception){notice.Text="Storage unavailable. Choose another folder.";}
        }
        Storage();
        bool Save(){
            try{
                if(!testing)Directory.CreateDirectory(root);
                InstallPerformance(Draft());dialog.DialogResult=true;return true;
            }catch(Exception ex){notice.Text=ex.Message;return false;}
        }
        AddAction(controls,"Render selected range",()=>{if(Save())RenderSelectedRange();}).ToolTip="Cache the selected time span, or the current section with no selection";
        AddAction(controls,"Clear render cache",async ()=>{ResetSection();await ClearRenderCache();ClearVideoFrames();Storage();});
        AddAction(controls,"Delete proxies",()=>{StopProxies();DeleteProxies();ResetPreviewPlayers();Storage();});
        AddAction(actions,"Save",()=>Save()).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",dialog.Close).IsCancel=true;
        AddAction(actions,"Restore defaults",()=>{Populate(new());UpdateEnabled();});
        dialog.ShowDialog();
    }
}

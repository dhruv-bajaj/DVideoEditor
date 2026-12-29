using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
namespace Luma;
public partial class Editor
{
    string projectName="Untitled video",background="#101820";
    int projectWidth=1920,projectHeight=1080;
    string? projectPath;
    string projectId=Guid.NewGuid().ToString("N");
    long revision;
    DateTime diskVersion;
    bool dirty,initializedProjects;
    readonly DispatcherTimer autosave=new(){Interval=TimeSpan.FromMilliseconds(750)};
    static string DataDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaStudio");
    static string RecentPath=>Path.Combine(DataDir,"recent.json");
    string recoveryPath=Path.Combine(DataDir,Guid.NewGuid()+".recovery");
    sealed record SavedProject(string Id,long Revision,string Name,string Background,int Width,int Height,
        List<Clip> Media,List<Clip> Timeline,int SchemaVersion=9,List<TrackInfo>? Tracks=null,EditMarker[]? Markers=null);
    SavedProject Snapshot()=>new(projectId,revision+1,projectName,background,projectWidth,projectHeight,
        assets.ToList(),clips.ToList(),Tracks:tracks.ToList(),Markers:timelineMarkers);
    static void AtomicWrite<T>(string path,T data){
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(f,data,new JsonSerializerOptions{IgnoreReadOnlyProperties=true});
                f.Flush(true);
            }
            File.Move(temp,path,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static SavedProject UpgradeSequence(SavedProject old){
        // R1 stored each cut in playback order with no explicit timeline timestamps.
        double start=0;
        var sequence=new List<Clip>();
        foreach(var c in old.Timeline){
            var migrated=c with{At=start,Track=0,Speed=1};
            sequence.Add(migrated);
            start+=migrated.Length;
        }
        return old with{SchemaVersion=2,Timeline=sequence,Tracks=[new(0,"Main video")]};
    }
    static void ValidateTracks(SavedProject doc){
        ValidateMarkers(doc.Markers,true);
        if(doc.Tracks==null || !doc.Tracks.Any(t=>t.Id==0) ||
           doc.Tracks.Any(t=>string.IsNullOrWhiteSpace(t.Name)) ||
           doc.Tracks.Select(t=>t.Id).Distinct().Count()!=doc.Tracks.Count)
            throw new InvalidDataException("Invalid project tracks.");
        foreach(var c in doc.Timeline.Concat(doc.Media)){
            ValidateMarkers(c.Markers,false);
            if(c.Frame is {} framing && (!framing.Valid || c.Kind is not ("Video" or "Image") || c.Box==null))
                throw new InvalidDataException("Invalid framing for "+c.Name);
            if(c.Portrait!=null && (!c.Portrait.Valid || c.Kind!="Video" || c.Box==null || !c.Box.IsValid()))
                throw new InvalidDataException("Invalid portrait tracking for "+c.Name);
            if(c.Decor?.Valid==false)throw new InvalidDataException("Invalid border or shadow.");
            if(!FrameMask.Names.Contains(c.FrameShape))throw new InvalidDataException("Invalid frame for "+c.Name);
            if(c.Look is {Valid:false} || c.GifPeriod<0 || !double.IsFinite(c.GifPeriod) || (c.GifPeriod>0 && c.Kind!="Image"))
                throw new InvalidDataException("Invalid visual settings for "+c.Name);
            if(c.Art is {} art && (!FitModes.Contains(art.BackgroundFit) || art.PadX is <0 or >512 || art.PadY is <0 or >512))
                throw new InvalidDataException("Invalid text background for "+c.Name);
            if(c.Animation!=null && (c.Kind is not ("Text" or "Caption") || !TextMotion.Valid(c.Animation)))
                throw new InvalidDataException("Invalid text animation for "+c.Name);
            if(c.Slot==null || !MotionNames.Contains(c.Enter) || !MotionNames.Contains(c.Exit) ||
                c.EnterSeconds<=0 || c.ExitSeconds<=0 || !double.IsFinite(c.EnterSeconds+c.ExitSeconds))
                throw new InvalidDataException("Invalid motion or slot for "+c.Name);
            if(c.LabelColor!="" && (c.LabelColor is not {Length:7} || c.LabelColor[0]!='#' ||
                !c.LabelColor.Skip(1).All(Uri.IsHexDigit)))
                throw new InvalidDataException("Invalid label color for "+c.Name);
            if(c.Volume is <0 or >10 || c.FadeIn<0 || c.FadeOut<0)
                throw new InvalidDataException("Invalid audio settings for "+c.Name);
            if(c.FadeColor==null || !System.Text.RegularExpressions.Regex.IsMatch(c.FadeColor,@"\A#[a-fA-F0-9]{6}\z") ||
               c.Intensity is <0 or >1 || c.Direction is not ("Left" or "Right" or "Up" or "Down" or "In" or "Out" or "Horizontal" or "Vertical") ||
               !TransitionFx.Names.Contains(c.Transition) || c.TransitionSeconds is <.1 or >3)
                throw new InvalidDataException("Invalid transition for "+c.Name);
        }
        foreach(var lane in doc.Timeline.GroupBy(c=>c.Track)){
            if(!doc.Tracks.Any(t=>t.Id==lane.Key))
                throw new InvalidDataException("A clip references a missing track.");
            double end=0;
            foreach(var c in lane.OrderBy(c=>c.At)){
                if(c.At<0 || c.Start<0 || c.End<=c.Start || c.End>c.Duration+.01 ||
                   !double.IsFinite(c.At+c.Length) || c.Speed<=0)
                    throw new InvalidDataException("Invalid timing for "+c.Name);
                if(c.At<end-.000001)
                    throw new InvalidDataException("Overlapping clips on track "+lane.Key);
                end=c.At+c.Length;
            }
        }
    }
    static SavedProject ReadProject(string path){
        string text=File.ReadAllText(path);
        if(text.TrimStart().StartsWith("[")){
            var old=JsonSerializer.Deserialize<List<Clip>>(text)??throw new InvalidDataException();
            var library=old.DistinctBy(c=>c.FilePath,StringComparer.OrdinalIgnoreCase).Select(c=>c with{Start=0,End=c.Duration}).ToList();
            var upgraded=UpgradeSequence(new(Guid.NewGuid().ToString("N"),0,Path.GetFileNameWithoutExtension(path),"#101820",1920,1080,library,old));
            ValidateTracks(upgraded);
            return upgraded;
        }
        var doc=JsonSerializer.Deserialize<SavedProject>(text)??throw new InvalidDataException();
        if(doc.SchemaVersion is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9) || doc.Media==null || doc.Timeline==null || doc.Name==null ||
           !ValidCanvasSize(doc.Width,doc.Height) ||
           doc.Background==null || !System.Text.RegularExpressions.Regex.IsMatch(doc.Background,"^#[a-fA-F0-9]{6}$"))
            throw new InvalidDataException("Unsupported or invalid DVideoEditor project.");
        if(doc.SchemaVersion==1)doc=UpgradeSequence(doc);
        ValidateTracks(doc);
        return doc;
    }
    async Task<(List<Clip> media,List<Clip> timeline)> ResolveProject(SavedProject doc){
        var media=new List<Clip>();
        var timeline=new List<Clip>();
        var byPath=new Dictionary<string,Clip>(StringComparer.OrdinalIgnoreCase);
        foreach(var c in doc.Media){
            if(c.Kind=="Background")continue;
            var item=await RestoreAsset(c);
            byPath[c.FilePath]=item;
            media.Add(item);
        }
        foreach(var c in doc.Timeline){
            if(c.Start<0 || c.End<=c.Start || c.End>c.Duration+.01)throw new InvalidDataException("Invalid clip timing.");
            if(c.Box?.IsValid()==false || (c.Graphic && c.Art==null))throw new InvalidDataException("Invalid layer.");
            if(c.Kind=="Background" || c.Graphic){timeline.Add(c);continue;}
            if(!byPath.TryGetValue(c.FilePath,out var item))throw new InvalidDataException("Missing media reference.");
            if(c.Kind!=item.Kind && !(c.Kind=="Audio" && item.Kind=="Video" && item.Audio))
                throw new InvalidDataException("Incompatible media for "+c.Name);
            var resolved=WithSource(c,item);
            if(resolved.End>resolved.Duration+.01)throw new InvalidDataException("Media too short for "+c.Name);
            timeline.Add(resolved);
        }
        return (media,timeline);
    }
    async Task<bool> CheckProjects(string folder){
        var file=Path.Combine(folder,"roundtrip-"+Guid.NewGuid()+".dvideo");
        var doc=Snapshot();
        AtomicWrite(file,doc);
        var read=ReadProject(file);
        var restored=await ResolveProject(read);
        var legacy=Path.Combine(folder,"legacy.luma");
        if(doc.Timeline.All(c=>c.Animation==null && c.Art?.Effects==null)){
            AtomicWrite(legacy,doc with{SchemaVersion=6});
            if(!ReadProject(legacy).Timeline.SequenceEqual(read.Timeline))return false;
        }
        var sample=clips.First(c=>c.SourceFile);
        AtomicWrite(legacy,new[]{sample,sample with {Id=Guid.NewGuid().ToString("N")}});
        var old=await ResolveProject(ReadProject(legacy));
        if(old.media.Count!=1 || old.timeline.Any(c=>c.Id!=old.media[0].Id))return false;
        if(old.timeline[1].At!=old.timeline[0].Length || old.timeline.Any(c=>c.Speed!=1 || c.Track!=0))return false;
        AtomicWrite(legacy,doc with{SchemaVersion=1,Tracks=null,Timeline=[sample,sample]});
        var migrated=ReadProject(legacy);
        if(migrated.Timeline[1].At!=migrated.Timeline[0].Length)return false;
        var duplicate=migrated.Timeline[0];
        AtomicWrite(legacy,migrated with{Timeline=[duplicate,duplicate]});
        try{ReadProject(legacy);return false;}catch(InvalidDataException){}
        static Clip EditState(Clip c)=>c with{Poster=null,DisplayName=null,Hidden=false,TrackMuted=false};
        if(doc.Media.FirstOrDefault(c=>c.Kind=="Video" && c.Audio) is Clip video){
            var detached=video with{Kind="Audio",Track=-1,Poster=null,Volume=.7,FadeIn=.1,FadeOut=.2,
                IsLocked=true,LabelColor="#3060BE",Duck=true};
            var audioDoc=doc with{Timeline=[video with{Muted=true},detached],
                Tracks=[new(0,"Main video"),new(-1,"Sound",Solo:true)]};
            AtomicWrite(legacy,audioDoc);
            var audioRead=ReadProject(legacy);
            var resolved=await ResolveProject(audioRead);
            if(!audioRead.Tracks!.Last().Solo || resolved.timeline[1]!=detached)return false;
            foreach(var invalid in new[]{detached with{LabelColor="#xyz123"},detached with{Volume=-1},
                detached with{Transition="Unknown"}}){
                AtomicWrite(legacy,audioDoc with{Timeline=[invalid]});
                try{ReadProject(legacy);return false;}catch(InvalidDataException){}
            }
            AtomicWrite(legacy,audioDoc);
        }
        return read.SchemaVersion==9 && read.Name==projectName && read.Width==projectWidth && restored.media.Count==assets.Count &&
            read.Tracks!.SequenceEqual(tracks) &&
            restored.timeline.Select(EditState).SequenceEqual(clips.Select(EditState));
    }
    async Task<bool> CheckRecovery(string folder){
        if(!testing)throw new InvalidOperationException();
        // This case starts unsaved, regardless of which project a previous test opened.
        projectPath=null;
        recoveryPath=Path.Combine(folder,"test.recovery");
        initializedProjects=true;
        autosave.Tick+=(_,_)=>{autosave.Stop();if(dirty)Persist(false);};
        projectName="Recovery test";
        ProjectChanged();
        await Task.Delay(1100);
        if(!dirty || !File.Exists(recoveryPath) || ReadProject(recoveryPath).Name!=projectName)return false;
        projectPath=Path.Combine(folder,"autosave-"+Guid.NewGuid()+".dvideo");
        diskVersion=File.GetLastWriteTimeUtc(projectPath);
        projectName="Saved test";
        ProjectChanged();
        await Task.Delay(1100);
        if(dirty || File.Exists(recoveryPath) || ReadProject(projectPath).Name!=projectName)return false;
        File.SetLastWriteTimeUtc(projectPath,diskVersion.AddMinutes(-10));
        projectName="Conflict test";
        if(Persist(false) || !dirty || ReadProject(projectPath).Name!="Saved test")return false;
        return ReadProject(recoveryPath).Name==projectName;
    }
    static List<string> RecentFiles(){
        try{return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RecentPath))??new();}
        catch{return new();}
    }
    static void TrackRecent(string path,bool add=true){
        var paths=RecentFiles();
        paths.RemoveAll(p=>string.Equals(p,path,StringComparison.OrdinalIgnoreCase));
        if(add)paths.Add(path);
        AtomicWrite(RecentPath,paths.OrderByDescending(File.GetLastWriteTimeUtc).Take(30).ToList());
    }
    void ForgetRecovery(){
        try{File.Delete(recoveryPath);}catch(Exception ex){Status.Text=ex.Message;}
    }
    void InitProjects(string? requestedProject){
        initializedProjects=true;
        ProjectName.Text=projectName; Title=projectName+" — DVideoEditor R"+InstalledRelease;
        SaveState.Text="Not saved";
        autosave.Tick+=(_,_)=>{autosave.Stop();if(dirty)Persist(false);};
        Closing+=(_,args)=>{
            if(exporting!=null){RequestQueueClose();args.Cancel=true;return;}
            if(!Workspace.IsEnabled || recordingVoice || !CanLeave()){
                if(pendingInstall is {Restart:true})pendingInstall=null;
                args.Cancel=true;return;
            }
            if(!StartPendingInstall()){args.Cancel=true;return;}
            ForgetRecovery();
        };
        Loaded+=async (_,_)=>{
            try{
                if(requestedProject!=null){await OpenPath(requestedProject);return;}
                if(!Directory.Exists(DataDir))return;
                foreach(string item in Directory.GetFiles(DataDir,"*.recovery").OrderByDescending(File.GetLastWriteTimeUtc)){
                    var doc=ReadProject(item);
                    var choice=MessageBox.Show(this,"Recover "+doc.Name+"? Choose No to discard this backup or Cancel to keep it for later.","Recover project",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
                    if(choice==MessageBoxResult.Cancel)return;
                    if(choice==MessageBoxResult.No){File.Delete(item);continue;}
                    await Run(async ()=>{
                        var data=await ResolveProject(doc);
                        SetProject(doc,null,data.media,data.timeline);
                        File.Move(item,recoveryPath,true);
                        ProjectChanged();
                    });
                    return;
                }
            }catch(Exception ex){Status.Text="Recovery failed: "+ex.Message;}
            finally{InitUpdates();ShowNewsOnStartup();}
        };
    }
    void ProjectChanged(){
        if(performanceReady)RenderCacheChanged();
        ProjectName.Text=projectName; Title=projectName+" — DVideoEditor R"+InstalledRelease;
        if(!initializedProjects)return;
        dirty=true;
        SaveState.Text="Unsaved changes";
        autosave.Stop();
        autosave.Start();
    }
    bool Persist(bool interactive){
        try{
            var data=Snapshot();
            if(projectPath==null){
                AtomicWrite(recoveryPath,data);
                SaveState.Text="Recovery saved · Ctrl+S";
                return false;
            }
            if(File.GetLastWriteTimeUtc(projectPath)!=diskVersion)
                throw new IOException("Project changed on disk. Use Save As to keep your edits.");
            SaveState.Text="Saving…";
            AtomicWrite(projectPath,data);
            diskVersion=File.GetLastWriteTimeUtc(projectPath);
            revision=data.Revision;
            dirty=false;
            ForgetRecovery();
            SaveState.Text="Saved";
            try{if(!testing)TrackRecent(projectPath);}catch(Exception ex){Status.Text=ex.Message;}
            return true;
        }catch(Exception ex){
            dirty=true;
            SaveState.Text="Save failed · Ctrl+S to retry";
            Status.Text=ex.Message;
            try{AtomicWrite(recoveryPath,Snapshot());}catch{SaveState.Text="Backup failed · Save As";}
            if(interactive)MessageBox.Show(this,ex.Message,"Save failed");
            return false;
        }
    }
    SaveFileDialog Destination(string name){
        var d=new SaveFileDialog{Filter="DVideoEditor project|*.dvideo",DefaultExt=".dvideo",FileName=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c))};
        d.FileOk+=(_,e)=>{
            if(!d.FileName.EndsWith(".dvideo",StringComparison.OrdinalIgnoreCase)){
                e.Cancel=true;
                MessageBox.Show("Choose a filename ending in .dvideo.","Save project");
            }
        };
        return d;
    }
    bool SaveProject(bool copy){
        if(!copy && projectPath!=null){autosave.Stop();return Persist(true);}
        var dlg=Destination(projectName);
        if(dlg.ShowDialog(this)!=true)return false;
        autosave.Stop();
        var old=(projectPath,projectId,diskVersion);
        if(projectPath!=null && !string.Equals(projectPath,dlg.FileName,StringComparison.OrdinalIgnoreCase))projectId=Guid.NewGuid().ToString("N");
        projectPath=dlg.FileName;
        diskVersion=File.GetLastWriteTimeUtc(projectPath);
        if(Persist(true))return true;
        (projectPath,projectId,diskVersion)=old;
        return false;
    }
    bool CanLeave(){
        if(!dirty)return true;
        var answer=MessageBox.Show(this,"Save changes to "+projectName+" before continuing?","Unsaved changes",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Yes);
        return answer==MessageBoxResult.No || (answer==MessageBoxResult.Yes && SaveProject(false));
    }
    void SaveNow(object sender,RoutedEventArgs e)=>SaveProject(false);
    void Save(object sender,RoutedEventArgs e)=>SaveProject(true);
    void SetProject(SavedProject doc,string? path,List<Clip> media,List<Clip> timeline){
        autosave.Stop();
        ForgetRecovery();
        projectPath=path;
        diskVersion=path==null?default:File.GetLastWriteTimeUtc(path);
        projectId=doc.Id;
        revision=doc.Revision;
        projectName=doc.Name;
        background=doc.Background;
        projectWidth=doc.Width;projectHeight=doc.Height;
        ApplyProject(media,timeline,doc.Tracks,doc.Markers);
        UpdateStage();
        ProjectName.Text=projectName; Title=projectName+" — DVideoEditor R"+InstalledRelease;
        dirty=false;
        SaveState.Text=path==null?"Not saved":"Saved";
        if(path!=null && !testing)try{TrackRecent(path);}catch(Exception ex){Status.Text=ex.Message;}
    }
    async Task OpenPath(string path){
        if(!CanLeave())return;
        await Run(async ()=>{
            Status.Text="Opening project…";
            var doc=ReadProject(path);
            var data=await ResolveProject(doc);
            bool legacy=path.EndsWith(".luma",StringComparison.OrdinalIgnoreCase);
            SetProject(doc,legacy?null:path,data.media,data.timeline);
            Status.Text=legacy?"Imported legacy project. Press Ctrl+S to save a .dvideo copy.":
                data.media.Any(c=>c.Missing)?"Select missing media and choose Relink":"Project opened";
        });
    }
    async void Open(object sender,RoutedEventArgs e){
        var d=new OpenFileDialog{Filter="DVideoEditor project|*.dvideo|Import legacy project|*.luma"};
        if(d.ShowDialog(this)==true)await OpenPath(d.FileName);
    }
    Window PanelDialog(string title,out StackPanel body,double width=420){
        Pause();
        body=new StackPanel{Margin=new Thickness(22)};
        body.Children.Add(new TextBlock{Text=title,FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,12)});
        return new Window{Owner=this,Title=title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=width,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            Background=(Brush)FindResource("Surface"),Foreground=(Brush)FindResource("Ink"),Content=body};
    }
    Button AddAction(Panel panel,string label,Action callback){
        var button=new Button{Style=(Style)FindResource(typeof(Button)),Content=label,Margin=new Thickness(3),Padding=new Thickness(10,6,10,6)};
        button.Click+=(_,_)=>callback();
        panel.Children.Add(button);
        return button;
    }
    void NewProject(object sender,RoutedEventArgs e)=>NameDialog(true);
    void Rename(object sender,RoutedEventArgs e)=>NameDialog(false);
    void NameDialog(bool create){
        var dialog=PanelDialog(create?"New project":"Rename project",out var body);
        var name=new TextBox{Text=create?"Untitled video":projectName,Padding=new Thickness(8),MaxLength=120};
        body.Children.Add(name);
        var sizes=new ComboBox{ItemsSource=new[]{"Landscape    16:9     1920 × 1080","Portrait          9:16     1080 × 1920","Square            1:1     1080 × 1080"},SelectedIndex=0,Margin=new Thickness(0,10,0,10),Padding=new Thickness(8)};
        if(create)body.Children.Add(sizes);
        AddAction(body,create?"Choose location…":"Rename",()=>dialog.DialogResult=true).IsDefault=true;
        AddAction(body,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};
        if(dialog.ShowDialog()!=true)return;
        string title=string.IsNullOrWhiteSpace(name.Text)?"Untitled video":name.Text.Trim();
        if(!create){if(projectName!=title){Remember();projectName=title;ProjectChanged();}return;}
        if(!CanLeave())return;
        var save=Destination(title);
        if(save.ShowDialog(this)!=true)return;
        var doc=new SavedProject(Guid.NewGuid().ToString("N"),1,title,"#101820",sizes.SelectedIndex==0?1920:1080,sizes.SelectedIndex==1?1920:1080,[],[BlankScene()],Tracks:[new(0,"Main video")]);
        try{AtomicWrite(save.FileName,doc);SetProject(doc,save.FileName,doc.Media,doc.Timeline);}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Create failed");}
    }
    void BackgroundClick(object sender,RoutedEventArgs e){
        Pause();
        if(!PickColor(background,false,out var color) || background==color)return;
        Remember();background=color;UpdateStage();ProjectChanged();
    }
    async void Recent(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("Recent projects",out var body,650);
        var list=new ListBox{Height=240};
        body.Children.Add(list);
        var actions=new WrapPanel();
        body.Children.Add(actions);
        string? chosen=null;
        void Refresh(){
            list.Items.Clear();
            foreach(var path in RecentFiles()){
                string title=Path.GetFileNameWithoutExtension(path),date="Missing";
                if(File.Exists(path)){
                    try{title=ReadProject(path).Name;date=File.GetLastWriteTime(path).ToString("g");}
                    catch{date="Cannot read";}
                }
                list.Items.Add(new ListBoxItem{Content=title+"     "+date+Environment.NewLine+path,Tag=path,Padding=new Thickness(6)});
            }
            if(list.Items.Count>0)list.SelectedIndex=0;
        }
        string? SelectedPath()=>list.SelectedItem is ListBoxItem item?item.Tag as string:null;
        void Choose(){
            if(SelectedPath() is not string path)return;
            if(!File.Exists(path)){MessageBox.Show(dialog,"File missing. Choose Browse to locate it.");return;}
            chosen=path;dialog.DialogResult=true;
        }
        Refresh();
        list.MouseDoubleClick+=(_,_)=>Choose();
        AddAction(actions,"Open",Choose);
        AddAction(actions,"Browse…",()=>dialog.DialogResult=true);
        AddAction(actions,"Duplicate",()=>{
            if(SelectedPath() is not string path)return;
            try{
                var doc=ReadProject(path);
                var save=Destination(doc.Name+" copy");
                if(save.ShowDialog(dialog)!=true)return;
                if(File.Exists(save.FileName)){MessageBox.Show(dialog,"Choose an unused filename.");return;}
                AtomicWrite(save.FileName,doc with{Id=Guid.NewGuid().ToString("N"),Revision=1,Name=doc.Name+" copy"});
                TrackRecent(save.FileName);Refresh();
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message);}
        });
        AddAction(actions,"Delete…",()=>{
            if(SelectedPath() is not string path)return;
            if(string.Equals(path,projectPath,StringComparison.OrdinalIgnoreCase)){MessageBox.Show(dialog,"Open another project before deleting this one.");return;}
            if(MessageBox.Show(dialog,"Delete this project file permanently? Original media will be kept."+Environment.NewLine+path,"Delete project",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{
                if(!path.EndsWith(".dvideo",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                if(File.Exists(path)){ReadProject(path);File.Delete(path);}
                TrackRecent(path,false);Refresh();
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message);}
        });
        AddAction(actions,"Close",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()==true){if(chosen!=null)await OpenPath(chosen);else Open(sender,e);}
    }
}

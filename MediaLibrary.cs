using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;

public partial class Editor
{
    const string MediaTypes="Supported media|*.mp4;*.mov;*.m4v;*.wmv;*.avi;*.mkv;*.webm;*.jpg;*.jpeg;*.png;*.gif;*.webp;*.wav;*.mp3;*.m4a;*.aac;*.flac|All files|*.*";
    CancellationTokenSource? importing;
    Point? grab;
    public static readonly DependencyProperty ThumbnailVisibilityProperty=DependencyProperty.Register(
        nameof(ThumbnailVisibility),typeof(Visibility),typeof(Editor),new PropertyMetadata(Visibility.Visible));
    public Visibility ThumbnailVisibility {
        get=>(Visibility)GetValue(ThumbnailVisibilityProperty);
        set=>SetValue(ThumbnailVisibilityProperty,value);
    }
    void ToggleList(object sender,RoutedEventArgs e){
        ThumbnailVisibility=ThumbnailVisibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        Compact.Content=ThumbnailVisibility==Visibility.Visible?"List":"Cards";
    }
    void SetupLibrary(){
        Library.SelectionMode=SelectionMode.Extended;
        SearchBox.TextChanged+=(_,_)=>RefreshMedia();
        FilterBox.SelectionChanged+=(_,_)=>RefreshMedia();
        Library.PreviewMouseLeftButtonDown+=(_,e)=>grab=e.GetPosition(Library);
        Library.PreviewMouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed || grab==null || Library.SelectedItem is not Clip c)return;
            if((e.GetPosition(Library)-grab.Value).Length<6)return;
            grab=null;
            var group=Library.SelectedItems.Cast<Clip>().ToArray();
            if(group.Length>1 && group.All(x=>x.Kind=="Audio" && !x.Missing))
                DragDrop.DoDragDrop(Library,new DataObject(DataFormats.FileDrop,group.Select(x=>x.FilePath).ToArray()),DragDropEffects.Copy);
            else if(!c.Missing)DragDrop.DoDragDrop(Library,new DataObject("Luma.Media",c.Id),DragDropEffects.Copy);
        };
        Library.PreviewMouseRightButtonDown+=(_,e)=>{
            if(ItemsControl.ContainerFromElement(Library,e.OriginalSource as DependencyObject) is ListBoxItem item)item.IsSelected=true;
        };
        var menu=new ContextMenu();
        void Item(string title,RoutedEventHandler click){
            var entry=new MenuItem{Header=title};
            entry.Click+=click;
            menu.Items.Add(entry);
        }
        Item("Preview",PreviewAsset);
        Item("Add to timeline",AddMedia);
        Item("Rename in library",RenameMedia);
        Item("Relink file…",Relink);
        Item("Remove from project",DeleteMedia);
        int baseItems=menu.Items.Count;
        menu.Opened+=(_,_)=>{
            while(menu.Items.Count>baseItems)menu.Items.RemoveAt(baseItems);
            ProxyMenu(menu,Library.SelectedItems.Cast<Clip>());
        };
        Library.ContextMenu=menu;
        Library.PreviewDragOver+=(_,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
    }

    void RefreshMedia(){
        var query=SearchBox.Text.Trim();
        string kind=FilterBox.SelectedIndex switch {1=>"Video",2=>"Image",3=>"Audio",_=>""};
        var selected=Library.SelectedItem as Clip;
        Library.ItemsSource=assets.Where(c=>(kind=="" || c.Kind==kind) &&
            (c.Name.Contains(query,StringComparison.OrdinalIgnoreCase) ||
             Path.GetFileName(c.FilePath).Contains(query,StringComparison.OrdinalIgnoreCase))).ToArray();
        if(selected!=null)Library.SelectedItem=assets.Find(c=>c.Id==selected.Id);
    }
    async void Import(object sender,RoutedEventArgs e){
        var d=new OpenFileDialog{Multiselect=true,Filter=MediaTypes,Title="Import media"};
        if(d.ShowDialog(this)==true)await LoadVideos(d.FileNames);
    }
    async void Dropped(object sender,DragEventArgs e){
        if(!Workspace.IsEnabled)return;
        e.Handled=true;
        if(await TryFrameDrop(e))return;
        var point=e.GetPosition(Lane);
        var targetTrack=point.X>=Rail.HorizontalOffset && point.X<Rail.HorizontalOffset+Rail.ViewportWidth &&
            point.Y>=Rail.VerticalOffset+Ruler && point.Y<Rail.VerticalOffset+Rail.ViewportHeight?RowAt(point.Y):null;
        if(e.Data.GetData(DataFormats.FileDrop) is string[] files){
            await LoadVideos(files,targetTrack,targetTrack.HasValue?Frame(Seconds(point.X)):Frame(cursor),true);
            return;
        }
        if(e.Data.GetDataPresent("Luma.Media") && e.Data.GetData("Luma.Media") is string id &&
           assets.Find(c=>c.Id==id) is Clip c){
            if(c.Kind=="Audio")await LoadVideos([c.FilePath],targetTrack,targetTrack.HasValue?Frame(Seconds(point.X)):Frame(cursor),true);
            else if(targetTrack is int target)PlaceClip(c,target,Frame(Seconds(point.X)));
            else AddClip(c);
        }
    }
    static void CheckSize(string path){
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        if(input.Length==0)throw new IOException("This file is empty.");
    }
    Task LoadVideos(string[] paths,int? dropTrack=null,double dropTime=0,bool dropped=false)=>Run(async ()=>{
        var errors=new List<string>();
        var batch=new List<Clip>();
        using var cancel=new CancellationTokenSource();
        importing=cancel;
        try{
            for(int i=0;i<paths.Length;i++){
                string path=paths[i];
                Status.Text=$"Importing {i+1}/{paths.Length} • Esc cancels • {Path.GetFileName(path)}";
                try{
                    CheckSize(path);
                    var found=assets.Concat(batch).FirstOrDefault(c=>!c.Missing && string.Equals(c.FilePath,path,StringComparison.OrdinalIgnoreCase));
                    batch.Add(found??await Engine.Probe(path,cancel.Token));
                }catch(OperationCanceledException){break;}
                catch(Exception ex){errors.Add(Path.GetFileName(path)+" — "+ex.Message.Split('\n')[0]);}
                if(cancel.IsCancellationRequested)break;
            }
        }finally{importing=null;}
        if(batch.Count>0){
            Remember();
            int first=-1;
            double audioAt=dropTime;
            int stacked=0;
            foreach(var c in batch){
                if(!assets.Any(a=>a.Id==c.Id))assets.Add(c);
                if(dropped && c.Kind=="Audio"){
                    if(audioAt+c.Length>MaxSeconds+Eps){
                        errors.Add(c.Name+" — Added to library only. Audio would exceed four hours.");continue;
                    }
                    var free=tracks.Where(t=>t.Id<0 && !t.Locked && !clips.Any(x=>
                        x.Track==t.Id && x.At<audioAt+c.Length-Eps && audioAt<x.Until-Eps))
                        .OrderByDescending(t=>t.Id==dropTrack).ThenBy(t=>TrackSilent(t.Id)).FirstOrDefault();
                    if(free==null && tracks.Count>=20){
                        errors.Add(c.Name+" — Added to library only. No free audio track.");continue;
                    }
                    if(first<0)first=clips.Count;
                    clips.Add(c with{Track=free?.Id??NewTrack(true),At=audioAt});
                    stacked++;
                    continue;
                }
                int lane=dropTrack??DefaultLane(c);
                bool replace=Starter && lane==0;
                double at=dropTrack.HasValue?dropTime:replace?0:Tail(lane);
                string reason="";
                if(TrackBy(lane).Locked || !Compatible(c,lane) || (replace && clips.Any(x=>x.Track==0 && Locked(x))))
                    reason="Choose an unlocked track of the same type.";
                else if(at+c.Length>MaxSeconds+Eps)reason="This would exceed four hours.";
                else if(!replace && clips.Any(x=>x.Track==lane && x.At<at+c.Length-Eps && at<x.Until-Eps))
                    reason="This position overlaps another clip.";
                if(reason!=""){
                    errors.Add(c.Name+" — Added to library only. "+reason);
                    continue;
                }
                if(replace){clips.Remove(clips.First(x=>x.Track==0));if(first>0)first--;}
                if(first<0)first=clips.Count;
                clips.Add(c with{Track=lane,At=at});
                dropTime=at+c.Length;
            }
            SearchBox.Clear(); FilterBox.SelectedIndex=0;
            RefreshMedia();
            Library.SelectedItem=batch[0];
            Select(first);
            if(stacked>0)Rail.ScrollToBottom();
            if(!testing && Perf.UseProxies)QueueProxyFiles(batch,false);
            ProjectChanged();
        }
        Status.Text=$"Imported {batch.Count} of {paths.Length}"+(cancel.IsCancellationRequested?" • Canceled":"");
        if(errors.Count>0 && !testing)MessageBox.Show(this,string.Join(Environment.NewLine,errors.Take(10)),"Files skipped • Check the format and try again");
    });
    bool Starter=>clips.Count(c=>c.Track==0)==1 && clips.Any(c=>c.Track==0 && c.Kind=="Background" && c.At==0 && c.Length==5);
    int DefaultLane(Clip c){
        if(c.Kind!="Audio")return 0;
        var audio=tracks.FirstOrDefault(t=>t.Id<0 && !t.Locked);
        return audio?.Id??(tracks.Count<20?NewTrack(true):0);
    }
    double Tail(int id)=>clips.Where(x=>x.Track==id).Select(x=>x.Until).DefaultIfEmpty().Max();
    void AddAgain(object sender,MouseButtonEventArgs e){
        if(ItemsControl.ContainerFromElement(Library,e.OriginalSource as DependencyObject) is ListBoxItem)AddMedia(sender,e);
    }
    void AddMedia(object sender,RoutedEventArgs e){
        if(Library.SelectedItem is Clip c)AddClip(c);
        else Status.Text="Select a media item first";
    }
    void AddClip(Clip c){
        if(c.Length>MaxSeconds+Eps){Status.Text="Projects can be up to four hours long";return;}
        if(c.Missing){Status.Text="Relink the file first";return;}
        if(c.Kind=="Audio" && !tracks.Any(t=>t.Id<0 && !t.Locked) && tracks.Count<20){
            Remember();
            clips.Add(c with{Track=NewTrack(true),At=0});
            Select(clips.Count-1);ProjectChanged();return;
        }
        int lane=DefaultLane(c);
        PlaceClip(c,lane,Starter && lane==0?0:Tail(lane));
    }
    void PlaceClip(Clip c,int lane,double at){
        if(c.Missing){Status.Text="Relink the file first";return;}
        if(!Compatible(c,lane) || TrackBy(lane).Locked){Status.Text="Choose an unlocked track of the same type";return;}
        var edits=clips.ToList();
        if(Starter && lane==0 && c.Kind!="Background")edits.RemoveAll(x=>x.Track==0);
        if(Ripple.IsChecked==true && lane==0){
            for(int i=0;i<edits.Count;i++)
                if(edits[i].Track==0 && edits[i].At>=at-Eps)edits[i]=edits[i] with{At=edits[i].At+c.Length};
        }
        edits.Add(c with{At=at,Track=lane});
        Commit(edits,edits.Count-1);
    }
    async Task<Clip> RestoreAsset(Clip saved){
        if(saved.Kind=="Background")return saved;
        try{
            if(File.Exists(saved.FilePath)){
                var actual=await Engine.Probe(saved.FilePath);
                if(actual.Kind==saved.Kind && (!saved.Audio || actual.Audio) && actual.Duration+.001>=saved.Duration)
                    return actual with {Id=saved.Id,DisplayName=saved.DisplayName};
            }
        }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.GetType().Name);}
        return saved with {Missing=true,Poster=null};
    }
    async void Relink(object sender,RoutedEventArgs e){
        if(Library.SelectedItem is not Clip old){Status.Text="Select an item to relink";return;}
        var d=new OpenFileDialog{Filter=MediaTypes,Title="Locate "+old.Name};
        if(d.ShowDialog(this)!=true)return;
        await Run(async ()=>{
            CheckSize(d.FileName);
            var found=await Engine.Probe(d.FileName);
            RelinkAsset(old,found);
        });
    }
    void RelinkAsset(Clip old,Clip found){
        if(!found.Audio && clips.Any(c=>c.Id==old.Id && c.Audio))
            throw new IOException("Choose media with audio to preserve the audio edits.");
        if(found.Kind!=old.Kind || (old.Audio && !found.Audio) ||
           clips.Any(c=>c.Id==old.Id && c.Kind!="Image" && c.End>found.Duration+.001))
            throw new IOException("Choose the same type of media, long enough for every edit.");
        if(assets.Any(c=>c.Id!=old.Id && c.FilePath.Equals(found.FilePath,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("This file is already linked to another library item.");
        ChangeAsset(old,found with {Id=old.Id,DisplayName=old.DisplayName});
        if(!testing && Perf.UseProxies)QueueProxyFiles([found],false);
        Status.Text="Relinked "+found.Name;
    }
    // Detached audio and the original video share a library ID, but have distinct timeline roles.
    static Clip WithSource(Clip edit,Clip source)=>edit with{
        Audio=source.Audio,GifPeriod=source.GifPeriod,
        Id=source.Id,FilePath=source.FilePath,Missing=source.Missing,DisplayName=source.DisplayName,
        Poster=edit.Kind=="Audio"?null:source.Poster,Duration=edit.Kind=="Image"?edit.Duration:source.Duration
    };
    void ChangeAsset(Clip old,Clip updated){
        Remember();
        assets[assets.IndexOf(old)]=updated;
        for(int i=0;i<clips.Count;i++){
            var c=clips[i];
            if(c.Id==old.Id)clips[i]=WithSource(c,updated);
        }
        RefreshMedia();
        DrawLane();UpdateInspector();RefreshPreview(true);
        if(!testing)ProjectChanged();
    }
    void RenameMedia(object sender,RoutedEventArgs e){
        if(Library.SelectedItem is not Clip c)return;
        string label=Microsoft.VisualBasic.Interaction.InputBox("Display name in this project","Rename media",c.Name).Trim();
        if(label.Length>0 && label!=c.Name)ChangeAsset(c,c with {DisplayName=label});
    }
    void DeleteMedia(object sender,RoutedEventArgs e){
        if(Library.SelectedItem is not Clip c)return;
        if(clips.Any(x=>x.Id==c.Id && Locked(x))){Status.Text="Unlock the track first";return;}
        int count=clips.Count(x=>x.Id==c.Id);
        if(MessageBox.Show(this,$"Remove {c.Name} and {count} timeline instance(s)? The original file stays on disk.","Remove from project",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        Remember();
        Select(-1);
        assets.Remove(c);
        CancelProxies([c]);
        readyProxies.Remove(c.FilePath);
        for(int i=clips.Count-1;i>=0;i--)if(clips[i].Id==c.Id)clips.RemoveAt(i);
        RefreshMedia();
        Select(clips.Count>0?0:-1);
        if(!testing)ProjectChanged();
    }
    void PreviewAsset(object sender,RoutedEventArgs e){
        if(Library.SelectedItem is not Clip c || c.Missing)return;
        Pause();
        var w=new Window{Owner=this,Title=c.Name+" • "+c.Label,Width=680,Height=420,Background=Brushes.Black,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(c.Kind=="Image")w.Content=new Image{Source=PreviewStill(c)};
        else{
            var m=new MediaElement{Source=new Uri(PreviewSource(c)),LoadedBehavior=MediaState.Play};
            var content=new Grid();
            content.Children.Add(m);
            if(c.Kind=="Audio")content.Children.Add(new TextBlock{Text="♫   "+c.Name,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
            w.Content=content;
            m.MediaEnded+=(_,_)=>w.Close();
            m.MediaFailed+=(_,_)=>{
                if(m.Source!=null && RejectProxy(c,m.Source.LocalPath)){m.Source=new Uri(c.FilePath);return;}
                Status.Text="Preview unavailable";w.Close();
            };
        }
        w.ShowDialog();
    }
}

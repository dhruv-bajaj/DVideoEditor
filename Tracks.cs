using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Luma;
public partial class Editor
{
    int NewTrack(bool audio){
        int id=audio?tracks.Min(t=>t.Id)-1:tracks.Max(t=>t.Id)+1;
        tracks.Add(new(id,audio?$"Audio {-id}":$"Overlay {id}"));
        return id;
    }
    static void Option(ContextMenu menu,string label,Action action){
        var item=new MenuItem{Header=label};
        item.Click+=(_,_)=>action();
        menu.Items.Add(item);
    }
    void AddTrack(object sender,RoutedEventArgs e){
        var menu=new ContextMenu{PlacementTarget=(Button)sender};
        foreach(bool audio in new[]{false,true})
            Option(menu,audio?"Audio":"Video or image overlay",()=>{
                if(tracks.Count>=20){Status.Text="20 track limit";return;}
                Remember();NewTrack(audio);TrackChanged();
                if(audio)Rail.ScrollToBottom();else Rail.ScrollToTop();
            });
        Option(menu,"Record voiceover…",()=>Voiceover(sender,e));
        menu.IsOpen=true;
    }
    void TrackChanged(){
        Pause();DrawLane();UpdateInspector();RefreshPreview(true);ProjectChanged();
    }
    void SelectTrackClips(int track){
        Pause();
        selection.Clear();
        rangeAnchor=null;
        Index=-1;
        double time=PreviewTime;
        for(int i=0;i<clips.Count;i++){
            var clip=clips[i];
            if(clip.Track!=track)continue;
            selection.Add(i);
            if(Index<0 || clip.At<clips[Index].At)Index=i;
        }
        Index=selection.FirstOrDefault(i=>clips[i].At<=time && time<clips[i].Until,Index);
        DrawLane();UpdateInspector();RefreshPreview(true);
        if(TextSelection)ShowLayer(this,new RoutedEventArgs());
        Status.Text=Index<0?"No clips on this track":$"{selection.Count} selected on {TrackBy(track).Name}";
    }
    void TrackMenu(TrackInfo track,Button button){
        var menu=new ContextMenu{PlacementTarget=button};
        Option(menu,"Select all clips on track",()=>SelectTrackClips(track.Id));
        void Set(TrackInfo t){Remember();tracks[tracks.IndexOf(track)]=t;TrackChanged();}
        Option(menu,track.Locked?"Unlock":"Lock",()=>Set(track with{Locked=!track.Locked}));
        Option(menu,track.Muted?"Unmute":"Mute",()=>Set(track with{Muted=!track.Muted}));
        Option(menu,track.Solo?"Clear solo":"Solo",()=>Set(track with{Solo=!track.Solo}));
        if(tracks.Any(t=>t.Solo))Option(menu,"Clear all solos",()=>{
            Remember();
            for(int i=0;i<tracks.Count;i++)tracks[i]=tracks[i] with{Solo=false};
            TrackChanged();
        });
        if(track.Id>=0)Option(menu,track.Hidden?"Show":"Hide",()=>Set(track with{Hidden=!track.Hidden}));
        Option(menu,"Rename…",()=>{
            var name=Microsoft.VisualBasic.Interaction.InputBox("Track name","Rename track",track.Name).Trim();
            if(name.Length>0)Set(track with{Name=name});
        });
        if(track.Id!=0 && !track.Locked){
            foreach(int dir in new[]{1,-1}){
                var group=tracks.Where(t=>Math.Sign(t.Id)==Math.Sign(track.Id)).OrderBy(t=>t.Id).ToList();
                int target=group.IndexOf(track)+dir;
                if(target<0 || target>=group.Count || group[target].Locked)continue;
                var other=group[target];
                Option(menu,dir>0?"Move up":"Move down",()=>{
                    Remember();
                    int a=tracks.IndexOf(track),b=tracks.IndexOf(other);
                    tracks[a]=track with{Id=other.Id};tracks[b]=other with{Id=track.Id};
                    for(int i=0;i<clips.Count;i++){
                        int id=clips[i].Track;
                        if(id==track.Id || id==other.Id)clips[i]=clips[i] with{Track=id==track.Id?other.Id:track.Id};
                    }
                    TrackChanged();
                });
            }
            Option(menu,"Delete track…",()=>{
                if(clips.Any(c=>c.Track==track.Id && c.IsLocked)){Status.Text="Unlock clips before deleting this track";return;}
                int count=clips.Count(c=>c.Track==track.Id);
                if(count>0 && MessageBox.Show(this,$"Remove this track and {count} clip(s)?","Delete track",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                Remember();
                for(int i=clips.Count-1;i>=0;i--)if(clips[i].Track==track.Id)clips.RemoveAt(i);
                tracks.Remove(track);
                Select(-1);TrackChanged();
            });
        }
        menu.IsOpen=true;
    }
    void Scenes(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("Main scenes",out var body,460);
        var list=new ListBox{Height=260};
        body.Children.Add(list);
        foreach(var scene in clips.Where(c=>c.Track==0).OrderBy(c=>c.At)){
            var panel=new StackPanel{Orientation=Orientation.Horizontal};
            var thumb=new Image{Source=scene.Start>0?null:scene.Poster,Width=74,Height=44};
            panel.Children.Add(thumb);
            if(scene.Kind=="Video" && scene.Start>0)SetPicture(thumb,scene,()=>{});
            panel.Children.Add(new TextBlock{Text=$"{scene.Name}\n{Clock(scene.At)} – {Clock(scene.Until)}",Margin=new(8,4,0,4)});
            list.Items.Add(new ListBoxItem{Content=panel,Tag=clips.IndexOf(scene)});
        }
        void Jump(){if(list.SelectedItem is ListBoxItem item){Select((int)item.Tag);dialog.Close();}}
        list.MouseDoubleClick+=(_,_)=>Jump();
        AddAction(body,"Jump to scene",Jump);
        AddAction(body,"Add a 5-second scene at playhead",()=>{dialog.Close();PlaceClip(BlankScene(),0,Frame(cursor));});
        dialog.ShowDialog();
    }
}

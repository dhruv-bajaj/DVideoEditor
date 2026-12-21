using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;
public partial class Editor
{
    sealed record StarterDesign(string Name,string Category,int Width,int Height,int Seconds,string[] Scenes){
        public string Ratio=>Width==Height?"1:1":Width>Height?"16:9":"9:16";
        public int Length=>Seconds*Scenes.Length;
    }
    static readonly StarterDesign[] designs=[
        new("Lyric opener","Music",1920,1080,6,["Song and artist"]),
        new("Motion title","Titles",1920,1080,4,["Animated title"]),
        new("Travel montage","Travel",1080,1080,3,["The coast","The hills","The city"]),
        new("Minimal story","Stories",1080,1920,5,["Cover","Closing message"])
    ];

    // Build independent fragments in native design coordinates, then adapt to the destination.
    static List<Clip> DesignClips(StarterDesign design,int width,int height){
        var result=new List<Clip>();
        for(int i=0;i<design.Scenes.Length;i++){
            double length=design.Seconds;
            void Add(int track,TransformSpec box,ArtSpec art,string name,string motion="None",bool slot=false){
                var clip=new Clip("",length,false,0,length){
                    At=i*length,Track=track,DisplayName=name,Art=art,Box=box,
                    Kind=art.Text.Length==0?"Shape":"Text",
                    Enter=motion,Exit=motion=="None"?"None":"Fade",
                    Slot=slot?Guid.NewGuid().ToString("N"):""
                };
                result.Add(track==0?clip with{Box=new(0,0,width,height)}:
                    Reframe(clip,design.Width,design.Height,width,height));
            }
            void Base(string color)=>Add(0,new(0,0,design.Width,design.Height),new(Color:color),design.Scenes[i]);
            void Photo(int track,double x,double y,double w,double h,string color)=>
                Add(track,new(x,y,w,h,Cover:true),new("＋   Replace media",FontSize:44,Bold:true,Background:color),
                    "Replace media · "+design.Scenes[i],"None",true);
            void Title(int track,double x,double y,double w,double h,string text,double size,string color,
                       string motion="Fade",string font="Segoe UI",string align="Center")=>
                Add(track,new(x,y,w,h),new(text,font,size,true,Color:color,Align:align),text,motion);
            switch(design.Name){
                case "Lyric opener":
                    Base("#20162D");
                    Add(1,new(1100,120,840,840),new(Color:"#F07769",Shape:"Circle"),"Sun","Zoom");
                    Photo(2,1010,195,690,690,"#704663");
                    Title(3,120,235,820,140,"N O W    P L A Y I N G",44,"#F79D89",align:"Left");
                    Title(5,110,345,890,305,"Nightfall",178,"#FFF3DA","Slide","Georgia","Left");
                    Title(4,120,640,820,140,"Artist name   /   Side A",60,"#FFE3D2",align:"Left");
                    break;
                case "Motion title":
                    Base("#111F35");
                    Add(1,new(625,205,670,670),new(Color:"#FF684A",Shape:"Circle"),"Orbit","Zoom");
                    Title(2,80,317,1760,420,"IN MOTION",265,"#FFF1C8","Slide");
                    Title(3,100,60,1720,120,"STUDIO   /   01",45,"#A9F4DE",align:"Left");
                    Title(4,100,900,1720,120,"A FILM BY YOU",45,"#A9F4DE",align:"Right");
                    break;
                case "Travel montage":
                    Base("#FAF2DF");
                    Photo(1,64,66,952,670,new[]{"#167D82","#536C45","#AB533B"}[i]);
                    Title(2,64,765,768,195,design.Scenes[i],120,"#143841","Slide","Georgia","Left");
                    Title(3,816,765,200,195,$"0{i+1}",90,"#C45232",align:"Right");
                    Title(4,68,945,940,90,"F I E L D   N O T E S     /     T R A V E L",32,"#143841",align:"Left");
                    break;
                default:
                    Base(i==0?"#EBE2CE":"#253C36");
                    if(i==0)Photo(1,92,195,896,1090,"#526D5E");
                    else Add(1,new(190,325,700,700),new(Color:"#F8BC71",Shape:"Circle"),"Golden hour","Zoom");
                    var ink=i==0?"#273F33":"#FBEDD5";
                    Title(2,70,1305,940,280,i==0?"Slow days":"Stay awhile",137,ink,"Fade","Georgia");
                    Title(3,70,1570,940,139,i==0?"A   V I S U A L   D I A R Y":"T H E   E N D",43,ink);
                    break;
            }
        }
        return result;
    }

    static List<TrackInfo> DesignTracks(List<Clip> sequence,int offset,string name)=>
        sequence.Select(c=>c.Track).Distinct().Order().Select(t=>new TrackInfo(t==0?0:t+offset,
            t==0?"Main video":$"{name} {t}")).ToList();
    static SavedProject DesignProject(StarterDesign design){
        var sequence=DesignClips(design,design.Width,design.Height);
        return new(Guid.NewGuid().ToString("N"),1,design.Name,"#101820",design.Width,design.Height,[],sequence,
            Tracks:DesignTracks(sequence,0,design.Name));
    }
    double DesignStart=>Starter && clips.Count==1?0:Tail(0);
    bool InsertDesign(StarterDesign design){
        var at=DesignStart;
        if(TrackBy(0).Locked || (at==0 && clips.Any(c=>c.Track==0 && Locked(c)))){
            Status.Text="Unlock the main track and starter first";return false;
        }
        int offset=tracks.Max(t=>t.Id);
        var fragment=DesignClips(design,projectWidth,projectHeight);
        var extra=DesignTracks(fragment,offset,design.Name).Skip(1).ToList();
        if(tracks.Count+extra.Count>20 || Math.Max(Duration,at+design.Length)>MaxSeconds+Eps){
            Status.Text="Template would exceed 20 tracks or four hours";return false;
        }
        var next=at==0 && Starter?new List<Clip>():clips.ToList();
        int first=next.Count;
        next.AddRange(fragment.Select(c=>c with{At=c.At+at,Track=c.Track==0?0:c.Track+offset}));
        if(!Valid(next)){Status.Text="Cannot insert scenes without overlapping clips";return false;}
        Remember();Pause();
        tracks.AddRange(extra);
        clips.Clear();
        foreach(var c in next)clips.Add(c);
        int slot=next.FindIndex(first,c=>c.Slot!="");
        Select(slot<0?first:slot);
        Rail.ScrollToTop();
        ProjectChanged();
        Status.Text=slot<0?"Template inserted":"Select each placeholder and choose Replace media";
        return true;
    }

    static FrameworkElement DesignPreview(StarterDesign design,int width,int height,int scene=0){
        var canvas=new Canvas{Width=width,Height=height,ClipToBounds=true};
        foreach(var c in DesignClips(design,width,height).Where(c=>c.At==scene*design.Seconds).OrderBy(c=>c.Track))
            canvas.Children.Add(Composition.Layout(c,c.Bounds(width,height)));
        return new Viewbox{Child=canvas,Stretch=Stretch.Uniform};
    }

    void Templates(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("Start with a template",out var body,800);
        var row=new Grid{Height=Math.Clamp(SystemParameters.WorkArea.Height-240,300,440)};
        row.ColumnDefinitions.Add(new(){Width=new(292)});
        row.ColumnDefinitions.Add(new());
        body.Children.Add(row);
        var browse=new DockPanel{Margin=new(0,0,16,0)};
        row.Children.Add(browse);
        var hint=new TextBlock{Text="Search by name or category",Margin=new(0,0,0,5)};
        DockPanel.SetDock(hint,Dock.Top);browse.Children.Add(hint);
        var search=new TextBox{Padding=new(8),ToolTip="Search by name or category",Margin=new(0,0,0,7)};
        DockPanel.SetDock(search,Dock.Top);browse.Children.Add(search);
        var categories=new ComboBox{ItemsSource=designs.Select(x=>x.Category).Prepend("All categories").ToArray(),
            SelectedIndex=0,Padding=new(8),Margin=new(0,0,0,7)};
        DockPanel.SetDock(categories,Dock.Top);browse.Children.Add(categories);
        var list=new ListBox{Background=ColorOf("#101B23"),BorderThickness=new(0)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        browse.Children.Add(list);
        var detail=new DockPanel{LastChildFill=true};
        Grid.SetColumn(detail,1);row.Children.Add(detail);
        var name=new TextBlock{FontSize=17,FontWeight=FontWeights.Bold,Margin=new(0,0,0,8)};
        var scenes=new ComboBox{Padding=new(6),Margin=new(0,8,0,4)};
        var impact=new TextBlock{Style=(Style)FindResource("Note")};
        var screen=new Border{Background=ColorOf("#0B141B"),Padding=new(4)};
        DockPanel.SetDock(name,Dock.Top);detail.Children.Add(name);
        DockPanel.SetDock(impact,Dock.Bottom);detail.Children.Add(impact);
        DockPanel.SetDock(scenes,Dock.Bottom);detail.Children.Add(scenes);
        detail.Children.Add(screen);
        var actions=new WrapPanel{Margin=new(0,12,0,0),HorizontalAlignment=HorizontalAlignment.Right};
        body.Children.Add(actions);
        StarterDesign? chosen=null;
        AddAction(actions,"Cancel",()=>dialog.Close()).IsCancel=true;
        var create=AddAction(actions,"Create new project…",()=>{
            if(chosen==null)return;
            dialog.Close();OpenCopy(DesignProject(chosen));
        });
        var insert=AddAction(actions,"Insert scenes",()=>{
            if(chosen==null)return;
            if(MessageBox.Show(dialog,impact.Text,"Insert "+chosen.Name+"?",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            dialog.Close();InsertDesign(chosen);
        });
        insert.Style=(Style)FindResource("Primary");
        void Preview(){
            screen.Child=chosen!=null && scenes.SelectedIndex>=0
                ?DesignPreview(chosen,projectWidth,projectHeight,scenes.SelectedIndex):null;
        }
        scenes.SelectionChanged+=(_,_)=>Preview();
        list.SelectionChanged+=(_,_)=>{
            chosen=(list.SelectedItem as ListBoxItem)?.Tag as StarterDesign;
            create.IsEnabled=insert.IsEnabled=scenes.IsEnabled=chosen!=null;
            if(chosen==null){
                name.Text="No matching templates";impact.Text="Try a different name or category.";
                scenes.ItemsSource=null;screen.Child=null;return;
            }
            var template=chosen;
            var layers=DesignClips(template,projectWidth,projectHeight);
            int slots=layers.Count(c=>c.Slot!="");
            name.Text=$"{template.Name}   /   {template.Length} s";
            impact.Text=$"Preview for insertion at {Clock(DesignStart)} in {projectWidth} × {projectHeight}. "+
                $"Adds {layers.Max(c=>c.Track)} overlay tracks and {slots} required media slots. "+
                (Starter && clips.Count==1?"Replaces the blank starter scene. ":"")+
                $"A new project uses {template.Ratio}.";
            scenes.ItemsSource=template.Scenes.Select((s,i)=>$"{i+1}.  {s}    /    {template.Seconds} s").ToArray();
            scenes.SelectedIndex=0;Preview();
        };
        void Filter(){
            list.Items.Clear();
            foreach(var d in designs.Where(x=>(categories.SelectedIndex==0 || x.Category==(string)categories.SelectedItem) &&
                (x.Name+" "+x.Category).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))){
                var card=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(1,5,1,5)};
                card.Children.Add(new Border{Width=88,Height=60,Child=DesignPreview(d,d.Width,d.Height)});
                var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(9,0,0,0)};
                info.Children.Add(new TextBlock{Text=d.Name,FontWeight=FontWeights.Bold});
                info.Children.Add(new TextBlock{Text=$"{d.Ratio}    {d.Scenes.Length} scene{(d.Scenes.Length==1?"":"s")}    {d.Length}s",FontSize=11});
                card.Children.Add(info);
                list.Items.Add(new ListBoxItem{Content=card,Tag=d,Foreground=Brushes.White,Background=ColorOf("#182D39")});
            }
            if(list.Items.Count>0)list.SelectedIndex=0;
        }
        search.TextChanged+=(_,_)=>Filter();
        categories.SelectionChanged+=(_,_)=>Filter();
        Filter();dialog.ShowDialog();
    }

    bool FillSlot(Clip media){
        if(!CanEdit() || Current is not Clip slot || slot.Slot=="")return false;
        if(media.Kind is not ("Video" or "Image") || media.Missing || !File.Exists(media.FilePath)){
            Status.Text="Choose an available image or video";return false;
        }
        if(media.Kind=="Video" && media.Duration<slot.Length){
            Status.Text=$"Choose a video at least {slot.Length:0.##} seconds long";return false;
        }
        var filled=media with{At=slot.At,Track=slot.Track,Start=0,End=slot.Length,
            Duration=Math.Max(media.Duration,slot.Length),Box=slot.Box,LabelColor=slot.LabelColor,
            Enter=slot.Enter,Exit=slot.Exit,EnterSeconds=slot.EnterSeconds,ExitSeconds=slot.ExitSeconds,Ease=slot.Ease};
        Remember();Pause();
        if(!assets.Any(c=>c.Id==media.Id)){assets.Add(media);RefreshMedia();}
        clips[Index]=filled;
        Select(Index);ProjectChanged();Status.Text="Media replaced";
        return true;
    }
    async void ReplaceSlot(){
        if(!CanEdit() || Current is not Clip slot || slot.Slot=="")return;
        var dialog=PanelDialog("Replace media",out var body,460);
        body.Children.Add(new TextBlock{Text=$"Choose an image or a video at least {slot.Length:0.##} seconds long.",
            Style=(Style)FindResource("Note")});
        var list=new ListBox{Height=180,Margin=new(0,8,0,8)};
        body.Children.Add(list);
        foreach(var item in assets.Where(c=>!c.Missing && (c.Kind=="Image" || c.Kind=="Video" && c.Duration>=slot.Length))){
            var entry=new ListBoxItem{Tag=item,Content=item.Name,ToolTip=item.FilePath};
            list.Items.Add(entry);
            if(item==Library.SelectedItem as Clip)entry.IsSelected=true;
        }
        if(list.SelectedIndex<0 && list.Items.Count>0)list.SelectedIndex=0;
        string? file=null;
        AddAction(body,"Use selected media",()=>dialog.DialogResult=true).IsEnabled=list.Items.Count>0;
        AddAction(body,"Browse files…",()=>{
            var pick=new OpenFileDialog{Filter=MediaTypes};
            if(pick.ShowDialog(dialog)==true){file=pick.FileName;dialog.DialogResult=true;}
        });
        AddAction(body,"Cancel",()=>dialog.Close()).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        if(file==null){if(list.SelectedItem is ListBoxItem entry)FillSlot((Clip)entry.Tag);return;}
        await Run(async ()=>{
            CheckSize(file);
            var media=assets.Find(c=>file.Equals(c.FilePath,StringComparison.OrdinalIgnoreCase))??await Engine.Probe(file);
            if(ReferenceEquals(Current,slot))FillSlot(media);
        });
    }

    bool CheckTemplates(Clip image,Clip video){
        foreach(var d in designs){
            var original=DesignProject(d);
            var copy=DesignProject(d);
            if(!Valid(original.Timeline) || original.Timeline.Any(c=>c.Box?.IsValid()!=true) ||
                original.Timeline.Select(c=>c.Id).Intersect(copy.Timeline.Select(c=>c.Id)).Any())return false;
            var preview=DesignPreview(d,1080,1920);
            preview.Measure(new Size(320,180));preview.Arrange(new Rect(0,0,320,180));
        }
        int count=clips.Count;
        if(!InsertDesign(designs[0]) || Current is not Clip slot || slot.Slot=="")return false;
        if(FillSlot(video with{Duration=1}) || FillSlot(image with{Kind="Audio"}))return false;
        if(!FillSlot(image) || Current is not Clip filled || filled.Box!=slot.Box || filled.Length!=slot.Length || filled.Slot!="")return false;
        var e=new RoutedEventArgs();
        Undo(this,e);
        if(Current!=slot)return false;
        var before=clips.ToArray();
        double at=Tail(0);
        if(!InsertDesign(designs[2]) || !before.SequenceEqual(clips.Take(before.Length)) ||
            clips.Skip(before.Length).Any(c=>c.At<at) || !Valid(clips))return false;
        Undo(this,e);Undo(this,e);
        return clips.Count==count;
    }
}

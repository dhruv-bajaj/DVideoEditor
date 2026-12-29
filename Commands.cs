using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Luma;
public partial class Editor
{
    Clip[] copied=[];
    void ShortcutHelp(object sender,RoutedEventArgs e)=>ShowKeys();
    void MixClick(object sender,RoutedEventArgs e)=>AudioSettings();
    static bool HasSound(Clip c)=>c.Kind=="Audio" || (c.Kind=="Video" && c.Audio);
    void EditGroup(Func<Clip,Clip> edit,bool locking=false){
        if(selection.Count==0 || selection.Any(i=>TrackBy(clips[i].Track).Locked) || (!locking && !CanEdit(false))){
            Status.Text="Select unlocked clips first";return;
        }
        Pause();Remember();
        foreach(int i in selection)clips[i]=edit(clips[i]);
        TrackChanged();
    }
    void ToggleMute(){
        var targets=selection.Select(i=>clips[i]).Where(HasSound).ToList();
        if(targets.Count==0){Status.Text="Select a clip with audio";return;}
        bool mute=targets.Any(c=>!c.Muted);
        EditGroup(c=>HasSound(c)?c with{Muted=mute}:c);
    }
    void ToggleLock(){
        bool locked=selection.Any(i=>!clips[i].IsLocked);
        EditGroup(c=>c with{IsLocked=locked},true);
    }
    void CopySelection(bool cut){
        if(selection.Count==0 || (cut&&!CanEdit(false)))return;
        copied=selection.Select(i=>clips[i]).OrderBy(c=>c.At).ToArray();
        if(cut)DeleteSelection(false);
        Status.Text=$"{copied.Length} clip(s) "+(cut?"cut":"copied");
    }
    void Paste(double at,int? target=null){
        if(copied.Length==0){Status.Text="Copy a timeline clip first";return;}
        int start=clips.Count;
        var edits=clips.ToList();
        bool singleLane=copied.All(c=>c.Track==copied[0].Track);
        foreach(var source in IndependentCopies(copied)){
            int id=singleLane ? target??source.Track : source.Track;
            if(!tracks.Any(t=>t.Id==id && !t.Locked) || !Compatible(source,id)){
                Status.Text="Choose an unlocked track of the same type";return;
            }
            var c=source;
            if(c.SourceFile){
                var asset=assets.FirstOrDefault(x=>x.Id==source.Id);
                if(asset==null){Status.Text="The copied media is no longer in this project";return;}
                c=WithSource(c,asset);
            }else c=c with{Id=Guid.NewGuid().ToString("N")};
            edits.Add(c with{Track=id,At=at+(source.At-copied[0].At),IsLocked=false});
        }
        if(!Commit(edits,start))return;
        selection.UnionWith(Enumerable.Range(start,copied.Length));
        DrawLane();UpdateInspector();UpdateCanvasTools();
    }
    void CloseGap(int lane,double at){
        var next=clips.Where(c=>c.Track==lane && c.At>=at-Eps).OrderBy(c=>c.At).FirstOrDefault();
        if(next==null)return;
        double edge=clips.Where(c=>c.Track==lane && c.At<next.At).Select(c=>c.Until).DefaultIfEmpty().Max();
        if(next.At-edge<Eps){Status.Text="No gap before this clip";return;}
        var edits=clips.Select(c=>c.Track==lane && c.At>=next.At?c with{At=edge+(c.At-next.At)}:c).ToList();
        if(SyncMoves(edits))Commit(edits,clips.IndexOf(next));
    }
    void InsertTrack(bool audio){
        if(tracks.Count>=20){Status.Text="20 track limit";return;}
        Remember();NewTrack(audio);TrackChanged();
        if(audio)Rail.ScrollToBottom();else Rail.ScrollToTop();
    }
    void SpeedMenu(){
        if(!CanEdit() || Current is not Clip c || c.Kind is not ("Video" or "Audio"))return;
        var menu=new ContextMenu{PlacementTarget=Rail,Placement=PlacementMode.Center};
        foreach(double n in new[]{.5,1,1.5,2})Option(menu,$"{n}×",()=>Replace(c with{Speed=n}));
        menu.IsOpen=true;
    }
    void TransitionForSelection(){
        if(!CanEdit())return;
        if(CanTransition(Index))EditTransition(Index);
        else Status.Text="Place two video or image clips side by side and select the first";
    }
    void TimelineMenu(object sender,MouseButtonEventArgs e){
        if(Lane.IsMouseCaptured)return;
        e.Handled=true;Pause();Rail.Focus();
        var p=e.GetPosition(Lane);
        int hit=Hit(p);
        double at=Frame(Seconds(p.X));
        int? lane=p.Y>=Rail.VerticalOffset+Ruler?RowAt(p.Y):null;
        if(hit>=0){
            SelectMembership(hit,Keyboard.Modifiers);
            if(cursor<=clips[hit].At || cursor>=clips[hit].Until)cursor=Math.Clamp(at,clips[hit].At,clips[hit].Until);
            DrawLane();UpdateInspector();RefreshPreview(true);
        }
        var menu=BuildMenu(hit,at,lane);
        menu.IsOpen=true;
    }
    ContextMenu BuildMenu(int hit,double at,int? lane){
        var menu=new ContextMenu{PlacementTarget=Lane,Placement=PlacementMode.MousePoint,MinWidth=228};
        void Add(string label,string key,Action action,bool enabled=true){
            var item=new MenuItem{Header=label,InputGestureText=key,IsEnabled=enabled};
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);
        }
        void Line()=>menu.Items.Add(new Separator{Margin=new Thickness(6,1,6,1)});
        var e=new RoutedEventArgs();
        if(hit<0){
            if(lane==null){
                Add("Add timeline marker here","B",()=>AddMarker(-1,at),at<=Duration+Eps);
                Add("Find markers…","Ctrl+Shift+B",ShowMarkers);
            }
            if(lane is int trackId)Add("Select all on track","",()=>SelectTrackClips(trackId));
            Add("Paste here","Ctrl+V",()=>Paste(at,lane),copied.Length>0);
            if(lane is int id)Add("Close gap","",()=>CloseGap(id,at),!TrackBy(id).Locked && clips.Any(c=>c.Track==id && c.At>at));
            Line();
            Add("Add visual track","",()=>InsertTrack(false));
            Add("Add audio track","",()=>InsertTrack(true));
            Add("Record voiceover…","",()=>Voiceover(this,e));
            Add("Keyboard shortcuts","?",ShowKeys);
            return menu;
        }
        var c=clips[hit];
        var group=selection.Select(i=>clips[i]).ToList();
        Add("Select all on track","",()=>SelectTrackClips(c.Track));
        bool one=group.Count==1,edit=!group.Any(Locked);
        if(!one)Add("Group","Ctrl+G",()=>SetAssociation(false,false),edit);
        if(group.Any(x=>x.GroupId!=null))Add("Ungroup","Ctrl+Shift+G",()=>SetAssociation(false,true),edit);
        if(!one)Add("Link clips","Ctrl+J",()=>SetAssociation(true,false),edit);
        if(group.Any(x=>x.LinkId!=null))Add("Unlink clips","Ctrl+Shift+J",()=>SetAssociation(true,true),edit);
        if(!one)Add("Duplicate selection","Ctrl+D",DuplicateSelection,edit);
        if(one && c.Kind!="Background")Add("Copy attributes","Ctrl+Shift+C",CopyAttributes);
        if(copiedAttributes!=null)Add("Paste attributes…","Ctrl+Shift+V",PasteAttributes,edit);
        ProxyMenu(menu,group);
        if(!one && c.Kind is "Video" or "Image")Add("Crop and reframe…","",CropDialog,!Locked(c) && !c.PositionLocked);
        if(!one && TextSelection){
            Add("Animate text…","",()=>MotionClick(this,e),edit);
            Add("Styles and effects…","",StyleGallery,edit);
            Add("Font and style…","",()=>ShowStyle(this,e),edit);
            Line();
        }
        if(one){
            bool position=edit && !c.PositionLocked && !TrackBy(c.Track).Hidden;
            if(c.Kind is "Image" or "Video"){
                Add("Crop and reframe…","",CropDialog,position);
                Add("Free crop and shapes…","",FreeCropDialog,position);
                if(c.Kind=="Video"){
                    Add("Smart 9:16…","",()=>PortraitClick(this,e),position);
                    Add("Import embedded subtitles…","",ImportEmbeddedSubtitles);
                    Add("Freeze frame…","",FreezeFrame,edit && !c.Missing);
                    Add("Reverse video…","",ReverseVideo,edit && !c.Missing);
                }
                Add("Effects and filters…","",EffectsDialog,edit);
                Add(c.CircleCrop?"Remove circular crop":"Circular webcam crop","",ToggleCircle,position);
                Add("Place webcam in corner","",WebcamInset,position);
                Line();
            }
            if(c.Kind is "Text" or "Caption"){
                Add("Edit text…","Enter",EditSelectedText,edit);
                Add("Styles and effects…","",StyleGallery,edit);
                Add("Browse fonts…","",BrowseFonts,edit);
                Add("Font and style…","",()=>ShowStyle(this,e),edit);
                menu.Items.Add(TextOptions(c,edit));
                Add("Copy style","Ctrl+Alt+C",CopyStyle);
                Add("Paste style","Ctrl+Alt+V",PasteStyle,edit && copiedStyle!=null);
                Line();
            }
            if(c.Kind=="Image")menu.Items.Add(ImageOptions(c,edit));
            if(c.Kind is "Video" or "Image" or "Shape")Add("Set as background","",SetLayerBackground,position);
            if(c.Kind is "Image" or "Video"){
                Add("Fit to canvas","",()=>FitMedia(false),position);
                Add("Fill canvas","",()=>FitMedia(true),position);
            }
            if(c.Slot.Length>0)Add("Replace media…","",ReplaceSlot,edit);
            if(CanAnimate(c))Add("Animate…","",()=>MotionClick(this,e),edit);
            Add("Split at playhead","S",()=>Split(this,e),edit && cursor-c.At>=1d/30-Eps && c.Until-cursor>=1d/30-Eps);
            Add("Duplicate","Ctrl+D",()=>Duplicate(this,e),edit);
        }
        Add("Cut","Ctrl+X",()=>CopySelection(true),edit);
        Add("Copy","Ctrl+C",()=>CopySelection(false));
        Add("Paste at playhead","Ctrl+V",()=>Paste(cursor),copied.Length>0);
        Line();
        if(group.Any(HasSound)){
            Add(group.Any(x=>HasSound(x)&&!x.Muted)?"Mute":"Unmute","M",ToggleMute,edit);
            if(one){
                Add("Volume, fades and ducking…","",AudioSettings,edit);
                if(c.Kind=="Video")Add("Detach audio","Ctrl+Shift+D",DetachAudio,edit);
            }
        }
        if(one && c.Kind is "Video" or "Audio")Add("Change speed…","Ctrl+R",SpeedMenu,edit);
        if(one && c.Kind is "Video" or "Image")
            Add(c.Transition=="None"?"Add transition…":"Edit transition…","Ctrl+T",TransitionForSelection,edit && CanTransition(hit));
        if(one && c.Kind is not ("Audio" or "Background")){
            bool position=edit && !c.PositionLocked && !TrackBy(c.Track).Hidden;
            Add("Bring to front","Ctrl+Shift+]",()=>Level(2),position);
            Add("Bring forward","Ctrl+]",()=>Level(1),position);
            Add("Send backward","Ctrl+[",()=>Level(-1),position);
            Add("Send to back","Ctrl+Shift+[",()=>Level(-2),position);
            Add(c.PositionLocked?"Unlock position":"Lock position","",TogglePositionLock,edit);
            Add(c.LayerHidden?"Show layer":"Hide layer","",()=>ToggleLayerHidden(hit),edit && !TrackBy(c.Track).Hidden);
        }
        Add(group.All(x=>x.IsLocked)?"Unlock":"Lock","Ctrl+L",ToggleLock,group.All(x=>!TrackBy(x.Track).Locked));
        var colors=new MenuItem{Header="Color label",IsEnabled=edit};
        foreach(var (name,hex) in new[]{("None",""),("Mint","#64E5BA"),("Sky","#76BBFF"),("Violet","#B69BFF"),("Amber","#FFCA75"),("Coral","#FF8883")}){
            var item=new MenuItem{Header=name,IsChecked=group.All(x=>x.LabelColor==hex)};
            if(hex!="")item.Icon=new Border{Background=ColorOf(hex),Width=12,Height=12,CornerRadius=new(3)};
            item.Click+=(_,_)=>EditGroup(x=>x with{LabelColor=hex});
            colors.Items.Add(item);
        }
        var custom=new MenuItem{Header="Custom color…"};
        custom.Click+=(_,_)=>{
            if(PickColor(c.LabelColor==""?"#64E5BA":c.LabelColor,false,out string hex))
                EditGroup(x=>x with{LabelColor=hex});
        };
        colors.Items.Add(custom);
        menu.Items.Add(colors);
        Line();
        Add("Remove","Delete",()=>Remove(this,e),edit);
        Add("Ripple delete","Shift+Delete",()=>DeleteSelection(true,true),edit);
        return menu;
    }
    bool Shortcut(KeyEventArgs e){
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(Current?.Kind is "Text" or "Caption"){
            switch((Keyboard.Modifiers,key)){
                case (ModifierKeys.None,Key.Enter) when Rail.IsKeyboardFocusWithin || Handles.IsKeyboardFocusWithin:EditSelectedText();return true;
                case (ModifierKeys.Control|ModifierKeys.Alt,Key.C):CopyStyle();return true;
                case (ModifierKeys.Control|ModifierKeys.Alt,Key.V):PasteStyle();return true;
                case (ModifierKeys.Control,Key.B):ChangeStyle(a=>a with{Bold=!a.Bold});return true;
                case (ModifierKeys.Control,Key.I):ChangeStyle(a=>a with{Italic=!a.Italic});return true;
                case (ModifierKeys.Control,Key.U):ChangeStyle(a=>a with{Underline=!a.Underline});return true;
            }
        }
        switch((Keyboard.Modifiers,key)){
            case (ModifierKeys.Control,Key.A):
                Pause();selection.UnionWith(Enumerable.Range(0,clips.Count));
                if(Current==null && clips.Count>0)Index=0;
                DrawLane();UpdateInspector();UpdateCanvasTools();break;
            case (ModifierKeys.Control,Key.D): Duplicate(this,e);break;
            case (ModifierKeys.Control,Key.G): SetAssociation(false,false);break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.G): SetAssociation(false,true);break;
            case (ModifierKeys.Control,Key.J): SetAssociation(true,false);break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.J): SetAssociation(true,true);break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.C): CopyAttributes();break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.V): PasteAttributes();break;
            case (ModifierKeys.Control,Key.X): CopySelection(true);break;
            case (ModifierKeys.Control,Key.C): CopySelection(false);break;
            case (ModifierKeys.Control,Key.V): Paste(cursor);break;
            case (ModifierKeys.Control,Key.L): ToggleLock();break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.D):
                if(CanEdit() && Current is {Kind:"Video",Audio:true})DetachAudio();
                break;
            case (ModifierKeys.Control,Key.R): SpeedMenu();break;
            case (ModifierKeys.Control,Key.T): TransitionForSelection();break;
            case (ModifierKeys.Control,Key.OemCloseBrackets): Level(1);break;
            case (ModifierKeys.Control,Key.OemOpenBrackets): Level(-1);break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.OemCloseBrackets): Level(2);break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.OemOpenBrackets): Level(-2);break;
            case (ModifierKeys.None,Key.M): ToggleMute();break;
            case (ModifierKeys.None,Key.B): if(!e.IsRepeat)AddMarker(-1,cursor);break;
            case (ModifierKeys.Shift,Key.B): if(!e.IsRepeat)MarkSelectedClip();break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.B): ShowMarkers();break;
            case (ModifierKeys.None,Key.OemOpenBrackets): JumpMarker(false);break;
            case (ModifierKeys.None,Key.OemCloseBrackets): JumpMarker(true);break;
            case (ModifierKeys.None,Key.Escape): Select(-1);break;
            case (ModifierKeys.Shift,Key.Left): SeekProject(cursor-5);break;
            case (ModifierKeys.Shift,Key.Right): SeekProject(cursor+5);break;
            case (ModifierKeys.Shift,Key.Delete): DeleteSelection(true,true);break;
            case (ModifierKeys.Shift,Key.Z): Fit(this,e);break;
            case (ModifierKeys.Shift,Key.OemQuestion):
            case (ModifierKeys.None,Key.F1): ShowKeys();break;
            default:return false;
        }
        return true;
    }
    void ShowKeys(){
        var dialog=PanelDialog("Keyboard shortcuts",out var body,470);
        var list=new StackPanel();
        body.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxHeight=Math.Min(470,SystemParameters.WorkArea.Height*.62)});
        void Row(string action,string key){
            var row=new DockPanel{Margin=new(2,4,12,4)};
            var keys=new TextBlock{Text=key,Foreground=(System.Windows.Media.Brush)FindResource("Accent"),FontWeight=FontWeights.SemiBold};
            DockPanel.SetDock(keys,Dock.Right);
            row.Children.Add(keys);
            row.Children.Add(new TextBlock{Text=action});list.Children.Add(row);
        }
        Row("Play or pause","Space");Row("Step one frame","← / →");Row("Jump five seconds","Shift + ← / →");
        Row("Start or end","Home / End");Row("Preview window","F10");Row("Fullscreen","F11");
        Row("Split at playhead","S");Row("Duplicate","Ctrl + D");Row("Cut, copy, paste","Ctrl + X / C / V");
        Row("Remove","Delete");Row("Ripple delete","Shift + Delete");Row("Select all or deselect","Ctrl + A / Esc");
        Row("Extend selection","Shift + click for range, Ctrl + click to toggle");Row("Lock or unlock clips","Ctrl + L");
        Row("Mute or unmute","M");Row("Detach audio","Ctrl + Shift + D");Row("Speed","Ctrl + R");
        Row("Transition after clip","Ctrl + T");Row("Raise or lower","Ctrl + ] / [");
        Row("Move to front or back","Ctrl + Shift + ] / [");
        Row("Zoom timeline","Ctrl + wheel");Row("Fit timeline","Shift + Z");
        Row("Add timeline or clip marker","B / Shift + B");
        Row("Find markers","Ctrl + Shift + B");Row("Previous or next marker","[ / ]");
        Row("Nudge on canvas","Arrows or Shift + arrows");
        Row("Edit selected text","Enter");Row("Bold, italic, underline","Ctrl + B / I / U");
        Row("Copy or paste text style","Ctrl + Alt + C / V");
        Row("Group / ungroup","Ctrl + G / Ctrl + Shift + G");
        Row("Edit one group member","Alt + click timeline clip");
        Row("Link / unlink in time","Ctrl + J / Ctrl + Shift + J");
        Row("Copy / paste attributes","Ctrl + Shift + C / V");
        Row("Undo or redo","Ctrl + Z / Y");Row("New, open, save","Ctrl + N / O / S");
        Row("Save as","Ctrl + Shift + S");Row("Show shortcuts","? or F1");
        AddAction(body,"Close",()=>dialog.Close()).IsCancel=true;
        dialog.ShowDialog();
    }
}

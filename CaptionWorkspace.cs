using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luma;

public partial class CaptionWorkspace : UserControl
{
    public CaptionWorkspace()=>InitializeComponent();
}

public partial class Editor
{
    CaptionWorkspace? captionDesk;
    bool auditDirty=true,refreshingCues;
    List<CaptionAudit> deskCues=[];
    TrackInfo[] auditedTracks=[];
    string? captionQuery;

    FrameworkElement BuildCaptionWorkspace(){
        if(captionDesk!=null)return captionDesk;
        var desk=captionDesk=new CaptionWorkspace();
        clips.CollectionChanged+=(_,_)=>auditDirty=true;
        desk.IsVisibleChanged+=(_,_)=>RefreshCaptionWorkspace();
        desk.Search.TextChanged+=(_,_)=>RefreshCaptionWorkspace();
        desk.Manage.Click+=CaptionsClick;
        desk.Review.Click+=ReviewClick;
        desk.ApplyAll.Click+=(_,_)=>{
            if(Current is {Kind:"Caption",Art:{} style} && selection.Count==1)ApplyTextStyle(style,true);
        };
        void Jump(CaptionAudit cue){
            if(cue.Index>=clips.Count || !ReferenceEquals(cue.Cue,clips[cue.Index]))return;
            Select(cue.Index);
            Rail.ScrollToVerticalOffset(Array.FindIndex(Rows,t=>t.Id==cue.Cue.Track)*Row);
        }
        desk.Cues.SelectionChanged+=(_,_)=>{
            if(!refreshingCues && desk.Cues.SelectedItem is CaptionAudit cue)Jump(cue);
        };
        // Re-clicking a selected cue should also jump back to its start.
        desk.Cues.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(e.OriginalSource is DependencyObject child &&
               ItemsControl.ContainerFromElement(desk.Cues,child) is ListBoxItem {IsSelected:true,Content:CaptionAudit cue})
                Jump(cue);
        };
        desk.Words.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){
                desk.Words.Text=Current?.Art?.Text??"";
                e.Handled=true;
                desk.Cues.Focus();
            }else if(e.Key==Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){
                e.Handled=true;
                if(SaveWorkspaceCue())desk.Cues.Focus();
            }
        };
        desk.Words.LostKeyboardFocus+=(_,_)=>{
            if(!refreshingCues && !SaveWorkspaceCue())desk.Words.Text=Current?.Art?.Text??"";
        };
        return desk;
    }

    bool SaveWorkspaceCue(){
        if(captionDesk is not {} desk || desk.Words.Tag is not Clip cue ||
           !ReferenceEquals(Current,cue) || cue.Art is not {} art || !desk.Words.IsEnabled)return true;
        try{
            string text=CleanCaption(desk.Words.Text);
            if(text==art.Text.ReplaceLineEndings("\n"))return true;
            var motion=cue.Animation;
            if(motion is {Timing.Length:>0} &&
               TextMotion.UnitCount(text,"Word")!=TextMotion.UnitCount(art.Text,"Word"))
                motion=motion with{Timing=""};
            return Replace(cue with{DisplayName=CueName(text),Art=art with{Text=text,Rich=""},Animation=motion});
        }catch(FormatException ex){Status.Text=ex.Message;return false;}
    }

    void RefreshCaptionWorkspace(){
        if(refreshingCues || captionDesk is not {IsVisible:true} desk)return;
        refreshingCues=true;
        try{
            // Selection and scrubbing can refresh the inspector without changing the audit.
            string query=desk.Search.Text.Trim();
            if(auditDirty || !tracks.SequenceEqual(auditedTracks)){
                deskCues=AuditCaptions();
                auditedTracks=tracks.ToArray();
                auditDirty=false;
                captionQuery=null;
            }
            if(query!=captionQuery){
                captionQuery=query;
                desk.Cues.ItemsSource=query.Length==0?deskCues:
                    deskCues.Where(c=>c.Words.Contains(query,StringComparison.OrdinalIgnoreCase)).ToList();
                desk.Review.IsEnabled=deskCues.Count>0;
                desk.Empty.Text=deskCues.Count==0?"Choose Add / SRT to create or import captions.":
                    desk.Cues.Items.Count==0?"No matching captions.":"";
            }
            var selected=Current?.Kind=="Caption" && selection.Count==1?
                deskCues.FirstOrDefault(r=>r.Index==Index):null;
            if(!ReferenceEquals(selected,desk.Cues.SelectedItem)){
                desk.Cues.SelectedItem=selected!=null && desk.Cues.Items.Contains(selected)?selected:null;
                if(desk.Cues.SelectedItem!=null)desk.Cues.ScrollIntoView(selected);
            }
            desk.EditorArea.Visibility=selected==null?Visibility.Collapsed:Visibility.Visible;
            desk.Words.IsEnabled=desk.ApplyAll.IsEnabled=selected!=null && !Locked(selected.Cue)
                && !TrackBy(selected.Cue.Track).Hidden && !selected.Cue.LayerHidden;
            if(!ReferenceEquals(desk.Words.Tag,selected?.Cue)){
                desk.Words.Tag=selected?.Cue;
                desk.Words.Text=selected?.Cue.Art?.Text??"";
            }
            if(selected!=null){
                desk.CueTitle.Text=$"{selected.Stamp}   ·   "+(desk.Words.IsEnabled?"Enter to save":"Locked or hidden")+"   ·   "+selected.Track;
                desk.CueTitle.ToolTip=selected.Hint;
            }
        }finally{refreshingCues=false;}
    }
}

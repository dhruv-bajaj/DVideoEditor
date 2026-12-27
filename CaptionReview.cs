using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Luma;

public partial class Editor
{
    sealed record CaptionAudit(int Index,Clip Cue,string Track,string Access,string Differences,
        bool PositionMismatch,bool StyleMismatch,string Comparison){
        public string Start=>SrtTime(Cue.At);
        public string End=>SrtTime(Cue.Until);
        public string Words=>(Cue.Art?.Text??"").ReplaceLineEndings(" ");
        public string Flags=>PositionMismatch && StyleMismatch?"Position + style":
            PositionMismatch?"Position":StyleMismatch?"Style":"Matches";
        public string Stamp=>Cue.At>=3600?Start[..8]:Start[3..8];
        public string Warning=>PositionMismatch || StyleMismatch?"⚠ "+Flags:"";
        public string Hint=>$"{Track}   {Start} → {End}\n{Words}"+
            (Differences==""?"":"\nCheck "+Differences)+(Access==""?"":"\n"+Access);
    }

    // Compare presentation independently of wording, span offsets, animation and timing.
    static ArtSpec CaptionAppearance(Clip cue){
        var art=cue.Art??BaseCaption;
        return art with{Text="",Rich="",Effects=art.Effects??new(),Color=art.Color.ToUpperInvariant(),
            Background=art.Background.ToUpperInvariant(),PadX=art.BackgroundFit=="Fit text"?art.PadX:0,
            PadY=art.BackgroundFit=="Layer"?0:art.PadY};
    }
    List<CaptionAudit> AuditCaptions(int reference=-1){
        var rows=new List<CaptionAudit>();
        var cues=clips.Select((cue,index)=>(cue,index)).Where(x=>x.cue.Kind=="Caption")
            .OrderBy(x=>x.cue.At).ThenBy(x=>x.cue.Track);
        // Stable order makes the earliest cue the tie breaker, separately for each property group.
        static T Common<T>(IEnumerable<T> items)=>items.GroupBy(x=>x).OrderByDescending(g=>g.Count()).First().Key;
        foreach(var group in cues.GroupBy(x=>x.cue.Track)){
            var track=TrackBy(group.Key);
            var baseline=group.FirstOrDefault(x=>x.index==reference).cue;
            var items=group.Select(x=>{
                var b=x.cue.Bounds(projectWidth,projectHeight);
                return (x.cue,x.index,appearance:CaptionAppearance(x.cue),
                    placement:(X:Math.Round(b.X),Y:Math.Round(b.Y),W:Math.Round(b.W),H:Math.Round(b.H),Angle:Math.Round(b.Rotation,1)));
            }).ToList();
            var expected=items.FirstOrDefault(x=>x.index==reference);
            var position=baseline==null?Common(items.Select(x=>x.placement)):expected.placement;
            var style=baseline==null?Common(items.Select(x=>x.appearance)):expected.appearance;
            string comparison=baseline==null?"Most common on track":$"Reference at {SrtTime(baseline.At)}";
            foreach(var x in items){
                var a=x.appearance;
                var differences=new List<string>();
                if(position.X!=x.placement.X || position.Y!=x.placement.Y)differences.Add("position");
                if(position.W!=x.placement.W || position.H!=x.placement.H)differences.Add("box size");
                if(position.Angle!=x.placement.Angle)differences.Add("rotation");
                if(a.FontFamily!=style.FontFamily || a.FontSize!=style.FontSize)differences.Add("font or size");
                if(a.Bold!=style.Bold || a.Italic!=style.Italic || a.Underline!=style.Underline)differences.Add("emphasis");
                if(a.Color!=style.Color)differences.Add("text color");
                if(a.Background!=style.Background || a.BackgroundFit!=style.BackgroundFit ||
                   a.PadX!=style.PadX || a.PadY!=style.PadY)differences.Add("background");
                if(a.LineHeight!=style.LineHeight || a.Align!=style.Align)differences.Add("alignment or spacing");
                if(a.Effects!=style.Effects)differences.Add("effects");
                if(a!=style && differences.Count==0)differences.Add("formatting");
                var access=new List<string>();
                if(Locked(x.cue))access.Add("Locked");
                if(track.Hidden || x.cue.LayerHidden)access.Add("Hidden");
                if(x.cue.PositionLocked)access.Add("Position locked");
                if(!string.IsNullOrEmpty(x.cue.Art?.Rich))access.Add("Word formatting");
                rows.Add(new(x.index,x.cue,track.Name,string.Join(" · ",access),string.Join(", ",differences),
                    x.placement!=position,a!=style,comparison));
            }
        }
        return rows.OrderBy(r=>r.Cue.At).ThenBy(r=>r.Cue.Track).ToList();
    }

    void ReviewCaptions(){
        var rows=AuditCaptions();
        if(rows.Count==0){Status.Text="Add captions or import an SRT file to review captions.";return;}
        var dialog=PanelDialog("Review captions",out var body,936);
        var note=(Style)FindResource("Note");
        body.Children.Add(new TextBlock{Style=note,Text="Compare each track’s most common placement and style. Ties use the earliest cue. Word formatting and animation are separate."});
        var filters=new WrapPanel{Margin=new(0,6,0,6)};
        body.Children.Add(filters);
        var lanes=rows.Select(r=>r.Cue.Track).Distinct().ToArray();
        var track=new ComboBox{Width=193,Margin=new(3),ItemsSource=lanes.Select(id=>TrackBy(id).Name).Prepend("All tracks").ToList(),SelectedIndex=0};
        var flags=new ComboBox{Width=170,Margin=new(3),ItemsSource=new[]{"All captions","Any difference","Position differs","Style differs"},SelectedIndex=0};
        var search=new TextBox{Width=230,Margin=new(3),ToolTip="Search caption text"};
        filters.Children.Add(track);filters.Children.Add(flags);
        filters.Children.Add(new TextBlock{Text="Find",VerticalAlignment=VerticalAlignment.Center,Margin=new(10,0,4,0)});
        filters.Children.Add(search);
        var total=new TextBlock{Style=note};
        body.Children.Add(total);
        var grid=new GridView{AllowsColumnReorder=false};
        void Column(string name,double width,string binding)=>grid.Columns.Add(new GridViewColumn{
            Header=name,Width=width,DisplayMemberBinding=new Binding(binding)});
        Column("Start",105,"Start");Column("End",105,"End");Column("Track",120,"Track");
        Column("Caption",304,"Words");Column("Review",119,"Flags");Column("Details",105,"Access");
        var list=new ListView{ItemContainerStyle=(Style)FindResource("CueRow"),View=grid,SelectionMode=SelectionMode.Single,Margin=new(3),
            Height=Math.Clamp(SystemParameters.WorkArea.Height-423,130,385)};
        list.SetResourceReference(Control.BackgroundProperty,"Field");
        list.SetResourceReference(Control.ForegroundProperty,"Ink");
        list.SetResourceReference(Control.BorderBrushProperty,"Line");
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        body.Children.Add(list);
        var detail=new TextBlock{Style=note,Height=64,TextTrimming=TextTrimming.CharacterEllipsis};
        body.Children.Add(detail);
        var actions=new WrapPanel();
        body.Children.Add(actions);
        bool position=false;
        void Jump(bool layer){
            if(list.SelectedItem is not CaptionAudit item)return;
            position=layer;
            dialog.DialogResult=true;
        }
        var edit=AddAction(actions,"Go to style",()=>Jump(false));
        edit.Style=(Style)FindResource("Primary");edit.IsDefault=true;
        var move=AddAction(actions,"Go to position",()=>Jump(true));
        int reference=-1;
        var use=AddAction(actions,"Use as track reference",()=>{});
        var reset=AddAction(actions,"Reset reference",()=>{});
        use.Click+=(_,_)=>{
            if(list.SelectedItem is not CaptionAudit item)return;
            reference=item.Index;rows=AuditCaptions(reference);Refresh();
        };
        reset.Click+=(_,_)=>{reference=-1;rows=AuditCaptions();Refresh();};
        AddAction(actions,"Close",dialog.Close).IsCancel=true;
        void Details(){
            var selected=list.SelectedItem as CaptionAudit;
            move.IsEnabled=edit.IsEnabled=use.IsEnabled=selected!=null;
            if(selected==null){detail.Text="No matching captions.";return;}
            var box=selected.Cue.Bounds(projectWidth,projectHeight);
            string difference=selected.Differences==""?"Matches":$"Check {selected.Differences}";
            detail.Text=$"{selected.Comparison}   ·   {difference}   ·   X {box.X:0}   Y {box.Y:0}   ·   {selected.Cue.Art?.FontFamily} {selected.Cue.Art?.FontSize:0.#} px   {selected.Access}\n{selected.Words}";
            detail.ToolTip=detail.Text;
        }
        void Refresh(){
            int keep=(list.SelectedItem as CaptionAudit)?.Index??Index;
            string query=search.Text.Trim();
            var scope=rows.Where(r=>(track.SelectedIndex<=0 || r.Cue.Track==lanes[track.SelectedIndex-1]) &&
                (query.Length==0 || r.Words.Contains(query,StringComparison.OrdinalIgnoreCase))).ToList();
            var visible=scope.Where(r=>flags.SelectedIndex switch{
                1=>r.StyleMismatch || r.PositionMismatch,2=>r.PositionMismatch,3=>r.StyleMismatch,_=>true}).ToList();
            total.Text=$"{visible.Count} shown of {scope.Count}   ·   {scope.Count(r=>r.PositionMismatch)} position   ·   {scope.Count(r=>r.StyleMismatch)} style";
            if(reference>=0)total.Text+=$"   ·   Reference on {TrackBy(clips[reference].Track).Name} at {SrtTime(clips[reference].At)}";
            reset.IsEnabled=reference>=0;
            list.ItemsSource=visible;
            list.SelectedItem=visible.FirstOrDefault(r=>r.Index==keep)??visible.FirstOrDefault();
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            Details();
        }
        track.SelectionChanged+=(_,_)=>Refresh();
        flags.SelectionChanged+=(_,_)=>Refresh();
        search.TextChanged+=(_,_)=>Refresh();
        list.SelectionChanged+=(_,_)=>Details();
        list.MouseDoubleClick+=(_,e)=>{
            if(e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list,source) is ListViewItem)
                Jump(list.SelectedItem is CaptionAudit {PositionMismatch:true,StyleMismatch:false});
        };
        Refresh();
        if(dialog.ShowDialog()!=true || list.SelectedItem is not CaptionAudit chosen)return;
        Select(chosen.Index);
        Rail.ScrollToVerticalOffset(Array.FindIndex(Rows,t=>t.Id==chosen.Cue.Track)*Row);
        if(position)ShowLayer(this,new());else ShowStyle(this,new());
        if(chosen.Access!="")Status.Text=chosen.Access;
    }

    void CheckCaptionReview(Action<bool,string> check){
        Clip Cue(int n,int t)=>MakeCue(new(n,n,n+1,$"Caption {n}"),t,BaseCaption);
        var normal=Cue(0,1);
        var moved=Cue(1,1) with{Box=normal.Box! with{Y=12},IsLocked=true};
        var styled=Cue(2,1) with{Art=BaseCaption with{Text="Different",Bold=false},StyleOverride=true};
        var other=Cue(0,2) with{Art=BaseCaption with{Text="Other track",FontSize=25}};
        ApplyProject([],[normal,moved,styled,other,BlankScene()],[new(0,"Main"),new(1,"English"),new(2,"Other",Hidden:true)]);
        var rows=AuditCaptions();
        check(rows.Count==4 && rows.Single(r=>r.PositionMismatch).Index==1 && rows.Single(r=>r.StyleMismatch).Index==2 &&
            rows[1].Access.Contains("Hidden"),"caption review compares independent tracks and includes hidden or locked cues");
        check(AuditCaptions(2).Count(r=>r.StyleMismatch)==2 && clips[2]==styled,"caption reference changes only the comparison");
        OpenTool("Captions");
        UpdateLayout();
        var desk=captionDesk!;
        check(desk.Cues.Items.Count==4 && desk.Cues.ActualHeight>0,"caption workspace shows all tracks");
        desk.Search.Text="different";
        check(desk.Cues.Items.Count==1 && desk.Cues.Items[0] is CaptionAudit {StyleMismatch:true},"search finds flagged cue");
        desk.Cues.SelectedIndex=0;
        check(Index==2 && cursor==styled.At && desk.Words.Text=="Different","caption list jumps to selected cue");
        desk.Search.Clear();
        desk.Words.Text="Updated wording";
        check(SaveWorkspaceCue() && clips[2].Art!.Text=="Updated wording" && clips[2].At==styled.At &&
            clips[2].StyleOverride && clips[2].Box==styled.Box,"inline caption edit preserves style, timing and position");
        desk.ApplyAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(clips[0].Art!.Bold==false && clips[0].Art!.Text==normal.Art!.Text && clips[1]==moved && clips[3]==other,
            "caption workspace applies style and skips locked or hidden cues");
        Undo(this,new());
        Undo(this,new());
        check(clips[0]==normal && clips[2]==styled,"undo workspace style and wording");
        desk.Cues.SelectedItem=deskCues.Single(x=>x.Index==1);
        check(!desk.Words.IsEnabled && !desk.ApplyAll.IsEnabled,"locked caption workspace is read only");
        OpenTool("Media");
    }
}

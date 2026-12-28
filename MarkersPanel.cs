using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;
public partial class Editor
{
    // Group same-second chapters into one line and supply an opening section when needed.
    string ChapterText(){
        var entries=AllMarkers().Where(m=>m.Data.Chapter && m.At<Duration)
            .OrderBy(m=>m.At).GroupBy(m=>(int)Math.Floor(m.At+Eps))
            .Select(group=>(Second:group.Key,Title:string.Join(" / ",group.Select(m=>m.Data.Name.ReplaceLineEndings(" ")).Distinct()))).ToList();
        if(entries.Count==0)return "";
        if(entries[0].Second!=0)entries.Insert(0,(0,"Intro"));
        return string.Join(Environment.NewLine,entries.Select(e=>
            (e.Second>=3600?$"{e.Second/3600}:":"")+$"{e.Second/60%60:00}:{e.Second%60:00} {e.Title}"));
    }
    void CopyChapters(Window owner){
        string text=ChapterText();
        if(text==""){
            MessageBox.Show(owner,"Edit a marker and select Chapter to include it in the chapter list.","Copy chapters");
            return;
        }
        try{
            Clipboard.SetText(text);
            Status.Text="Chapters copied";
            if(owner!=this)MessageBox.Show(owner,"Copied to the clipboard.","Copy chapters");
        }catch(System.Runtime.InteropServices.ExternalException){
            MessageBox.Show(owner,"The clipboard is busy. Try copying again.","Copy chapters");
        }
    }
    void EditMark(Mark m,Window? owner=null){
        if(m.ClipIndex>=0 && Locked(clips[m.ClipIndex])){Status.Text="Unlock the clip or track to edit its markers.";return;}
        var dialog=PanelDialog("Edit marker",out var body,456);
        dialog.Owner=owner??this;
        void Label(string text)=>body.Children.Add(new TextBlock{Text=text,Margin=new(3,7,0,3)});
        string color=m.Data.Color;
        Label((m.ClipIndex<0?"Timeline":"Clip")+"   ·   "+Clock(m.At)+"   ·   Name");
        var title=new TextBox{Text=m.Data.Name,MaxLength=120,Padding=new(6)};
        body.Children.Add(title);
        Label("Description");
        var description=new TextBox{Text=m.Data.Description,MaxLength=2000,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,
            Height=78,Padding=new(6),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(description);
        var options=new WrapPanel{Margin=new(0,10,0,12)};
        var chip=new Border{Background=ColorOf(color),CornerRadius=new(4),Width=21,Height=21,VerticalAlignment=VerticalAlignment.Center};
        options.Children.Add(chip);
        AddAction(options,"Color…",()=>{
            if(PickColor(color,false,out var selected)){color=selected;chip.Background=ColorOf(color);}
        });
        CheckBox Flag(string label,bool value){
            var box=new CheckBox{Content=label,IsChecked=value,Foreground=dialog.Foreground,VerticalAlignment=VerticalAlignment.Center,Margin=new(10,0,3,0)};
            options.Children.Add(box);return box;
        }
        var done=Flag("Completed",m.Data.Done);
        var chapter=Flag("Chapter",m.Data.Chapter);
        body.Children.Add(options);
        var row=new WrapPanel();body.Children.Add(row);
        var save=AddAction(row,"Save",()=>dialog.DialogResult=true);
        save.IsDefault=true;save.Style=(Style)FindResource("Primary");
        title.TextChanged+=(_,_)=>save.IsEnabled=!string.IsNullOrWhiteSpace(title.Text);
        AddAction(row,"Cancel",dialog.Close).IsCancel=true;
        dialog.Loaded+=(_,_)=>{title.Focus();title.SelectAll();};
        if(dialog.ShowDialog()==true)WriteMarker(m.ClipIndex,m.Slot,m.Data with{
            Name=title.Text.Trim(),Description=description.Text.Trim(),Color=color,Done=done.IsChecked==true,Chapter=chapter.IsChecked==true});
    }
    void ShowMarkers(){
        var dialog=PanelDialog("Markers",out var body,684);
        body.Children.Add(new TextBlock{Text="Search by name, description or clip. Double-click a marker to jump to it.",
            Margin=new(0,0,0,6),TextWrapping=TextWrapping.Wrap});
        var bar=new DockPanel();body.Children.Add(bar);
        var filter=new ComboBox{ItemsSource=new[]{"All markers","Timeline","Clips","Chapters","To do","Completed"},Width=150,SelectedIndex=0,Margin=new(6,0,0,0)};
        DockPanel.SetDock(filter,Dock.Right);bar.Children.Add(filter);
        var search=new TextBox{Padding=new(7),ToolTip="Search markers"};bar.Children.Add(search);
        var list=new ListBox{Height=Math.Clamp(SystemParameters.WorkArea.Height-360,120,315),Margin=new(0,8,0,6),
            Background=(Brush)FindResource("Base"),Foreground=dialog.Foreground,BorderThickness=new(0)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        body.Children.Add(list);
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(2,3,2,7),MaxHeight=52,TextTrimming=TextTrimming.CharacterEllipsis};
        body.Children.Add(note);
        Mark? CurrentMark()=>(list.SelectedItem as ListBoxItem)?.Tag as Mark;
        var actions=new WrapPanel();body.Children.Add(actions);
        void Go(){
            if(CurrentMark() is {} mark && mark.At<=Duration+Eps){dialog.Close();SeekMarker(mark);}
        }
        var jump=AddAction(actions,"Jump",Go);
        jump.Style=(Style)FindResource("Primary");
        var edit=AddAction(actions,"Edit…",()=>{});
        var done=AddAction(actions,"Complete",()=>{});
        var remove=AddAction(actions,"Delete",()=>{});
        edit.Click+=(_,_)=>{if(CurrentMark() is {} m){EditMark(m,dialog);Refresh();}};
        done.Click+=(_,_)=>{
            if(CurrentMark() is {} m){WriteMarker(m.ClipIndex,m.Slot,m.Data with{Done=!m.Data.Done});Refresh();}
        };
        remove.Click+=(_,_)=>{
            if(CurrentMark() is {} m){WriteMarker(m.ClipIndex,m.Slot,null);Refresh();}
        };
        AddAction(actions,"Copy chapters",()=>CopyChapters(dialog));
        AddAction(actions,"Close",dialog.Close).IsCancel=true;
        void UpdateActions(){
            var mark=CurrentMark();
            jump.IsEnabled=mark!=null && mark.At<=Duration+Eps;
            edit.IsEnabled=done.IsEnabled=remove.IsEnabled=mark!=null && (mark.ClipIndex<0 || !Locked(clips[mark.ClipIndex]));
            done.Content=mark?.Data.Done==true?"Reopen":"Complete";
            note.Text=mark==null?"No matching markers. Press B on the timeline or Shift+B for a clip marker.":
                !jump.IsEnabled?"This marker is beyond the current project end.":
                !edit.IsEnabled?"Unlock this clip or track to edit the marker.":mark.Data.Description;
        }
        void Refresh(){
            int oldIndex=list.SelectedIndex;
            list.Items.Clear();
            foreach(var m in AllMarkers().OrderBy(m=>m.At)){
                string who=m.ClipIndex<0?"Timeline":"Clip · "+clips[m.ClipIndex].Name;
                if(!(m.Data.Name+" "+m.Data.Description+" "+who).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))continue;
                if(filter.SelectedIndex switch{1=>m.ClipIndex>=0,2=>m.ClipIndex<0,3=>!m.Data.Chapter,4=>m.Data.Done,5=>!m.Data.Done,_=>false})continue;
                var row=new DockPanel{Margin=new(5,4,0,4),Width=570};
                row.Children.Add(new Border{Width=10,Height=22,CornerRadius=new(3),Background=ColorOf(m.Data.Color),Margin=new(0,0,10,0)});
                row.Children.Add(new TextBlock{Text=Clock(m.At),VerticalAlignment=VerticalAlignment.Center,Width=105});
                row.Children.Add(new TextBlock{Text=who,Width=155,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
                row.Children.Add(new TextBlock{Text=(m.Data.Done?"✓  ":"")+(m.Data.Chapter?"Chapter · ":"")+m.Data.Name,
                    FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
                var item=new ListBoxItem{Tag=m,Content=row,ToolTip=m.Data.Name+" · "+who};
                item.MouseDoubleClick+=(_,e)=>{e.Handled=true;Go();};
                list.Items.Add(item);
            }
            if(list.Items.Count>0){
                list.SelectedIndex=Math.Clamp(oldIndex,0,list.Items.Count-1);list.ScrollIntoView(list.SelectedItem);
            }
            UpdateActions();
        }
        search.TextChanged+=(_,_)=>Refresh();
        filter.SelectionChanged+=(_,_)=>Refresh();
        list.SelectionChanged+=(_,_)=>UpdateActions();
        dialog.Loaded+=(_,_)=>search.Focus();
        Refresh();dialog.ShowDialog();
    }
}

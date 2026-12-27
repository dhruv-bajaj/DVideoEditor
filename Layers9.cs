using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luma;

public partial class Editor
{
    readonly StackPanel layerRows=new();
    readonly CheckBox positionLock=new(){Content="Lock position",Margin=new(4)};
    readonly Button layerBackground=new(){Content="Set as background"};
    string layerSignature="";
    int draggedLayer=-1;
    bool AtHead(Clip c)=>c.Track>=0 && c.Kind is not ("Audio" or "Background") && c.At<=PreviewTime && c.Until>PreviewTime;
    IEnumerable<int> StackOrder()=>TimelineIndex.Visible(PreviewTime,PreviewTime).Where(i=>AtHead(clips[i]))
        .OrderByDescending(i=>clips[i].ZOrder).ThenByDescending(i=>clips[i].Track);
    bool CanPosition()=>Current is Clip {Track:>=0,PositionLocked:false,Kind:not ("Audio" or "Background")} c &&
        selection.Count==1 && !Locked(c) && !TrackBy(c.Track).Hidden;

    void SetupLayerList(){
        TransformPanel.Children.Add(new TextBlock{Text="Drag to reorder at playhead",Style=(Style)FindResource("Note")});
        TransformPanel.Children.Add(new ScrollViewer{Content=layerRows,MaxHeight=206,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        positionLock.Click+=(_,_)=>TogglePositionLock();
        TransformPanel.Children.Add(positionLock);
        layerBackground.Click+=(_,_)=>SetLayerBackground();
        TransformPanel.Children.Add(layerBackground);
    }
    void UpdateLayerList(){
        bool selected=Current is {Track:>=0,Kind:not ("Audio" or "Background")} && selection.Count==1;
        positionLock.Visibility=selected?Visibility.Visible:Visibility.Collapsed;
        positionLock.IsChecked=Current?.PositionLocked==true;
        positionLock.IsEnabled=selected && !Locked(Current!);
        layerBackground.Visibility=selected && Current!.Kind is "Video" or "Image" or "Shape"?Visibility.Visible:Visibility.Collapsed;
        layerBackground.IsEnabled=CanPosition();
        var list=StackOrder().ToList();
        string key=string.Join(",",selection)+";"+Index+";"+string.Join("|",list.Select(i=>{
            var c=clips[i];
            return $"{i}:{c.Name}:{c.LayerHidden}:{c.PositionLocked}:{c.IsLocked}:{TrackBy(c.Track)}";
        }));
        if(layerSignature==key)return;
        layerSignature=key;
        layerRows.Children.Clear();
        if(list.Count==0)layerRows.Children.Add(new TextBlock{Text="No layers here",Style=(Style)FindResource("Note")});
        foreach(var i in list){
            var c=clips[i];
            var track=TrackBy(c.Track);
            var row=new DockPanel{LastChildFill=true};
            row.SetResourceReference(Panel.BackgroundProperty,selection.Contains(i)?"Selected":"Field");
            var entry=new Border{Child=row,AllowDrop=true,BorderThickness=new(0,2,0,2),BorderBrush=Brushes.Transparent};
            layerRows.Children.Add(entry);
            void Control(string label,string tip,bool enabled,Action action){
                var button=new Button{Content=label,ToolTip=tip,IsEnabled=enabled,Margin=new(1),Padding=new(3,5,3,5),FontSize=11};
                DockPanel.SetDock(button,Dock.Right);
                button.Click+=(_,_)=>action();
                row.Children.Add(button);
            }
            Control(Locked(c)?"Unlock":"Lock",track.Locked?"Unlock the track first":"Lock or unlock clip",!track.Locked,()=>{Pick(i);ToggleLock();});
            bool hidden=c.LayerHidden || track.Hidden;
            Control(hidden?"Show":"Hide",track.Hidden?"Show the track first":"Toggle visibility without muting",!track.Hidden && !Locked(c),()=>ToggleLayerHidden(i));
            var name=new TextBlock{Text=c.Name,FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new(5,4,1,4),
                Opacity=hidden?.55:1,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=track.Name+" · "+c.Name,
                Cursor=Locked(c)||c.PositionLocked?Cursors.Hand:Cursors.SizeNS};
            row.Children.Add(name);
            Point? start=null;
            name.MouseLeftButtonDown+=(_,e)=>{start=e.GetPosition(name);name.CaptureMouse();e.Handled=true;};
            name.MouseLeftButtonUp+=(_,e)=>{
                if(!start.HasValue)return;
                start=null;name.ReleaseMouseCapture();if(!ExtendSelection(i,Keyboard.Modifiers))Pick(i);e.Handled=true;
            };
            name.LostMouseCapture+=(_,_)=>start=null;
            name.MouseMove+=(_,e)=>{
                if(start is not Point down || e.LeftButton!=MouseButtonState.Pressed || (down-e.GetPosition(name)).Length<SystemParameters.MinimumVerticalDragDistance ||
                    Locked(c) || c.PositionLocked || track.Hidden)return;
                name.ReleaseMouseCapture();
                draggedLayer=i;
                try{DragDrop.DoDragDrop(name,new DataObject("Luma.Layer",i),DragDropEffects.Move);}
                finally{draggedLayer=-1;}
            };
            entry.PreviewDragOver+=(_,e)=>{
                if(draggedLayer<0)return;
                e.Handled=true;e.Effects=DragDropEffects.Move;
                entry.BorderBrush=ColorOf("#74EFCF");
                entry.BorderThickness=e.GetPosition(entry).Y<entry.ActualHeight/2?new(0,4,0,0):new(0,0,0,4);
            };
            void Clear(){entry.BorderBrush=Brushes.Transparent;entry.BorderThickness=new(0,2,0,2);}
            entry.DragLeave+=(_,_)=>Clear();
            entry.PreviewDrop+=(_,e)=>{
                if(draggedLayer<0)return;
                Clear();e.Handled=true;
                if(draggedLayer==i)return;
                bool above=e.GetPosition(entry).Y<entry.ActualHeight/2;
                Pick(draggedLayer);
                var others=list.Where(k=>k!=Index).ToList();
                MoveInStack(others,others.IndexOf(i)+(above?0:1));
            };
        }
    }
    void TogglePositionLock(){
        if(CanEdit())EditGroup(c=>c with{PositionLocked=!c.PositionLocked});
    }
    void ToggleLayerHidden(int index){
        if(Locked(clips[index]) || TrackBy(clips[index].Track).Hidden)return;
        Pick(index);
        EditGroup(c=>c with{LayerHidden=!c.LayerHidden});
    }
    List<int> Overlapping(Clip c)=>Enumerable.Range(0,clips.Count).Where(i=>i!=Index && clips[i].Kind is not ("Audio" or "Background") &&
        clips[i].At<c.Until-Eps && c.At<clips[i].Until-Eps).OrderByDescending(i=>clips[i].ZOrder).ThenByDescending(i=>clips[i].Track).ToList();
    void Level(int delta){
        if(!CanPosition()){Status.Text="Select one unlocked visual layer";return;}
        var c=Current!;
        var others=Math.Abs(delta)==1 && AtHead(c)?StackOrder().Where(i=>i!=Index).ToList():Overlapping(c);
        int old=others.TakeWhile(i=>clips[i].ZOrder>c.ZOrder || (clips[i].ZOrder==c.ZOrder && clips[i].Track>c.Track)).Count();
        int dest=delta switch{2=>0,-2=>others.Count,_=>Math.Clamp(old-delta,0,others.Count)};
        if(old==dest){Status.Text="Already at this edge of the layer stack";return;}
        MoveInStack(others,dest);
    }
    void SetLayerBackground(){
        if(!CanPosition() || Current is not {Kind:"Video" or "Image" or "Shape"} c)return;
        var others=Overlapping(c);
        MoveInStack(others,others.Count,c with{Box=new(0,0,projectWidth,projectHeight,Cover:true),
            CircleCrop=false,FrameShape="Rectangle",LayerHidden=false});
    }
    // Reorder the composited images only. All clip timing, track controls and audio stay intact.
    void MoveInStack(List<int> others,int dest,Clip? replacement=null){
        if(!CanPosition())return;
        var c=replacement??Current!;
        var edits=clips.ToList();
        int Rank(int k)=>clips[others[k]].ZOrder;
        long order=others.Count==0?-65536:dest==0?Rank(0)+32768L:
            dest==others.Count?Rank(dest-1)-32768L:((long)Rank(dest-1)+Rank(dest))/2;
        if(order<int.MinValue || order>int.MaxValue || (dest>0 && order>=Rank(dest-1)) || (dest<others.Count && order<=Rank(dest))){
            // Repeated midpoint insertions or duplicate clips may exhaust a gap.
            var stack=others.ToList();
            stack.Insert(dest,Index);
            long rank=Math.Min(int.MaxValue,Math.Max((long)Rank(0),(long)int.MinValue+stack.Count*1024L));
            foreach(int i in stack){
                if(i==Index)order=rank;
                else if(Locked(clips[i]) || clips[i].PositionLocked){Status.Text="Unlock the adjacent layers to reorder";return;}
                else edits[i]=clips[i] with{LayerOrder=(int)rank};
                rank-=1024;
            }
        }
        edits[Index]=c with{LayerOrder=(int)order};
        if(edits.SequenceEqual(clips))return;
        Pause();Remember();
        for(int i=0;i<edits.Count;i++)if(clips[i]!=edits[i])clips[i]=edits[i];
        TrackChanged();Status.Text=replacement==null?"Layer order updated":"Background fills the canvas";
    }

    bool CheckLayers9(Clip video,Clip image){
        var shape=new Clip("",2,false,0,2){Kind="Shape",DisplayName="Backdrop",Track=2,Art=new ArtSpec(Shape:"Rectangle",Color:"#326194"),Box=new(60,40,260,130)};
        ApplyProject([video,image],[video with{End=2},image with{Track=1,End=2},shape],[new(0,"Video"),new(1,"Photo"),new(2,"Shape")]);
        Pick(2);Level(-1);
        if(!StackOrder().SequenceEqual(new[]{1,2,0}))return false;
        SetLayerBackground();
        if(!StackOrder().SequenceEqual(new[]{1,0,2}) || Current?.Box?.W!=projectWidth)return false;
        Pick(0);Level(2);
        if(!StackOrder().SequenceEqual(new[]{0,1,2}) || Current?.Track!=0 || Current.Until!=2)return false;
        TogglePositionLock();Level(-2);
        if(StackOrder().First()!=0)return false;
        TogglePositionLock();ToggleLayerHidden(0);
        if(VisibleIndices().First()!=1)return false;
        ToggleLayerHidden(0);
        MoveInStack([1,2],1);
        if(StackOrder().First()!=1)return false;
        Undo(this,new RoutedEventArgs());Pick(0);
        return VisibleIndices().First()==0;
    }
}

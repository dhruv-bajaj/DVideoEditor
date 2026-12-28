using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace Luma;
public partial class Editor
{
    void CheckGroups11(Action<bool,string> check){
        var left=new Clip("",4,false,0,1){Kind="Text",Art=new("First",Bold:true),Box=new(10,30,500,200),Track=1,
            Enter="Fade",Animation=new("Fade",Unit:"Word")};
        var right=left with{Id=Guid.NewGuid().ToString("N"),Art=new("Second"),Track=2,At=.25,Box=new(100,120,500,150),
            Enter="None",Animation=null};
        ApplyProject([],[left,right],[new(0,"Main"),new(1,"Title"),new(2,"Subtitle")]);
        Select(0,.5);selection.Add(1);SetAssociation(false,false);
        selection.Clear();SelectMembership(0,ModifierKeys.None);
        check(selection.SetEquals([0,1]) && clips[0].GroupId!=null && clips[0].GroupId==clips[1].GroupId,"group selection");
        SelectMembership(0,ModifierKeys.Alt);
        check(selection.SetEquals([0]),"isolate a group member");
        MoveVisualGroup(clips[0],left.Box! with{X=40,Y=45});
        check(clips[1].Box is {X:130,Y:135} && clips[0].Box is {X:40,Y:45},"group canvas movement");
        Undo(this,new());
        check(clips[0].Box==left.Box && clips[1].Box==right.Box,"single undo restores grouped layers");
        SelectMembership(1,ModifierKeys.None);
        SetAssociation(true,false);
        var saved=System.Text.Json.JsonSerializer.Serialize(clips.ToArray());
        var restored=System.Text.Json.JsonSerializer.Deserialize<Clip[]>(saved)!;
        check(restored[0].GroupId==clips[0].GroupId && restored[1].LinkId==clips[1].LinkId,
            "group and link metadata survives project serialization");
        var clone=IndependentCopies(clips);
        check(clone[0].LinkId!=null && clone[0].LinkId==clone[1].LinkId && clone[0].LinkId!=clips[0].LinkId &&
            clone[0].GroupId!=null && clone[0].GroupId!=clips[0].GroupId,"independent group and link when copying");
        SetAssociation(false,true);
        Select(0);
        var conflict=clips.Select((c,i)=>c with{At=c.At+i+1}).ToList();
        check(!SyncMoves(conflict) && clips[0].At==0 && clips[1].At==.25,"reject conflicting linked displacements");
        check(Replace(clips[0] with{At=1}) && clips[1].At==1.25 && clips[1].GroupId==null,"linked time offset survives ungroup");
        SetAssociation(true,true);
        check(clips.All(c=>c.LinkId==null),"unlink from one member");
        CopyAttributes();
        Select(1);
        PasteAttributesFrom(copiedAttributes!,Attributes.Typography|Attributes.Motion);
        check(clips[1].Art is {Text:"Second",Bold:true} && clips[1].Animation==left.Animation &&
            clips[1].Box==right.Box && clips[1].At==1.25,"paste selected attributes keeps words, position and time");
        Undo(this,new());
        check(clips[1].Art==right.Art,"undo pasted attributes");
        DuplicateTrack(TrackBy(2));
        check(tracks.Count==4 && clips.Count==3 && clips[2].Id!=clips[1].Id &&
            clips[2].Track==3 && clips[2].Art==right.Art && clips[2].At==clips[1].At,"duplicate track independently");
        Undo(this,new());
        check(tracks.Count==3 && clips.Count==2,"undo duplicate track");
    }
}

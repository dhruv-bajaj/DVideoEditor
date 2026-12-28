using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Luma;
public partial class Editor
{
    // Presets work in canvas coordinates even when the clip used to be an inset.
    static Clip PresetFrame(Clip clip,int width,int height,string preset,string color,PortraitResult? smart=null){
        var source=clip with{Box=new(0,0,width,height,Opacity:clip.Box?.Opacity??1)};
        double ratio=smart==null?0:9d/16;
        double zoom=preset=="Fill screen" || smart!=null?
            FillZoom(source,Aperture(width,height,ratio))*(smart?.Zoom??1):1;
        string backdrop=preset switch{"Fit with blur"=>"Blur","Fit with solid color"=>"Color",_=>"None"};
        return Reposition(source,width,height,ratio,zoom,0,0,backdrop,color,20,smart?.Path);
    }

    PortraitResult? SmartPreset(Clip clip){
        var dialog=PanelDialog("Smart crop",out var body,440);
        body.Children.Add(new TextBlock{Text="Finding a 9:16 crop from motion and detail…",Margin=new(5)});
        body.Children.Add(new ProgressBar{IsIndeterminate=true,Height=5,Margin=new(5,10,5,14)});
        AddAction(body,"Cancel",dialog.Close).IsCancel=true;
        using var cancel=new CancellationTokenSource();
        PortraitResult? result=null;
        dialog.Closed+=(_,_)=>cancel.Cancel();
        dialog.Loaded+=async (_,_)=>{
            try{
                var analysis=await AnalyzePortrait(clip,cancel.Token);
                if(cancel.IsCancellationRequested)return;
                result=analysis;
                dialog.DialogResult=true;
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!cancel.IsCancellationRequested){
                    Status.Text="Smart crop failed. "+ex.Message.Split('\n')[0];
                    dialog.Close();
                }
            }
        };
        return dialog.ShowDialog()==true?result:null;
    }

    int presetRequest;
    async void ApplyFramePreset(string preset){
        int request=++presetRequest;
        if(preset=="Custom framing"){CropDialog();return;}
        var targets=FrameTargets(1);
        if(targets.Count==0){Status.Text="Select a visible, unlocked photo or video.";return;}
        var initial=targets.Select(i=>clips[i]).ToArray();
        var first=targets.Contains(Index)?clips[Index]:initial[0];
        int width=projectWidth,height=projectHeight;
        Pause();
        string color=first.Frame?.Color??"#202938";
        Clip? image=null;
        PortraitResult? smart=null;
        switch(preset){
            case "Fill screen":
            case "Fit with blur":
                break;
            case "Fit with solid color":
                if(!PickColor(color,false,out color))return;
                break;
            case "Fit with image":
                image=await PickBackdropMedia(false);
                if(image==null)return;
                break;
            case "Smart crop":
                if(selection.Count!=1 || !CanAnalyze(first)){
                    Status.Text="Smart crop needs one video up to five minutes long.";return;
                }
                smart=SmartPreset(first);
                if(smart==null)return;
                break;
            default:return;
        }
        // Probing an image yields to the editor. Never overwrite a later edit or a new selection.
        if(request!=presetRequest || !IsLoaded)return;
        if(width!=projectWidth || height!=projectHeight || !targets.SequenceEqual(FrameTargets(1)) ||
           targets.Where((index,i)=>!ReferenceEquals(clips[index],initial[i])).Any()){
            Status.Text="Selection or layout changed. Choose the framing preset again.";return;
        }
        if(!CommitFrames(targets,c=>PresetFrame(c,width,height,preset,color,smart),image,out var error))
            Status.Text=error;
    }

    void CheckFramePresets(Action<bool,string> check){
        var original=clips.ToArray();
        var src=original[1] with{Box=new(10,20,300,300,Opacity:.7),CircleCrop=true};
        var fit=PresetFrame(src,1080,1920,"Fit with solid color","#223344");
        check(fit.Box is {X:0,Y:0,W:1080,H:1920,Opacity:.7,CropW:1,CropH:1} && !fit.CircleCrop &&
            fit.Frame is {Backdrop:"Color",Color:"#223344",W:1,H:>.31 and <.32},"fit wide shot on portrait canvas");
        var fill=PresetFrame(src,1080,1920,"Fill screen","#202938");
        check(fill.Frame is {Backdrop:"None",W:1,H:1} && fill.Box is {CropW:>.31 and <.32},"fill crops the sides");
        var smart=PresetFrame(src,1920,1080,"Smart crop","#202938",new(new(.5,"40008000"),1,16d/9,[]));
        check(smart.Portrait!=null && smart.Frame is {W:>.31 and <.32} && smart.Box!.CropX<.1,"smart portrait inside unchanged canvas");
        Select(1,.25);
        ApplyFramePreset("Fit with blur");
        check(clips[1].Frame?.Backdrop=="Blur" && clips[0]==original[0] && clips[2]==original[2] &&
            clips[1].Start==src.Start && clips[1].End==src.End && clips[1].At==src.At,"one-click blur affects only selected segment");
        Undo(this,new());
        check(clips.SequenceEqual(original),"undo single preset");
        selection.Add(2);
        ApplyFramePreset("Fill screen");
        check(clips[0]==original[0] && clips.Skip(1).All(c=>c.Frame?.Backdrop=="None"),"fill selected segments");
        Undo(this,new());
        check(clips.SequenceEqual(original),"undo simultaneous framing in one step");
        Select(1,.25);
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;

public partial class Editor
{
    CancellationTokenSource? exporting;

    async void Export(object sender,RoutedEventArgs e)
    {
        if(exporting!=null)return;
        if(clips.Count==0){Status.Text="Add a clip before exporting.";return;}
        var offline=clips.FirstOrDefault(c=>c.SourceFile && (c.Missing || !File.Exists(c.FilePath)));
        if(offline!=null){
            MessageBox.Show(this,$"Select {offline.Name} in the media library and choose Relink before exporting.","Missing media");
            return;
        }

        var dialog=PanelDialog("Export video",out var body,440);
        ComboBox Choice(string title,string[] items,int selected=0){
            body.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(2,8,0,5)});
            var box=new ComboBox{ItemsSource=items,SelectedIndex=selected,Padding=new Thickness(9,7,9,7),
                Foreground=Brushes.Black,Margin=new Thickness(2,0,2,6)};
            AutomationProperties.SetName(box,title);
            body.Children.Add(box);
            return box;
        }
        var format=Choice("Format",["MP4     H.264 + AAC","MOV    H.264 + AAC","WebM   VP9 + Opus"]);
        int smallWidth=projectWidth*2/3,smallHeight=projectHeight*2/3;
        var size=Choice("Resolution",[$"Project    {projectWidth} × {projectHeight}",$"Smaller    {smallWidth} × {smallHeight}"]);
        var quality=Choice("Quality",["Low","Medium","High"],1);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#B0C9D5"),Margin=new Thickness(3,4,3,14)};
        body.Children.Add(hint);
        void Describe(){
            string detail=quality.SelectedIndex switch{
                0=>"Smaller files with more compression.",
                2=>"More detail with larger files.",
                _=>"Balanced detail and file size."
            };
            hint.Text=$"{detail} 30 fps, stereo audio."+(format.SelectedIndex==2?" WebM can take longer to encode.":"");
        }
        Describe();
        quality.SelectionChanged+=(_,_)=>Describe();
        format.SelectionChanged+=(_,_)=>Describe();
        var saveButton=AddAction(body,"Choose destination…",()=>dialog.DialogResult=true);
        saveButton.Style=(Style)FindResource("Primary");
        saveButton.IsDefault=true;
        AddAction(body,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;

        string ext=format.SelectedIndex switch{1=>".mov",2=>".webm",_=>".mp4"};
        string label=ext[1..].ToUpperInvariant();
        string stem=string.Concat(projectName.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim().TrimEnd('.');
        var save=new SaveFileDialog{FileName=(stem.Length>0?stem:"Video")+ext,Filter=$"{label} video|*{ext}",
            DefaultExt=ext,AddExtension=true,OverwritePrompt=true};
        save.FileOk+=(_,args)=>{
            if(!save.FileName.EndsWith(ext,StringComparison.OrdinalIgnoreCase) ||
                assets.Any(c=>string.Equals(c.FilePath,save.FileName,StringComparison.OrdinalIgnoreCase))){
                args.Cancel=true;
                MessageBox.Show($"Choose a new {ext} filename, separate from your source media.","Export video");
            }
        };
        if(save.ShowDialog(this)!=true)return;
        string preset=(string)quality.SelectedItem;
        int width=size.SelectedIndex==0?projectWidth:smallWidth;
        int height=size.SelectedIndex==0?projectHeight:smallHeight;
        await Run(async ()=>{
            var snapshot=clips.Select(c=>{
                var track=tracks.First(t=>t.Id==c.Track);
                return c with {Hidden=track.Hidden,TrackMuted=TrackSilent(c.Track)};
            }).ToArray();
            using var cancel=new CancellationTokenSource();
            var progress=PanelDialog("Exporting video",out var panel);
            panel.Children.Add(new TextBlock{Text=$"{label}   •   {width} × {height}   •   {preset}"});
            panel.Children.Add(new ProgressBar{Height=6,IsIndeterminate=true,Margin=new Thickness(2,16,2,15)});
            var stop=AddAction(panel,"Cancel export  (Esc)",cancel.Cancel);
            progress.PreviewKeyDown+=(_,key)=>{if(key.Key==Key.Escape)cancel.Cancel();};
            progress.Closing+=(_,close)=>{
                if(exporting!=null){close.Cancel=true;cancel.Cancel();}
            };
            using var registration=cancel.Token.Register(()=>Dispatcher.InvokeAsync(()=>{
                stop.IsEnabled=false;
                stop.Content="Canceling…";
            }));
            exporting=cancel;
            try{
                progress.Show();
                Status.Text=$"Exporting {label} at {width} × {height} • {preset}";
                await Engine.Render(snapshot,save.FileName,width,height,background,preset,cancel.Token,projectWidth,projectHeight);
                Status.Text="Exported "+save.FileName;
            }catch(OperationCanceledException) when(cancel.IsCancellationRequested){
                Status.Text="Export canceled.";
            }finally{
                exporting=null;
                progress.Close();
            }
        });
    }
}

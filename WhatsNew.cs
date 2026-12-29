using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Luma;

public partial class Editor
{
    static string NewsPath=>Path.Combine(DataDir,"whats-new.json");

    // Keep release highlights local so they also work offline and in portable builds.
    static (string Title,string Text)[] Highlights(Version version)=>version.ToString() switch{
        "11.1"=>[
            ("Edit with lighter media","Right-click a video in Media or on the timeline to create a proxy. Exports still use your originals. Imported clips now stay in compact cards."),
            ("Choose preview quality","Use Auto, Full, Half or Quarter above the canvas. Pause to inspect a full-quality frame. Watch the frame rate in the status bar."),
            ("Reuse rendered sections","Open Performance to choose a decoder, render selected clips or change storage limits. Green sections on the ruler are ready for playback.")
        ],
        "11.0"=>[
            ("Mark moments as you watch","Press B for a timeline marker or Shift+B for a marker that follows a clip. Use Markers to find notes, complete tasks and copy chapters."),
            ("Edit several clips together","Group with Ctrl+G or link timing with Ctrl+J. Right-click to copy attributes, freeze a frame or reverse a shot. Use the track menu to duplicate a track."),
            ("Reuse a look","In Clip, save framing presets and add corners, borders or shadows. Find social guides in Layers and export a PNG or JPEG from File.")
        ],
        "10.8"=>[
            ("Frame a shot in one click","Select a photo or video and open Clip on the right. Fill screen crops to the frame. Fit with blur keeps the full shot visible over a blurred background."),
            ("Change just one section","Press S at both ends of a section. Select the middle segment and choose a preset. Ctrl+click to apply the same framing to several shots."),
            ("Choose a background or crop","Pick a solid color or image, open Custom framing for precise control, or try Smart crop on one video clip up to five minutes long.")
        ],
        "10.7"=>[
            ("Resize your project","Click the ratio above the preview to change canvas size. Keep layer placement, fit or fill the new canvas. Resize in place with undo or save a copy."),
            ("Frame just one segment","Split at both ends, select the middle clip and open Crop. Choose 9:16, Fit or Fill and drag to position. Add a color, blur, photo or video behind it."),
            ("Refresh your workspace","Try the revised light theme, clearer dropdown arrows and new toolbar icons. Dark remains the default.")
        ],
        "10.6"=>[
            ("Choose an encoder","Export MP4 or MOV with Auto, NVIDIA, AMD, Intel or CPU. Auto checks available hardware and favors CPU for short segments. WebM uses CPU."),
            ("Preview a short export","Try a five-second sample at the playhead, export the span of selected clips or enter start and end times. Choose 24, 25, 30, 50 or 60 fps."),
            ("Queue exports","Keep editing while snapshots render. Open Export → Queue & history to follow progress, cancel or retry. Pause takes effect after the current batch.")
        ],
        "10.5"=>[
            ("Find your tools","Open Media, Text, Elements, Audio, Captions or Effects on the left. Click again to collapse the panel. Use the sun or moon beside Export to switch themes."),
            ("Edit in place","Double-click text on the canvas or format it with the floating toolbar. Search Captions, jump to a cue and edit its wording alongside the preview."),
            ("Control individual tracks","Use track headers to hide, mute, solo and lock. Change track height from the top left of the timeline.")
        ],
        "10.4"=>[
            ("Frame a vertical video","Select a clip up to five minutes long and choose Smart 9:16. Scrub through the suggested crop and adjust zoom before applying."),
            ("Import and review captions","Right-click a video to import a subtitle track. Open Review cues to spot differences in style and position."),
            ("Edit a whole track","Right-click a clip and choose Select all on track. Align the selected text together or apply one animation to all titles or captions.")
        ],
        "10.3"=>[
            ("Update from the editor","Open Check for updates to manage automatic checks and downloads. Installed copies can update and restart without a trip to the browser."),
            ("Hear split audio continuously","Playback now keeps the same audio stream running across adjacent cuts that share a continuous source. You can listen through a split without a brief pause."),
            ("Revisit these notes","Choose ? → What’s New to see this window again. Press F1 for the keyboard shortcuts.")
        ],
        _=>[("New version installed","For the full list of changes, see the release notes packaged with DVideoEditor.")]
    };

    static bool NewsDue(string path,Version release){
        if(!File.Exists(path))return true;
        try{
            var value=JsonSerializer.Deserialize<string>(File.ReadAllText(path));
            return !Version.TryParse(value,out var seen) || seen<release;
        }catch(JsonException){return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }

    void ShowNewsOnStartup(){
        if(testing)return;
        // Startup can be opening a project or recovering an interrupted session.
        // Wait for that operation, but never interrupt a later edit or playback.
        void Ready(object sender,DependencyPropertyChangedEventArgs args){
            if(!Workspace.IsEnabled)return;
            Workspace.IsEnabledChanged-=Ready;
            ShowNewsOnStartup();
        }
        _=Dispatcher.InvokeAsync(()=>{
            if(!IsLoaded || !IsVisible)return;
            if(!Workspace.IsEnabled){Workspace.IsEnabledChanged+=Ready;return;}
            if(IsActive && !playing && !dirty && exporting==null && importing==null &&
               NewsDue(NewsPath,InstalledRelease))ShowWhatsNew();
        },DispatcherPriority.ApplicationIdle);
    }

    void OpenHelpMenu(object sender,RoutedEventArgs e){
        var button=(Button)sender;
        button.ContextMenu.PlacementTarget=button;
        button.ContextMenu.IsOpen=true;
    }
    void WhatsNewClick(object sender,RoutedEventArgs e)=>ShowWhatsNew();

    void ShowWhatsNew(){
        var version=InstalledRelease;
        var dialog=PanelDialog("What’s New in DVideoEditor",out var body,530);
        var list=new StackPanel();
        body.Children.Add(new ScrollViewer{
            Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxHeight=Math.Max(140,SystemParameters.WorkArea.Height-210)
        });
        foreach(var item in Highlights(version)){
            list.Children.Add(new Border{
                Background=(System.Windows.Media.Brush)FindResource("Field"),CornerRadius=new(9),Padding=new(15,12,15,13),Margin=new(0,0,4,8),
                Child=new StackPanel{Children={
                    new TextBlock{Text=item.Title,FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=(System.Windows.Media.Brush)FindResource("Accent")},
                    new TextBlock{Text=item.Text,TextWrapping=TextWrapping.Wrap,Foreground=(System.Windows.Media.Brush)FindResource("Ink"),LineHeight=20,Margin=new(0,4,0,0)}
                }}
            });
        }
        var actions=new DockPanel{Margin=new(0,6,0,0)};
        body.Children.Add(actions);
        var close=AddAction(actions,"Continue",dialog.Close);
        close.Style=(Style)FindResource("Primary");
        close.IsDefault=close.IsCancel=true;
        DockPanel.SetDock(close,Dock.Right);
        actions.Children.Add(new TextBlock{Text="Installed version   R"+version,Style=(Style)FindResource("Note"),VerticalAlignment=VerticalAlignment.Center});
        dialog.ContentRendered+=(_,_)=>{
            if(testing || !NewsDue(NewsPath,version))return;
            try{AtomicWrite(NewsPath,version.ToString());}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                Status.Text="Couldn’t save the What’s New preference. These notes may appear again.";
            }
        };
        dialog.ShowDialog();
    }

    static bool CheckNews103(string folder){
        var file=Path.Combine(folder,"news-test.json");
        var version=new Version(10,3);
        File.WriteAllText(file,"invalid");
        if(!NewsDue(file,version))return false;
        AtomicWrite(file,version.ToString());
        return !NewsDue(file,version) && !NewsDue(file,new(10,2)) && NewsDue(file,new(10,4))
            && Highlights(version).Length==3;
    }
}

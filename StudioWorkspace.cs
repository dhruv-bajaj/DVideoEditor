using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;
public partial class Editor
{
    bool LightTheme;
    static string ThemeFile=>Path.Combine(DataDir,"appearance.txt");

    void SetPalette(bool light){
        LightTheme=light;
        var colors=Application.Current.Resources;
        void Set(string key,string dark,string pale){
            var brush=ColorOf(light?pale:dark);
            brush.Freeze();
            colors[key]=brush;
        }
        Set("Base","#0D111B","#EFF1F8");
        Set("Surface","#151B27","#FFFFFF");
        Set("Field","#101620","#FFFFFF");
        Set("Ink","#EFF3FA","#191D34");
        Set("Muted","#B0BDCD","#535D77");
        Set("Card","#252E3E","#EEF0FA");
        Set("Line","#354154","#CAD0E0");
        Set("Selected","#1A493F","#E4E5FF");
        Set("Accent","#68EDBD","#4942CE");
        Set("OnAccent","#092D26","#FFFFFF");
        Set("Hover","#32445A","#E9EBFD");
        Set("ScrollThumb","#66778F","#9DA7C2");
        Set("Warning","#FFCB92","#9D450B");
    }
    void LoadPalette(){
        bool light=false;
        try{light=!testing && File.Exists(ThemeFile) && File.ReadAllText(ThemeFile).Trim()=="Light";}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        SetPalette(light);
    }
    void ToggleTheme(object sender,RoutedEventArgs e){
        SetPalette(!LightTheme);
        DescribeTheme();
        DrawLane();
        if(testing)return;
        try{
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(ThemeFile,LightTheme?"Light":"Dark");
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            Status.Text="Theme changed for this session. Could not save the preference.";
        }
    }
    void DescribeTheme(){
        ThemeButton.Content=new StudioIcon{Symbol=LightTheme?"Moon":"Sun"};
        string text=LightTheme?"Switch to dark theme":"Switch to light theme";
        ThemeButton.ToolTip=text;
        AutomationProperties.SetName(ThemeButton,text);
    }

    string activeTool="Media";
    string? inspectedKind;
    void SetupStudio(){
        DescribeTheme();
        EditView.SetResourceReference(BackgroundProperty,"Selected");
        foreach(string name in new[]{"Media","Text","Elements","Audio","Captions","Effects"}){
            var label=new StackPanel();
            label.Children.Add(new StudioIcon{Symbol=name,Width=21,Height=21,HorizontalAlignment=HorizontalAlignment.Center});
            label.Children.Add(new TextBlock{Text=name,FontSize=11.5,Margin=new(0,5,0,0),TextAlignment=TextAlignment.Center});
            var button=new Button{Style=(Style)FindResource("Quiet"),Tag=name,Content=label,Margin=new(2),Padding=new(1,8,1,8),ToolTip=name+" · click again to collapse"};
            AutomationProperties.SetName(button,name);
            button.Click+=(_,_)=>{
                if(activeTool==name && MediaPanel.IsVisible)ToggleMediaPane(this,new());
                else OpenTool(name);
            };
            ToolRail.Children.Add(button);
        }
        if(ToolRail.Parent is ScrollViewer rail)rail.SizeChanged+=(_,e)=>{
            double padding=e.NewSize.Height<400?4:8;
            foreach(Button button in ToolRail.Children)button.Padding=new(1,padding,1,padding);
        };
        HighlightTools();
        // Preserve room for transport controls when restoring a narrow window.
        SizeChanged+=(_,_)=>FitStudioPanels();
        Loaded+=(_,_)=>FitStudioPanels();
    }
    void FitStudioPanels(){
        if(ActualWidth<=0)return;
        double room=Math.Max(380,ActualWidth-455);
        if(MediaPanel.Visibility==Visibility.Visible)
            MediaColumn.MaxWidth=Math.Max(MediaColumn.MinWidth,Math.Min(420,room-InspectorColumn.Width.Value));
        if(InspectorPanel.Visibility==Visibility.Visible)
            InspectorColumn.MaxWidth=Math.Max(InspectorColumn.MinWidth,Math.Min(310,room-Math.Min(MediaColumn.Width.Value,MediaColumn.MaxWidth)));
    }
    void HighlightTools(){
        foreach(Button button in ToolRail.Children){
            bool active=MediaPanel.Visibility==Visibility.Visible && (string)button.Tag==activeTool;
            if(active)button.SetResourceReference(BackgroundProperty,"Selected");
            else button.Background=Brushes.Transparent;
            button.SetResourceReference(ForegroundProperty,active?"Accent":"Ink");
        }
    }
    void OpenTool(string name){
        activeTool=name;
        if(MediaPanel.Visibility!=Visibility.Visible)ToggleMediaPane(this,new());
        HighlightTools();
        MediaBody.Visibility=name=="Media"?Visibility.Visible:Visibility.Collapsed;
        ToolHost.Visibility=name=="Media"?Visibility.Collapsed:Visibility.Visible;
        ToolHost.Content=null;
        if(name=="Media")return;
        if(name=="Captions"){
            ToolHost.Content=BuildCaptionWorkspace();
            RefreshCaptionWorkspace();
            return;
        }
        var body=new StackPanel();
        ToolHost.Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(new TextBlock{Text=name,Style=(Style)FindResource("Section")});
        Button ActionButton(string label,RoutedEventHandler handler){
            var b=new Button{Content=label,Padding=new(2,9,2,9)};
            b.Click+=handler;body.Children.Add(b);return b;
        }
        void Note(string text)=>body.Children.Add(new TextBlock{Text=text,Style=(Style)FindResource("Note")});
        void Require(string description,Func<Clip,bool> eligible,Action action){
            if(selection.Count==1 && Current is Clip c && eligible(c) && CanEdit())action();
            else Status.Text="Select an unlocked "+description+" first.";
        }
        switch(name){
            case "Text":
                foreach(var (title,scale,bold) in new[]{("Heading",.085,true),("Subheading",.058,true),("Body text",.039,false)}){
                    var b=ActionButton(title,(_,_)=>{
                        double size=Math.Round(Math.Min(projectWidth,projectHeight)*scale),height=size*3;
                        InsertGraphic("Text",new ArtSpec(title,FontSize:size,Bold:bold),
                            new TransformSpec(projectWidth*.1,(projectHeight-height)/2,projectWidth*.8,height));
                    });
                    b.FontSize=bold?(title=="Heading"?23:17):14;b.FontWeight=bold?FontWeights.Bold:FontWeights.Normal;
                }
                Note("Double-click text on the canvas to edit it. Select a title or caption to change its look.");
                ActionButton("Styles and effects…",(_,_)=>Require("title or caption",c=>c.Kind is "Text" or "Caption",StyleGallery));
                ActionButton("Browse fonts…",(_,_)=>Require("title or caption",c=>c.Kind is "Text" or "Caption",BrowseFonts));
                break;
            case "Elements":
                ActionButton("Shapes…",ShapeClick);
                ActionButton("Stickers and GIFs…",StickersClick);
                ActionButton("Templates…",Templates);
                ActionButton("Background color…",BackgroundClick);
                break;
            case "Audio":
                ActionButton("Record voiceover…",Voiceover);
                ActionButton("Import audio…",(_,e)=>{OpenTool("Media");FilterBox.SelectedIndex=3;Import(this,e);});
                ActionButton("Audio library",(_,_)=>{OpenTool("Media");FilterBox.SelectedIndex=3;});
                Note("Select a clip with sound to adjust the mix.");
                ActionButton("Volume and fades…",(_,_)=>Require("clip with sound",HasSound,AudioSettings));
                ActionButton("Detach audio",(_,_)=>Require("video with sound",c=>c.Kind=="Video" && c.Audio,DetachAudio));
                break;
            case "Effects":
                Note("Select a video or photo in the timeline.");
                ActionButton("Effects and filters…",(_,_)=>Require("video or photo",c=>c.Kind is "Video" or "Image",EffectsDialog));
                ActionButton("Transition…",(_,_)=>TransitionForSelection());
                ActionButton("Animation…",(_,e)=>{if(MotionButton.IsEnabled && MotionButton.Visibility==Visibility.Visible)MotionClick(this,e);else Status.Text="Select a visual clip to animate.";});
                ActionButton("Smart 9:16…",PortraitClick);
                break;
        }
    }
    void FramePresetClick(object sender,RoutedEventArgs e){
        if(e.Source is Button {Content:string preset})ApplyFramePreset(preset);
    }
    void StudioInspector(Clip? c){
        RefreshCaptionWorkspace();
        static Visibility Show(bool b)=>b?Visibility.Visible:Visibility.Collapsed;
        ProjectControls.Visibility=Show(c==null || c.Kind=="Background");
        ClipControls.Visibility=Show(c!=null);
        SourceControls.Visibility=Rate.Visibility=Show(c?.Kind is "Video" or "Audio");
        ClipSound.Visibility=MixButton.Visibility=Show(c!=null && HasSound(c));
        bool visual=c?.Kind is "Video" or "Image";
        VisualActions.Visibility=Show(visual);
        if(visual){
            int eligible=0;
            foreach(int i in selection)
                if((uint)i<clips.Count && CanFrame(clips[i]))eligible++;
            FramingButtons.IsEnabled=eligible>0;
            FramingCount.Text=eligible==0?"Unavailable":selection.Count>1?$"{eligible} of {selection.Count}":"";
            AutoPortrait.IsEnabled=selection.Count==1 && CanAnalyze(c!);
            CustomFraming.IsEnabled=CanFrame(c!);
        }
        StyleTab.Visibility=Show(c?.Art!=null);
        ClipTab.Content=c==null || c.Kind=="Background"?"Project":"Clip";
        string kind=c?.Kind??"Project";
        if(inspectedKind==kind)return;
        inspectedKind=kind;
        if(c?.Art!=null)InspectorPage(TitlePanel,StyleTab,false);
        else if(TransformPanel.Visibility!=Visibility.Visible || c==null || c.Kind=="Audio")InspectorPage(TimingPanel,ClipTab,false);
    }
}

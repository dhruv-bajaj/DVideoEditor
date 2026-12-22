using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace Luma;
public partial class Editor
{
    sealed record TypeLook(string Name,ArtSpec Style);
    static List<TypeLook> BuiltInLooks(){
        var styles=new List<TypeLook>();
        void Add(string name,string color,TextEffects fx,string font="Segoe UI",bool italic=false,string bg="#00000000")=>
            styles.Add(new(name,new ArtSpec(FontFamily:font,Bold:true,Italic:italic,Color:"#"+color,Effects:fx,Background:bg)));
        Add("Opening credits","FFF5DE",new(Tracking:6),"Georgia");
        Add("Dialogue","FFFFFF",new(Padding:8,Corners:18),bg:"#C3101924");
        Add("Broadcast","142735",new(Corners:12),"Arial",bg:"#FFF3CB");
        Add("Classic","FFE7A6",new(Distance:5),"Georgia",true);
        Add("Handwritten","F5F9FA",new(),"Segoe Print");
        Add("Noir","FFFFFF",new(Tracking:14,Distance:8,Blur:7),"Impact");
        Add("Block party","FFCD70",new(Width:5,Depth:10),"Impact");
        Add("Fire engine","FF5E48",new(Outline:"#FFEED7",Width:3,Depth:7,Shadow:"#852C37"),"Arial Black",true);
        Add("Hollow","FFFFFF",new(Hollow:true,Outline:"#9CEFD5",Width:3),"Arial Black");
        Add("Ice skate","C7F9FF",new(Outline:"#148ABC",Width:5,Distance:6),"Impact",true);
        Add("Varsity","255FA3",new(Outline:"#FAFEF5",Width:4,Curve:32),"Arial Black");
        Add("Orbit","FFD680",new(Tracking:7,Curve:48,Depth:4,Shadow:"#D76432"),"Georgia");
        Add("Gold leaf","FFF8D3",new("#E0A234",Depth:4,Shadow:"#9A531D"),"Georgia");
        Add("Silver","FFFFFF",new("#7A9DB3",Depth:6,Shadow:"#43526E"),"Arial Black");
        Add("Sorbet","FF97AC",new("#FFE17B",Angle:0),"Georgia",true);
        Add("Lagoon","76FFD4",new("#539BFF",Angle:20,Width:2),"Arial Black");
        Add("Sunflare","FFF388",new("#FD6845",Angle:135,Distance:8),"Impact");
        Add("Amethyst","C482FF",new("#FF86BF",Angle:0,Distance:5,Blur:5));
        Add("Neon rose","FFF2F7",new(Glow:"#FE267C",Radius:26,Outline:"#FF5AA7",Width:2));
        Add("Electric","C9F8FF",new(Glow:"#008EFF",Radius:35),"Arial Black",true);
        Add("Laser","C2FF75",new(Glow:"#89F314",Radius:18,Tracking:5),"Consolas");
        Add("After dark","FFFABB",new(Glow:"#FF5900",Radius:28),"Segoe Print");
        Add("Starlight","FFFFFF",new(Glow:"#C999FF",Radius:24,Reflection:.25),"Georgia");
        Add("Night train","FFFFFF",new(Glow:"#52E7FA",Radius:14,Outline:"#36E7FA",Width:2,Hollow:true),"Impact");
        Add("Coral club","FAEAC9",new(Depth:9,Shadow:"#EF6551",Curve:-21),"Georgia",true);
        Add("New wave","EF709D",new(Depth:8,Shadow:"#36CBD9"),"Arial Black");
        Add("Marquee","FFF4D6",new(Depth:12,Shadow:"#DA5831",Outline:"#A83021",Width:3),"Impact");
        Add("Midnight","C39AFD",new(Distance:12,Shadow:"#130828",Blur:7),"Arial Black");
        Add("Jet","FFFFFF",new(Distance:8,Shadow:"#DD3D46",Direction:0),"Impact",true);
        Add("Vinyl","EFDBAD",new(Tracking:6,Distance:6,Shadow:"#477271",Direction:225),"Consolas");
        Add("Studio","FFFFFF",new(Width:6),"Impact");
        Add("Lemon","FFED57",new(Width:5,Distance:8),"Arial Black");
        Add("Lyrics","F6F6FF",new(Radius:16,Glow:"#DA85F5",Distance:5,Blur:6),"Georgia",true);
        Add("Mint tag","0A292C",new(Corners:24),bg:"#9CEFD5");
        Add("Rose tag","701741",new(Corners:18),bg:"#FFD4DF");
        Add("Mirror","A4E7FF",new(Reflection:.42,Tracking:3),"Georgia");
        return styles;
    }

    bool CheckStyles7(){
        var catalog=BuiltInLooks();
        if(catalog.Count!=36)return false;
        foreach(var item in catalog){
            var style=item.Style with{Text="Sample",FontSize=24};
            var panel=Artwork.Create(new("",1,false,0,1){Kind="Text",Art=style},new(0,0,190,70));
            panel.Measure(new Size(190,70));panel.Arrange(new Rect(0,0,190,70));
        }
        var a=new ArtSpec("Two words",FontSize:32,Rich:JsonSerializer.Serialize(new[]{new SpanStyle(4,5,"#FF9060","Georgia",1,true,false,false)}));
        return !Artwork.Ranges(a,new(0,0,350,90))(4,5).Bounds.IsEmpty;
    }

    void StyleGallery(){
        if(!CanEdit(false) || !TextSelection || Current is not Clip {Kind:"Text" or "Caption",Art:ArtSpec original} clip)return;
        var dialog=PanelDialog("Text styles and effects",out var body,828);
        var main=new Grid{Height=Math.Clamp(SystemParameters.WorkArea.Height-230,320,490)};
        main.ColumnDefinitions.Add(new(){Width=new(365)});
        main.ColumnDefinitions.Add(new());
        body.Children.Add(main);
        var browser=new DockPanel{Margin=new(0,0,13,0)};
        main.Children.Add(browser);
        var right=new DockPanel();Grid.SetColumn(right,1);main.Children.Add(right);
        var preview=new Border{Background=ColorOf("#0E1A24"),CornerRadius=new(8),Height=130,Margin=new(2),Padding=new(5)};
        DockPanel.SetDock(preview,Dock.Top);right.Children.Add(preview);
        var tools=new StackPanel();
        right.Children.Add(new ScrollViewer{Content=tools,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var draft=original;
        var fx=draft.Effects??new();
        void Paint(){
            draft=draft with{Effects=fx};
            var b=clip.Bounds(projectWidth,projectHeight) with{X=0,Y=0};
            preview.Child=new Viewbox{Child=Artwork.Create(clip with{Art=draft},b)};
        }

        var search=new TextBox{ToolTip="Search preset names",Margin=new(3)};
        var hint=new TextBlock{Text="Search styles",Margin=new(4,0,4,4)};
        DockPanel.SetDock(hint,Dock.Top);browser.Children.Add(hint);
        DockPanel.SetDock(search,Dock.Top);browser.Children.Add(search);
        var tiles=new UniformGrid{Columns=2};
        browser.Children.Add(new ScrollViewer{Content=tiles,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        string file=Path.Combine(DataDir,"text-styles.json");
        var saved=new List<TypeLook>();
        try{if(File.Exists(file))saved=JsonSerializer.Deserialize<List<TypeLook>>(File.ReadAllText(file))??[];}
        catch(Exception){hint.Text="Saved styles unavailable";}
        var catalog=BuiltInLooks();
        void Rebuild(){
            tiles.Children.Clear();
            foreach(var look in saved.Concat(catalog).Where(t=>t?.Style!=null && t.Name!=null && t.Name.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))){
                var sample=look.Style with{Text=look.Name,FontSize=Math.Clamp(195d/Math.Max(1,look.Name.Length),10,20),Align="Center",Rich=""};
                var button=AddAction(tiles,"",()=>{
                    var preset=saved.Contains(look)?look.Style:
                        look.Style with{BackgroundFit=draft.BackgroundFit,PadX=draft.PadX,PadY=draft.PadY};
                    draft=preset with{Text=original.Text,FontSize=original.FontSize,Align=original.Align,Rich=original.Rich};
                    fx=draft.Effects??new();BuildTools();Paint();
                });
                button.ToolTip=look.Name;
                button.Height=63;button.Padding=new(3);
                button.Background=ColorOf("#0C1C27");
                button.Content=new Viewbox{Child=Artwork.Create(clip with{Art=sample},new(0,0,169,57))};
            }
        }

        void BuildTools(){
            tools.Children.Clear();
            var options=new WrapPanel();
            tools.Children.Add(options);
            void Chip(Panel pane,string label,string initial,Action<string> change){
                var b=AddAction(pane,label,()=>{});
                var mark=new Border{Width=15,Height=15,CornerRadius=new(4),Background=Artwork.BrushFor(initial)};
                b.Content=new StackPanel{Orientation=Orientation.Horizontal,Children={mark,new TextBlock{Text="  "+label}}};
                b.Click+=(_,_)=>{
                    if(!PickColor(initial,true,out var hex))return;
                    initial=hex;mark.Background=Artwork.BrushFor(hex);change(hex);Paint();
                };
            }
            Chip(options,"Text",draft.Color,color=>draft=draft with{Color=color});
            Chip(options,"Background",draft.Background,color=>draft=draft with{Background=color});
            AddAction(options,"Reset effects",()=>{fx=new();BuildTools();Paint();});
            StackPanel Group(string name){
                var p=new StackPanel();
                tools.Children.Add(new Expander{Header=name,Content=p,Foreground=Brushes.White,Margin=new(4,6,2,4)});
                return p;
            }
            void Slide(Panel pane,string title,double value,double max,Action<double> set,double min=0){
                var row=new DockPanel{Margin=new(4,4,8,3)};
                pane.Children.Add(row);
                var txt=new TextBlock{Text=$"{title}   {value:0.##}",Width=148};
                var slider=new Slider{Maximum=max,Minimum=min,Value=value,TickFrequency=1,IsSnapToTickEnabled=true};
                slider.ValueChanged+=(_,_)=>{set(slider.Value);txt.Text=$"{title}   {slider.Value:0.##}";Paint();};
                row.Children.Add(txt);row.Children.Add(slider);
            }
            tools.Children.Add(new TextBlock{Text="Background size",Margin=new(4,6,4,2)});
            var fit=new ComboBox{ItemsSource=FitModes,SelectedItem=draft.BackgroundFit,Margin=new(3)};
            tools.Children.Add(fit);
            fit.SelectionChanged+=(_,_)=>{
                draft=draft with{BackgroundFit=(string)fit.SelectedItem};
                BuildTools();Paint();
            };
            if(draft.BackgroundFit=="Fit text")
                Slide(tools,"Side padding (px)",draft.PadX,512,x=>draft=draft with{PadX=x});
            if(draft.BackgroundFit!="Layer")
                Slide(tools,"Vertical padding (px)",draft.PadY,512,x=>draft=draft with{PadY=x});
            if(selection.Count==1){
                var rich=Group("Format selected words");
                rich.Children.Add(new TextBlock{Text="Select part of your text below. Later formats override earlier ones.",TextWrapping=TextWrapping.Wrap,Margin=new(4)});
                var words=new TextBox{Text=original.Text,IsReadOnly=true,IsReadOnlyCaretVisible=true,TextWrapping=TextWrapping.Wrap,
                    MaxHeight=86,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,IsInactiveSelectionHighlightEnabled=true,Margin=new(3)};
                rich.Children.Add(words);
                var font=new ComboBox{ItemsSource=Artwork.FontsAvailable,SelectedItem=Artwork.Resolve(draft.FontFamily),Margin=new(3)};
                rich.Children.Add(font);
                var flags=new WrapPanel();rich.Children.Add(flags);
                CheckBox Flag(string label,bool state){
                    var cb=new CheckBox{Content=label,IsChecked=state,Margin=new(5)};
                    flags.Children.Add(cb);return cb;
                }
                var bold=Flag("Bold",draft.Bold);var italic=Flag("Italic",draft.Italic);var underline=Flag("Underline",draft.Underline);
                string color=draft.Color;
                Chip(flags,"Ink",color,x=>color=x);
                double spanSize=100;
                Slide(rich,"Size %",100,250,x=>spanSize=x,50);
                var applyRow=new WrapPanel();
                rich.Children.Add(applyRow);
                AddAction(applyRow,"Format selection",()=>{
                    if(words.SelectionLength==0){words.Focus();return;}
                    // WPF may expose a CRLF pair for a single newline stored in a caption.
                    int SourceOffset(int position){
                        var visible=words.Text.AsSpan(0,position);
                        int source=0;
                        for(int i=0;i<visible.Length && source<original.Text.Length;i++){
                            if(visible[i]=='\r' && i+1<visible.Length && visible[i+1]=='\n')i++;
                            if(original.Text[source]=='\r' && source+1<original.Text.Length && original.Text[source+1]=='\n')source++;
                            source++;
                        }
                        return source;
                    }
                    int first=SourceOffset(words.SelectionStart);
                    int end=SourceOffset(words.SelectionStart+words.SelectionLength);
                    var r=new SpanStyle(first,end-first,color,(string)font.SelectedItem,spanSize/100,
                        bold.IsChecked==true,italic.IsChecked==true,underline.IsChecked==true);
                    var runs=Artwork.ReadSpans(draft.Rich).Where(x=>x.Start<r.Start || x.Start+x.Length>r.Start+r.Length).Append(r);
                    draft=draft with{Rich=JsonSerializer.Serialize(runs)};Paint();
                });
                AddAction(applyRow,"Clear all ranges",()=>{draft=draft with{Rich=""};Paint();});
            }
            var outline=Group("Outline and hollow");
            Chip(outline,"Outline",fx.Outline,x=>fx=fx with{Outline=x});
            Slide(outline,"Thickness",fx.Width,20,x=>fx=fx with{Width=x});
            var hollow=new CheckBox{Content="Hollow letters",IsChecked=fx.Hollow,Margin=new(5)};
            hollow.Click+=(_,_)=>{fx=fx with{Hollow=hollow.IsChecked==true};Paint();};
            outline.Children.Add(hollow);
            var grad=Group("Gradient");
            Chip(grad,"End color",fx.Gradient==""?"#FF9966":fx.Gradient,x=>fx=fx with{Gradient=x});
            Slide(grad,"Angle °",fx.Angle,360,x=>fx=fx with{Angle=x});
            AddAction(grad,"Clear gradient",()=>{fx=fx with{Gradient=""};Paint();});
            var shade=Group("Shadow, depth and reflection");
            Chip(shade,"Shadow and depth",fx.Shadow,x=>fx=fx with{Shadow=x});
            Slide(shade,"Distance",fx.Distance,50,x=>fx=fx with{Distance=x});
            Slide(shade,"Direction °",fx.Direction,360,x=>fx=fx with{Direction=x});
            Slide(shade,"Blur",fx.Blur,60,x=>fx=fx with{Blur=x});
            Slide(shade,"Opacity %",fx.ShadowOpacity*100,100,x=>fx=fx with{ShadowOpacity=x/100});
            Slide(shade,"3D depth",fx.Depth,24,x=>fx=fx with{Depth=x});
            Slide(shade,"Reflection %",fx.Reflection*100,100,x=>fx=fx with{Reflection=x/100});
            var glow=Group("Glow");
            Chip(glow,"Glow",fx.Glow,x=>fx=fx with{Glow=x});
            Slide(glow,"Radius",fx.Radius,70,x=>fx=fx with{Radius=x});
            Slide(glow,"Intensity %",fx.GlowOpacity*100,100,x=>fx=fx with{GlowOpacity=x/100});
            var curve=Group("Spacing, curve and background");
            if(draft.Text.Length<=256){
                Slide(curve,"Letter spacing",fx.Tracking,35,x=>fx=fx with{Tracking=x},-10);
                Slide(curve,"Curve",fx.Curve,100,x=>fx=fx with{Curve=x},-100);
            }else curve.Children.Add(new TextBlock{Text="Curve and tracking support up to 256 characters."});
            Slide(curve,"Text inset",fx.Padding,90,x=>fx=fx with{Padding=x});
            Slide(curve,"Corner radius",fx.Corners,100,x=>fx=fx with{Corners=x});
        }
        var actions=new WrapPanel{Margin=new(0,10,0,0)};
        body.Children.Add(actions);
        AddAction(actions,"Save custom style…",()=>{
            var name=Microsoft.VisualBasic.Interaction.InputBox("Name for this style","Save custom style").Trim();
            if(name=="")return;
            if(saved.Any(t=>t.Name==name) && MessageBox.Show(dialog,"Update this saved style?",name,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            var copy=saved.Where(t=>t.Name!=name).Prepend(new TypeLook(name,draft with{Text="",Rich=""})).ToList();
            try{AtomicWrite(file,copy);saved=copy;search.Clear();Rebuild();}
            catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Save failed");}
        });
        AddAction(actions,"Revert",()=>{draft=original;fx=original.Effects??new();BuildTools();Paint();});
        bool all=false;
        AddAction(actions,AllStyleLabel,()=>{all=true;dialog.DialogResult=true;});
        AddAction(actions,selection.Count>1?"Apply to selection":"Apply",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        search.TextChanged+=(_,_)=>Rebuild();
        Rebuild();BuildTools();Paint();
        if(dialog.ShowDialog()==true){
            if(all || selection.Count>1)ApplyTextStyle(draft,all);
            else if(draft!=original)ModifyCurrent(clip with{Art=draft,StyleOverride=clip.Kind=="Caption" || clip.StyleOverride});
        }
    }
}

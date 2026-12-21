using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
namespace Luma;
public partial class Editor
{
    static readonly string[] shapeNames=["Rectangle","Rounded rectangle","Circle","Line"];
    Clip? styledClip;
    bool styledLocked;
    void SetupTitles(){
        TitlePanel.Children.Add(new TextBlock{Text="Select a title, shape or caption to edit its style.",Style=(Style)FindResource("Note")});
    }

    void TextClick(object sender,RoutedEventArgs e){
        var menu=new ContextMenu{PlacementTarget=sender as UIElement,Placement=PlacementMode.Bottom};
        foreach(var (name,scale,bold) in new[]{("Heading",.085,true),("Subheading",.058,true),("Body text",.039,false)}){
            var option=new MenuItem{Header=name,FontWeight=bold?FontWeights.Bold:FontWeights.Normal};
            option.Click+=(_,_)=>{
                double size=Math.Round(Math.Min(projectWidth,projectHeight)*scale);
                double height=size*3;
                InsertGraphic("Text",new ArtSpec(name,FontSize:size,Bold:bold),
                    new TransformSpec(projectWidth*.1,(projectHeight-height)/2,projectWidth*.8,height));
            };
            menu.Items.Add(option);
        }
        menu.IsOpen=true;
    }

    void ShapeClick(object sender,RoutedEventArgs e){
        var menu=new ContextMenu{PlacementTarget=sender as UIElement,Placement=PlacementMode.Bottom};
        foreach(string kind in shapeNames){
            var option=new MenuItem{Header=kind};
            option.Click+=(_,_)=>{
                double side=Math.Min(projectWidth,projectHeight)*.32;
                double w=kind=="Circle"?side:side*1.6,h=kind=="Line"?36:side;
                InsertGraphic("Shape",new ArtSpec(Shape:kind,Color:"#9CEFD5",Stroke:"#FFFFFF",StrokeWidth:kind=="Line"?10:0),
                    new TransformSpec((projectWidth-w)/2,(projectHeight-h)/2,w,h));
            };
            menu.Items.Add(option);
        }
        menu.IsOpen=true;
    }

    void UpdateTitles(){
        var c=selection.Count==1?Current:null;
        bool locked=c!=null && (Locked(c) || TrackBy(c.Track).Hidden);
        if(ReferenceEquals(c,styledClip) && locked==styledLocked)return;
        styledClip=c;styledLocked=locked;
        TitlePanel.Children.Clear();
        if(c?.Art is not ArtSpec a){
            TitlePanel.Children.Add(new TextBlock{Text="Select a title, shape or caption to edit its style.",Style=(Style)FindResource("Note")});
            return;
        }
        TitlePanel.IsEnabled=!locked;
        var panel=TitlePanel;
        void Label(string text)=>panel.Children.Add(new TextBlock{
            Text=text,FontSize=12,Foreground=ColorOf("#BAD1DA"),Margin=new Thickness(3,6,3,3),TextWrapping=TextWrapping.Wrap});
        TextBox Field(Panel parent,string description,string value){
            var box=new TextBox{Text=value,Padding=new Thickness(4),Margin=new Thickness(2),
                Background=ColorOf("#0F202A"),Foreground=Brushes.White,CaretBrush=Brushes.White,
                BorderBrush=ColorOf("#415965"),ToolTip=description};
            AutomationProperties.SetName(box,description);
            parent.Children.Add(box);
            return box;
        }
        ComboBox Choice(string name,string[] choices,string value){
            var list=new ComboBox{ItemsSource=choices,SelectedItem=value,Margin=new Thickness(2),Padding=new Thickness(5),
                Foreground=Brushes.Black,MaxDropDownHeight=240};
            AutomationProperties.SetName(list,name);
            panel.Children.Add(list);
            return list;
        }
        TextBox ColorEntry(string name,string color){
            Label(name);
            var row=new DockPanel();
            panel.Children.Add(row);
            var pick=new Button{Width=32,Padding=new Thickness(2),Background=Artwork.BrushFor(color),ToolTip="Pick a color"};
            row.Children.Add(pick);
            var input=Field(row,"#RRGGBB or #AARRGGBB",color);
            input.MaxLength=9;
            input.TextChanged+=(_,_)=>pick.Background=Artwork.BrushFor(input.Text);
            pick.Click+=(_,_)=>{
                if(PickColor(input.Text,true,out var value))input.Text=value;
            };
            return input;
        }
        var tools=new StackPanel();
        bool shape=c.Kind=="Shape";
        Label(locked?"Track locked or hidden":c.Kind=="Caption"?(c.StyleOverride?"Caption • custom style":"Caption"):c.Kind);
        ComboBox? font=null,align=null,geometry=null;
        TextBox? text=null,size=null,spacing=null,lineWidth=null;
        CheckBox Flag(string title,bool value)=>new(){Content=title,IsChecked=value,Foreground=Brushes.White,Margin=new Thickness(3)};
        var bold=Flag("Bold",a.Bold);
        var italic=Flag("Italic",a.Italic);
        var underline=Flag("Underline",a.Underline);
        if(shape){
            geometry=Choice("Shape",shapeNames.Concat(Stickers.Items.Keys).ToArray(),a.Shape);
            Label("Stroke width (px)");
            lineWidth=Field(panel,"Stroke width",a.StrokeWidth.ToString());
        }else{
            panel.Children.Add(tools);
            text=Field(panel,"Text",a.Text);
            text.AcceptsReturn=true;
            text.TextWrapping=TextWrapping.Wrap;
            text.Height=70;
            text.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            string resolved=Artwork.Resolve(a.FontFamily);
            Label(resolved==a.FontFamily?"Font":"Missing font • using "+resolved);
            font=Choice("Font",Artwork.FontsAvailable,resolved);
            Label("Size (px)       Line spacing");
            var numbers=new UniformGrid{Rows=1};
            panel.Children.Add(numbers);
            size=Field(numbers,"Font size",a.FontSize.ToString());
            spacing=Field(numbers,"Line spacing",a.LineHeight.ToString());
            var flags=new WrapPanel();
            flags.Children.Add(bold);flags.Children.Add(italic);flags.Children.Add(underline);
            panel.Children.Add(flags);
            align=Choice("Alignment",["Left","Center","Right"],a.Align);
        }
        var fg=ColorEntry(shape?"Fill / line":"Text color",a.Color);
        var bg=ColorEntry(shape?"Stroke color":"Background",shape?a.Stroke:a.Background);
        void Apply(bool track,Action? after=null){
            if(!ReferenceEquals(c,Current) || !CanEdit())return;
            static bool Hex(string value)=>value.Length is 7 or 9 && value[0]=='#' && value.Skip(1).All(Uri.IsHexDigit);
            if(!Hex(fg.Text) || !Hex(bg.Text)){Status.Text="Enter #RRGGBB or #AARRGGBB for colors.";return;}
            ArtSpec next;
            if(shape){
                if(!double.TryParse(lineWidth!.Text,out var width) || !(width>=0 && width<=512)){
                    Status.Text="Stroke width must be between 0 and 512 px.";return;
                }
                next=a with{Shape=(string)geometry!.SelectedItem,Color=fg.Text,Stroke=bg.Text,StrokeWidth=width};
            }else{
                if(!double.TryParse(size!.Text,out var px) || !(px>=1 && px<=1024) ||
                   !double.TryParse(spacing!.Text,out var factor) || !(factor>=.7 && factor<=3)){
                    Status.Text="Use a font size of 1–1024 px and line spacing of 0.7–3.";return;
                }
                next=a with{Text=text!.Text,Rich=text.Text==a.Text?a.Rich:"",Color=fg.Text,Background=bg.Text,FontFamily=(string)font!.SelectedItem,
                    Bold=bold.IsChecked==true,Italic=italic.IsChecked==true,Underline=underline.IsChecked==true,FontSize=px,LineHeight=factor,Align=(string)align!.SelectedItem};
            }
            if(c.Kind=="Caption" && !track){
                try{next=next with{Text=CleanCaption(next.Text)};}
                catch(FormatException ex){Status.Text=ex.Message;return;}
            }
            if(a.FontFamily!=next.FontFamily)RecentFont(next.FontFamily);
            if(track){StyleCaptions(next);return;}
            if(next==a){after?.Invoke();return;}
            bool custom=c.Kind=="Caption" && (c.StyleOverride || (next with {Text=a.Text})!=a);
            ModifyCurrent(c with {Art=next,StyleOverride=custom});
            if(Current?.Art==next)after?.Invoke();
        }
        if(!shape){
            AddAction(tools,"Styles and effects…",()=>Apply(false,StyleGallery)).Style=(Style)FindResource("Primary");
            AddAction(tools,"Browse fonts…",()=>Apply(false,BrowseFonts));
        }
        AddAction(panel,"Apply",()=>Apply(false)).Style=(Style)FindResource("Primary");
        if(c.Kind=="Caption")AddAction(panel,"Apply style to track",()=>Apply(true)).ToolTip="Preserve cue text and individual overrides";
    }

    void EditTitle(){
        if(!CanEdit() || Current is not Clip c || c.Kind is not ("Caption" or "Text") || c.Art is not ArtSpec a)return;
        Pause();
        var box=c.Bounds(projectWidth,projectHeight);
        var field=new TextBox{
            Text=a.Text,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            Background=ColorOf("#152834"),Foreground=Brushes.White,CaretBrush=Brushes.White,
            Width=box.W,Height=box.H,VerticalContentAlignment=VerticalAlignment.Center,
            FontFamily=Artwork.Family(a.FontFamily),FontSize=a.FontSize,
            FontWeight=a.Bold?FontWeights.Bold:FontWeights.Normal,FontStyle=a.Italic?FontStyles.Italic:FontStyles.Normal,
            TextAlignment=Artwork.Alignment(a.Align),BorderBrush=ColorOf("#9CEFD5"),BorderThickness=new Thickness(3),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            RenderTransformOrigin=new Point(.5,.5),RenderTransform=new TransformGroup{
                Children={new RotateTransform(box.Rotation),new TranslateTransform(box.X,box.Y)}
            }
        };
        Panel.SetZIndex(field,int.MaxValue);
        Handles.IsHitTestVisible=false;
        Stage.Children.Add(field);
        Status.Text="Ctrl+Enter to apply • Enter for a new line • Esc to cancel";
        bool done=false;
        void Finish(bool commit){
            if(done)return;
            done=true;
            Stage.Children.Remove(field);
            Handles.IsHitTestVisible=true;
            Status.Text=commit?"Text updated":"Edit canceled";
            if(commit && ReferenceEquals(Current,c) && field.Text!=a.Text){
                try{ModifyCurrent(c with {Art=a with {Rich="",Text=c.Kind=="Caption"?CleanCaption(field.Text):field.Text}});}
                catch(FormatException ex){Status.Text=ex.Message;}
            }
        }
        field.LostKeyboardFocus+=(_,_)=>Finish(true);
        field.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape || (e.Key==Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))){
                e.Handled=true;
                Finish(e.Key!=Key.Escape);
                Rail.Focus();
            }
        };
        field.Focus();field.SelectAll();
    }
}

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
    bool applyingProperty;
    int styledCount;
    static readonly string[] FitModes=["Fit text","Full width","Layer"];
    bool TextSelection=>selection.Count>0 && selection.All(i=>clips[i] is {Kind:"Caption" or "Text",Art:not null});
    string AllStyleLabel=>Current?.Kind=="Caption"?"Apply to all captions":"Apply to all titles";

    // Batch formatting changes artwork only. Rich runs belong to their own string.
    void ApplyTextStyle(ArtSpec style,bool all=false,string? editedText=null){
        if(!TextSelection || !CanEdit(false) || Current is not {} source)return;
        var targets=all?Enumerable.Range(0,clips.Count).Where(i=>clips[i].Kind==source.Kind):selection.AsEnumerable();
        int changed=0,skipped=0;
        foreach(int i in targets){
            var item=clips[i];
            if(Locked(item) || TrackBy(item.Track).Hidden || item.Art is not {} art){skipped++;continue;}
            var next=style with{Text=art.Text,Rich=i==Index?style.Rich:art.Rich};
            if(i==Index && editedText!=null)next=next with{Text=editedText};
            var edit=item with{Art=next,StyleOverride=item.Kind=="Caption" && !all};
            if(next.Text!=art.Text)edit=edit with{DisplayName=CueName(next.Text)};
            if(item==edit)continue;
            if(changed++==0){Pause();Remember();}
            clips[i]=edit;
        }
        if(changed>0)TrackChanged();
        Status.Text=$"Styled {changed} clips"+(skipped>0?$" · {skipped} locked or hidden skipped":"");
    }
    void SetupTitles(){
        TitlePanel.Children.Add(new TextBlock{Text="Select a title, shape or caption to edit its style.",Style=(Style)FindResource("Note")});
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
        if(applyingProperty)return;
        var c=selection.Count==1 || TextSelection?Current:null;
        bool locked=c!=null && selection.Any(i=>Locked(clips[i]) || TrackBy(clips[i].Track).Hidden);
        if(ReferenceEquals(c,styledClip) && locked==styledLocked && styledCount==selection.Count)return;
        styledCount=selection.Count;
        styledClip=c;styledLocked=locked;
        TitlePanel.Children.Clear();
        if(c?.Art is not ArtSpec a){
            TitlePanel.Children.Add(new TextBlock{Text="Select a title, shape or caption to edit its style.",Style=(Style)FindResource("Note")});
            return;
        }
        TitlePanel.IsEnabled=true;
        if(selection.Count>1){
            AddAction(TitlePanel,"Position and alignment…",()=>ShowLayer(this,new RoutedEventArgs()));
            if(locked){
                TitlePanel.Children.Add(new TextBlock{Text="Position and alignment skip locked or hidden clips. Unlock and show all selected clips to edit their shared style.",Style=(Style)FindResource("Note")});
                return;
            }
        }else TitlePanel.IsEnabled=!locked;
        var panel=TitlePanel;
        void Label(string text)=>panel.Children.Add(new TextBlock{
            Text=text,FontSize=12,Style=(Style)FindResource("Note"),Margin=new Thickness(3,6,3,3)});
        TextBox Field(Panel parent,string description,string value){
            var box=new TextBox{Text=value,Padding=new Thickness(6),Margin=new Thickness(2),ToolTip=description};
            AutomationProperties.SetName(box,description);
            parent.Children.Add(box);
            return box;
        }
        ComboBox Choice(string name,string[] choices,string value){
            var list=new ComboBox{ItemsSource=choices,SelectedItem=value,Margin=new Thickness(2),Padding=new Thickness(5),
                MaxDropDownHeight=240};
            AutomationProperties.SetName(list,name);
            panel.Children.Add(list);
            return list;
        }
        Action<string,string>? accepted=null;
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
                if(PickColor(input.Text,true,out var value)){input.Text=value;accepted?.Invoke(name,value);}
            };
            return input;
        }
        var tools=new UniformGrid{Columns=2};
        bool shape=c.Kind=="Shape";
        bool batch=selection.Count>1;
        Label(locked?"Track locked or hidden":batch?$"{selection.Count} selected · shared style":c.Kind=="Caption"?(c.StyleOverride?"Caption • custom style":"Caption"):c.Kind);
        ComboBox? font=null,align=null,geometry=null,fit=null;
        TextBox? text=null,size=null,spacing=null,lineWidth=null,padX=null,padY=null;
        CheckBox Flag(string title,bool value)=>new(){Content=title,IsChecked=value,Margin=new Thickness(3)};
        var bold=Flag("Bold",a.Bold);
        var italic=Flag("Italic",a.Italic);
        var underline=Flag("Underline",a.Underline);
        if(shape){
            geometry=Choice("Shape",shapeNames.Concat(Stickers.Items.Keys).ToArray(),a.Shape);
            Label("Stroke width (px)");
            lineWidth=Field(panel,"Stroke width",a.StrokeWidth.ToString());
        }else{
            text=Field(panel,"Text",a.Text);
            if(batch)text.Visibility=Visibility.Collapsed;
            text.AcceptsReturn=true;
            text.TextWrapping=TextWrapping.Wrap;
            text.Height=60;
            text.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            panel.Children.Add(tools);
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
        if(!shape){
            Label("Background size");
            fit=Choice("Background size",FitModes,a.BackgroundFit);
            Label("Padding (px) · sides / top & bottom");
            var pads=new UniformGrid{Rows=1};
            panel.Children.Add(pads);
            padX=Field(pads,"Horizontal padding",a.PadX.ToString());
            padY=Field(pads,"Vertical padding",a.PadY.ToString());
            void SyncPads(){
                padX.IsEnabled=fit.SelectedIndex==0;
                padY.IsEnabled=fit.SelectedIndex!=2;
            }
            fit.SelectionChanged+=(_,_)=>SyncPads();SyncPads();
        }
        void Apply(bool track,Action? after=null,bool all=false){
            if(!ReferenceEquals(c,Current) || !CanEdit(false))return;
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
                if(!double.TryParse(padX!.Text,out double x) || x is not (>=0 and <=512) ||
                   !double.TryParse(padY!.Text,out double y) || y is not (>=0 and <=512)){
                    Status.Text="Use padding between 0 and 512 px.";return;
                }
                next=a with{BackgroundFit=(string)fit!.SelectedItem,PadX=x,PadY=y,Text=text!.Text,Rich=text.Text==a.Text?a.Rich:"",Color=fg.Text,Background=bg.Text,FontFamily=(string)font!.SelectedItem,
                    Bold=bold.IsChecked==true,Italic=italic.IsChecked==true,Underline=underline.IsChecked==true,FontSize=px,LineHeight=factor,Align=(string)align!.SelectedItem};
            }
            if(c.Kind=="Caption" && !track){
                try{next=next with{Text=CleanCaption(next.Text)};}
                catch(FormatException ex){Status.Text=ex.Message;return;}
            }
            if(a.FontFamily!=next.FontFamily)RecentFont(next.FontFamily);
            if(track){StyleCaptions(next);return;}
            if(batch && !all && next.Align!=a.Align && (next with{Align=a.Align,Text=a.Text,Rich=a.Rich})==a){
                AlignParagraph(next.Align);after?.Invoke();return;
            }
            if(all || (batch && (next!=a || after==null))){
                ApplyTextStyle(next,all,batch?null:next.Text);after?.Invoke();return;
            }
            if(next==a){after?.Invoke();return;}
            bool custom=c.Kind=="Caption" && (c.StyleOverride || (next with {Text=a.Text})!=a);
            ModifyCurrent(c with {Art=next,StyleOverride=custom});
            if(Current?.Art==next)after?.Invoke();
        }
        // Preserve keyboard focus and scroll offset across inspector edits. The
        // normal selection or undo path still reconstructs the complete form.
        void ApplyProperty(){
            if(applyingProperty || batch || !ReferenceEquals(c,Current) || !ReferenceEquals(styledClip,c))return;
            applyingProperty=true;
            try{
                Apply(false);
                if(Current is {Art:ArtSpec updated} changed && !ReferenceEquals(changed,c)){
                    c=changed;styledClip=c;a=updated;
                }
            }finally{applyingProperty=false;}
        }
        if(!batch){
            foreach(var choice in new[]{font,align,geometry,fit}.OfType<ComboBox>())
                choice.SelectionChanged+=(_,_)=>ApplyProperty();
            foreach(var flag in new[]{bold,italic,underline})flag.Click+=(_,_)=>ApplyProperty();
            foreach(var input in new[]{text,size,spacing,lineWidth,padX,padY,fg,bg}.OfType<TextBox>()){
                string before=input.Text;
                input.GotKeyboardFocus+=(_,_)=>before=input.Text;
                input.LostKeyboardFocus+=(_,_)=>{if(input.Text!=before)ApplyProperty();};
                input.PreviewKeyDown+=(_,e)=>{
                    if(e.Key==Key.Escape){input.Text=before;Handles.Focus();e.Handled=true;}
                    if(e.Key==Key.Enter && (!input.AcceptsReturn || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))){
                        ApplyProperty();before=input.Text;e.Handled=true;
                    }
                };
            }
        }
        accepted=(name,value)=>{
            if(!batch){ApplyProperty();return;}
            // A single color choice should not homogenize mixed font sizes and styles.
            EditGroup(item=>item with{
                Art=name=="Background"?item.Art! with{Background=value}:item.Art! with{Color=value},
                StyleOverride=item.Kind=="Caption"
            });
        };
        if(!shape){
            var styles=AddAction(tools,"Styles…",()=>Apply(false,StyleGallery));
            styles.ToolTip="Text styles and effects";
            var fonts=AddAction(tools,"Fonts…",()=>Apply(false,BrowseFonts));
            fonts.ToolTip="Browse and import fonts";
        }
        if(batch)AddAction(panel,"Apply to selection",()=>Apply(false)).Style=(Style)FindResource("Primary");
        if(!shape)AddAction(panel,AllStyleLabel,()=>Apply(false,all:true)).ToolTip="Copy this style across the project, including custom styles. Keep words and timing.";
        if(c.Kind=="Caption" && !batch)AddAction(panel,"Apply style to track",()=>Apply(true)).ToolTip="Preserve cue text and individual overrides";
    }

    Action<bool>? finishTitleEdit;
    void EditTitle(){
        if(!CanEdit() || Current is not Clip c || c.Kind is not ("Caption" or "Text") || c.Art is not ArtSpec a)return;
        Pause();
        var box=c.Bounds(projectWidth,projectHeight);
        var field=new TextBox{
            Text=a.Text,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(0),
            Width=box.W,Height=box.H,VerticalContentAlignment=VerticalAlignment.Center,
            FontFamily=Artwork.Family(a.FontFamily),FontSize=a.FontSize,
            FontWeight=a.Bold?FontWeights.Bold:FontWeights.Normal,FontStyle=a.Italic?FontStyles.Italic:FontStyles.Normal,
            TextAlignment=Artwork.Alignment(a.Align),BorderThickness=new Thickness(1.5*ScreenUnit()),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            RenderTransformOrigin=new Point(.5,.5),RenderTransform=new TransformGroup{
                Children={new RotateTransform(box.Rotation),new TranslateTransform(box.X,box.Y)}
            }
        };
        AutomationProperties.SetName(field,"Edit on canvas");
        field.SetResourceReference(Control.BorderBrushProperty,"Accent");
        Panel.SetZIndex(field,int.MaxValue);
        Handles.IsHitTestVisible=false;
        RefreshContextBar();
        Stage.Children.Add(field);
        Status.Text="Ctrl+Enter to apply • Enter for a new line • Esc to cancel";
        bool done=false;
        void Finish(bool commit){
            if(done)return;
            done=true;
            finishTitleEdit=null;
            Stage.Children.Remove(field);
            Handles.IsHitTestVisible=true;
            Status.Text=commit?"Text updated":"Edit canceled";
            if(commit && ReferenceEquals(Current,c) && field.Text!=a.Text){
                try{ModifyCurrent(c with {Art=a with {Rich="",Text=c.Kind=="Caption"?CleanCaption(field.Text):field.Text}});}
                catch(FormatException ex){Status.Text=ex.Message;}
            }
            RefreshContextBar();
        }
        finishTitleEdit=Finish;
        // Keep the editor alive when Windows temporarily transfers keyboard focus to another app.
        field.LostFocus+=(_,_)=>Finish(true);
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

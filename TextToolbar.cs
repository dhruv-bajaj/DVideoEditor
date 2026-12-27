using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;
public partial class Editor
{
    // Keep toolbar controls at screen scale when the canvas is zoomed or panned.
    void PositionToolbar(Clip clip){
        if(quickBox==null)return;
        double width=Viewport.ActualWidth-20,height=Viewport.ActualHeight-20;
        if(width<150 || height<48 || !Viewport.IsAncestorOf(Handles)){
            quickBox.Visibility=Visibility.Collapsed;return;
        }
        var region=Handles.TransformToAncestor(Viewport).TransformBounds(Envelope(clip.Bounds(projectWidth,projectHeight)));
        region.Intersect(new Rect(0,0,width+20,height+20));
        if(region.IsEmpty){quickBox.Visibility=Visibility.Collapsed;return;}
        quickBox.Visibility=Visibility.Visible;
        quickBox.MaxWidth=width;
        quick.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=Math.Min(width,quick.DesiredSize.Width+8),h=quick.DesiredSize.Height+8;
        double x=Math.Clamp(region.Left+(region.Width-w)/2,5,width+10-w);
        double y=region.Top-36-h;
        if(y<5)y=region.Bottom+12+h<height+15?region.Bottom+12:region.Top>height-region.Bottom?5:height+15-h;
        quickBox.Margin=new(Math.Round(x),Math.Round(y),0,0);
    }

    void AddTextToolbar(ArtSpec art){
        Button Tool(string title,string tip,Action action,bool active=false){
            var button=AddAction(quick,title,action);
            button.Padding=new(6,3,6,3);button.Margin=new(1);button.FontSize=13;
            button.ToolTip=tip;
            AutomationProperties.SetName(button,tip);
            if(active){
                button.SetResourceReference(Control.BackgroundProperty,"Selected");
                button.SetResourceReference(Control.ForegroundProperty,"Accent");
            }else button.Background=Brushes.Transparent;
            return button;
        }
        ComboBox Choice(string name,double width){
            var field=new ComboBox{Width=width,ToolTip=name,Margin=new(2),Padding=new(5,3,5,3),FontSize=12,
                MaxDropDownHeight=260};
            AutomationProperties.SetName(field,name);
            quick.Children.Add(field);
            return field;
        }
        var font=Choice("Font",106);
        font.ItemsSource=Artwork.FontsAvailable;
        font.SelectedItem=Artwork.Resolve(art.FontFamily);
        font.SelectionChanged+=(_,_)=>{
            if(font.SelectedItem is string name && Current?.Art==art && name!=art.FontFamily){
                ChangeStyle(a=>a with{FontFamily=name});RecentFont(name);
            }
        };
        var size=Choice("Font size",57);
        size.ItemsSource=new double[]{12,16,20,24,28,32,36,40,44,48,54,60,64,72,80,96,120,144,180,220}
            .Append(art.FontSize).Distinct().Order().ToArray();
        size.SelectedItem=art.FontSize;
        size.SelectionChanged+=(_,_)=>{
            if(size.SelectedItem is double px && Current?.Art==art && px!=art.FontSize)ChangeStyle(a=>a with{FontSize=px});
        };
        Tool("B","Bold",()=>ChangeStyle(a=>a with{Bold=!a.Bold}),art.Bold).FontWeight=FontWeights.Bold;
        Tool("I","Italic",()=>ChangeStyle(a=>a with{Italic=!a.Italic}),art.Italic).FontStyle=FontStyles.Italic;
        Tool("U","Underline",()=>ChangeStyle(a=>a with{Underline=!a.Underline}),art.Underline)
            .Content=new TextBlock{Text="U",TextDecorations=TextDecorations.Underline};
        var alignment=Choice("Alignment",78);
        alignment.ItemsSource=new[]{"Left","Center","Right"};alignment.SelectedItem=art.Align;
        alignment.SelectionChanged+=(_,_)=>{
            if(alignment.SelectedItem is string value && Current?.Art==art && value!=art.Align)ChangeStyle(a=>a with{Align=value});
        };
        Tool("A","Text color",ChooseInk).Content=new Border{Child=new TextBlock{Text="A",FontWeight=FontWeights.Bold},
            BorderThickness=new(0,0,0,3),BorderBrush=Artwork.BrushFor(art.Color)};
    }

    void CheckInlineText(Action<bool,string> check){
        var title=new Clip("",2,false,0,2){Kind="Text",Art=new ArtSpec("Before",Bold:false),Box=new(180,200,600,160)};
        ApplyProject([],[title]);Select(0);SeekProject(0);UpdateLayout();Outline();
        check(quickBox?.Visibility==Visibility.Visible && quick.Children.OfType<ComboBox>().Count()==3,"floating text controls");
        quick.Children.OfType<Button>().First(b=>Equals(b.Content,"B")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(Current?.Art?.Bold==true,"floating bold control");
        Undo(this,new());
        check(Current?.Art?.Bold==false,"undo floating format");
        UpdateLayout();
        EditTitle();
        check(Stage.Children.OfType<TextBox>().Count()==1,"inline field opened · "+Status.Text);
        var input=Stage.Children.OfType<TextBox>().Single();
        input.Text="After";finishTitleEdit?.Invoke(true);
        check(Current?.Art?.Text=="After" && Handles.IsHitTestVisible,"inline edit");
        Undo(this,new());
        check(Current?.Art?.Text=="Before","undo inline edit");
    }
}

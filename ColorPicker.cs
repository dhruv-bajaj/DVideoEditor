using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
public partial class Editor
{
    static void InstallTheme(Application app)=>app.Resources.MergedDictionaries.Add(
        new ResourceDictionary{Source=new Uri("/DVideoEditor;component/StudioTheme.xaml",UriKind.Relative)});
    readonly List<string> recentColors=new();
    static Color HueColor(double h){
        double t=h/60;
        byte x=(byte)Math.Round(255*(1-Math.Abs(t%2-1)));
        return (int)t switch{0=>Color.FromRgb(255,x,0),1=>Color.FromRgb(x,255,0),2=>Color.FromRgb(0,255,x),
            3=>Color.FromRgb(0,x,255),4=>Color.FromRgb(x,0,255),_=>Color.FromRgb(255,0,x)};
    }
    bool PickColor(string initial,bool alpha,out string color){
        Pause();color=initial;
        var dialog=PanelDialog("Choose color",out var body,450);
        dialog.Owner=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.IsActive && w!=dialog)??this;
        var area=new Grid{Height=138,Margin=new(4)};
        var tint=new Border{Background=new LinearGradientBrush(Colors.White,Color.FromArgb(0,255,255,255),0)};
        var dark=new Border{Background=new LinearGradientBrush(Color.FromArgb(0,0,0,0),Colors.Black,90)};
        var marker=new Border{Width=12,Height=12,BorderThickness=new(2),CornerRadius=new(6),BorderBrush=Brushes.White,
            Child=new Border{BorderThickness=new(1),CornerRadius=new(4),BorderBrush=Brushes.Black},IsHitTestVisible=false};
        area.Children.Add(tint);area.Children.Add(dark);area.Children.Add(marker);
        area.Cursor=Cursors.Cross;body.Children.Add(area);
        var rainbow=new LinearGradientBrush();
        rainbow.EndPoint=new Point(1,0);
        for(int n=0;n<=6;n++)rainbow.GradientStops.Add(new(HueColor(60*n),n/6d));
        body.Children.Add(new Border{Background=rainbow,Height=8,CornerRadius=new(4),Margin=new(10,5,10,0)});
        var hue=new Slider{Maximum=360,Margin=new(4,0,4,4)};
        body.Children.Add(hue);
        var opacity=new Slider{Maximum=255,Value=255,Margin=new(4),Width=204};
        var opacityLabel=new TextBlock{Margin=new(4)};
        if(alpha)body.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Children={opacityLabel,opacity}});
        var row=new StackPanel{Orientation=Orientation.Horizontal};body.Children.Add(row);
        var sample=new Border{Width=41,Height=32,CornerRadius=new(6),Margin=new(3)};
        row.Children.Add(sample);
        TextBox Input(string title,int width){
            var box=new TextBox{Width=width,Margin=new(3),ToolTip=title};
            row.Children.Add(new StackPanel{Children={new TextBlock{Text=title,Margin=new(3,2,0,1)},box}});
            return box;
        }
        var hex=Input("Hex",113);var red=Input("R",60);var green=Input("G",60);var blue=Input("B",60);
        var actions=new WrapPanel();
        bool busy=false;
        double s=0,v=0;
        string result="";
        var ok=AddAction(actions,"Apply",()=>dialog.DialogResult=true);
        ok.Style=(Style)FindResource("Primary");ok.IsDefault=true;
        void Show(Color c,object? source=null){
            busy=true;
            if(!alpha)c.A=255;
            if(source==hex || source==null){
                var max=Math.Max(c.R,Math.Max(c.G,c.B));var min=Math.Min(c.R,Math.Min(c.G,c.B));
                double d=max-min;
                v=max/255d;s=max==0?0:d/max;
                if(d>0)hue.Value=(360+60*(max==c.R?(c.G-c.B)/d:max==c.G?2+(c.B-c.R)/d:4+(c.R-c.G)/d))%360;
                opacity.Value=c.A;
            }
            result=c.A==255?"#"+c.ToString()[3..]:c.ToString();
            if(source!=hex)hex.Text=result;
            if(source!=red)red.Text=c.R.ToString();
            if(source!=green)green.Text=c.G.ToString();
            if(source!=blue)blue.Text=c.B.ToString();
            area.Background=new SolidColorBrush(HueColor(hue.Value));
            marker.RenderTransform=new TranslateTransform((s-.5)*area.ActualWidth,(.5-v)*area.ActualHeight);
            sample.Background=new SolidColorBrush(c);
            opacityLabel.Text=$"Opacity  {c.A/2.55:0}%";
            ok.IsEnabled=true;busy=false;
        }
        void Choose(){
            if(busy)return;
            var h=HueColor(hue.Value);
            byte C(byte x)=>(byte)Math.Round(v*(255*(1-s)+s*x));
            Show(Color.FromArgb((byte)opacity.Value,C(h.R),C(h.G),C(h.B)),area);
        }
        void At(Point pt){
            s=Math.Clamp(pt.X/area.ActualWidth,0,1);v=1-Math.Clamp(pt.Y/area.ActualHeight,0,1);Choose();
        }
        area.MouseLeftButtonDown+=(_,e)=>{area.CaptureMouse();At(e.GetPosition(area));};
        area.MouseMove+=(_,e)=>{if(area.IsMouseCaptured)At(e.GetPosition(area));};
        area.MouseLeftButtonUp+=(_,_)=>area.ReleaseMouseCapture();
        hue.ValueChanged+=(_,_)=>Choose();opacity.ValueChanged+=(_,_)=>Choose();
        bool ValidHex(string x)=>x.Length>0 && (x.Length==7 || alpha && x.Length==9) && x[0]=='#' && x.Skip(1).All(Uri.IsHexDigit);
        hex.TextChanged+=(_,_)=>{
            if(busy)return;
            if(ValidHex(hex.Text))Show(ColorOf(hex.Text).Color,hex);else ok.IsEnabled=false;
        };
        foreach(var box in new[]{red,green,blue})box.TextChanged+=(_,_)=>{
            if(busy)return;
            if(byte.TryParse(red.Text,out byte r)&&byte.TryParse(green.Text,out byte g)&&byte.TryParse(blue.Text,out byte b))
                Show(Color.FromArgb((byte)opacity.Value,r,g,b));
            else ok.IsEnabled=false;
        };
        void Chips(string title,IEnumerable<string> colors){
            var panel=new WrapPanel();
            foreach(var value in colors.Where(x=>!string.IsNullOrEmpty(x)).Distinct().Take(11)){
                var swatch=ColorOf(value).Color;
                var chip=AddAction(panel,"",()=>Show(swatch));
                chip.Width=28;chip.Height=25;chip.Background=new SolidColorBrush(swatch);chip.ToolTip=value;
            }
            if(panel.Children.Count>0){
                body.Children.Add(new TextBlock{Text=title,Margin=new(3,5,0,1)});
                body.Children.Add(panel);
            }
        }
        Chips("Project",clips.SelectMany(c=>new[]{c.Art?.Color??"",c.Art?.Background??"",c.Art?.Stroke??"",c.LabelColor,c.FadeColor}).Prepend(background)
            .Where(x=>x.Length is 7 or 9 && x.StartsWith('#') && x.Skip(1).All(Uri.IsHexDigit)));
        Chips("Recent",recentColors);
        AddAction(actions,"Pick from canvas",()=>{
            var bitmap=new RenderTargetBitmap(projectWidth,projectHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(Stage);
            var picker=PanelDialog("Click a color",out var panel,620);picker.Owner=dialog;
            var image=new Image{Source=bitmap,Stretch=Stretch.Fill,Cursor=Cursors.Cross};
            panel.Children.Add(new Viewbox{Width=550,Height=320,Child=image});
            image.MouseLeftButtonDown+=(_,e)=>{
                var p=e.GetPosition(image);var pixel=new byte[4];
                bitmap.CopyPixels(new Int32Rect(Math.Clamp((int)p.X,0,projectWidth-1),Math.Clamp((int)p.Y,0,projectHeight-1),1,1),pixel,4,0);
                Show(Color.FromRgb(pixel[2],pixel[1],pixel[0]));picker.Close();
            };
            picker.ShowDialog();
        });
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        actions.Margin=new(0,8,0,0);body.Children.Add(actions);
        dialog.Loaded+=(_,_)=>Show(ValidHex(initial)?ColorOf(initial).Color:Colors.White);
        if(dialog.ShowDialog()!=true)return false;
        color=result;recentColors.Remove(result);recentColors.Insert(0,result);
        if(recentColors.Count>11)recentColors.RemoveAt(11);
        return true;
    }
}

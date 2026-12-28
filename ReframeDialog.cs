using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
public partial class Editor
{
    void CropDialog(){
        if(Current is not {Kind:"Video" or "Image",Poster:not null} c || !FrameTargets(0).Contains(Index)){
            Status.Text="Select an unlocked, visible video or photo first.";return;
        }
        Pause();
        using var stop=new CancellationTokenSource();
        var dialog=PanelDialog("Crop and reframe",out var body,Math.Min(910,SystemParameters.WorkArea.Width-22));
        dialog.Closed+=(_,_)=>stop.Cancel();
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new(){Width=new(284)});
        body.Children.Add(grid);
        double height=Math.Clamp(SystemParameters.WorkArea.Height-230,252,476);
        var panel=new StackPanel{Margin=new(10,0,4,0)};
        var scroll=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=height};
        Grid.SetColumn(scroll,1);grid.Children.Add(scroll);
        var outer=c.Bounds(projectWidth,projectHeight);
        ImageSource? picture=c.Kind=="Image"?PreviewStill(c):c.Start>0?null:c.Poster;
        double t=c.Start+Math.Clamp(PreviewTime-c.At,0,Math.Max(0,c.Length-1d/30))*c.Speed;
        var surface=new Canvas{Width=outer.W,Height=outer.H,ClipToBounds=true,Background=Artwork.BrushFor(background),
            Cursor=Cursors.SizeAll,IsManipulationEnabled=true};
        grid.Children.Add(new Border{Background=ColorOf("#101420"),Height=height,Padding=new(12),CornerRadius=new(8),
            Child=new Viewbox{Child=surface,Stretch=Stretch.Uniform}});
        var note=new TextBlock{Style=(Style)FindResource("Note"),MinHeight=32};
        body.Children.Add(note);
        var actions=new WrapPanel();body.Children.Add(actions);
        var ratioNames=new[]{"Canvas","Original","16:9","9:16","1:1","4:5","4:3","21:9"};
        double[] ratios=[0,MediaAspect(c),16d/9,9d/16,1,4d/5,4d/3,21d/9];
        var saved=c.Frame;
        double ratio=saved?.Ratio??0,x=saved?.PanX??0,y=saved?.PanY??0;
        string color=saved?.Color??"#202938";
        bool filling=false,busy=false,free=false,reset=false,setting=false;
        PortraitPath? path=saved!=null?c.Portrait:null;
        Clip? media=null;
        void Label(string title)=>panel.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new(4,5,3,3)});
        ComboBox List(string[] names,int index){
            var box=new ComboBox{ItemsSource=names,SelectedIndex=index,Margin=new(3)};
            panel.Children.Add(box);return box;
        }
        Label("Frame inside this clip");
        var sizes=List(ratioNames,Math.Max(0,Array.FindIndex(ratios,r=>Math.Abs(r-ratio)<.00001)));
        var modes=new UniformGrid{Rows=1};panel.Children.Add(modes);
        var zoomText=new TextBlock{Margin=new(4,7,3,3),FontWeight=FontWeights.SemiBold};panel.Children.Add(zoomText);
        var scaling=new DockPanel();panel.Children.Add(scaling);
        var zoom=new Slider{Minimum=.1,Maximum=Math.Max(5,saved?.Zoom??1),Value=saved?.Zoom??1,Margin=new(5,0,5,0)};
        var minus=AddAction(scaling,"−",()=>zoom.Value/=1.12);
        var plus=AddAction(scaling,"+",()=>zoom.Value*=1.12);DockPanel.SetDock(plus,Dock.Right);
        scaling.Children.Add(zoom);
        Label("Background");
        var back=List(["None","Color","Blur","Image","Video"],saved?.Backdrop switch{"Color"=>1,"Blur"=>2,_=>0});
        var blur=new Slider{Minimum=1,Maximum=60,Value=saved?.Blur??20,Margin=new(6,7,6,8),ToolTip="Blur radius"};
        panel.Children.Add(blur);
        var choose=AddAction(panel,"Choose…",()=>{});
        Label("Apply to");
        var scope=List(["This clip","Selected clips","This track","All videos"],selection.Count>1?1:0);
        var targetCounts=Enumerable.Range(0,4).Select(i=>FrameTargets(i).Count).ToArray();
        var scopeNote=new TextBlock{Style=(Style)FindResource("Note")};panel.Children.Add(scopeNote);
        Rect Area()=>Aperture(outer.W,outer.H,ratio);
        string Back()=>back.SelectedIndex switch{1=>"Color",2=>"Blur",_=>"None"};
        Clip Make(Clip item){
            if(reset)return item with{Frame=null,Box=item.Bounds(projectWidth,projectHeight) with{
                Cover=false,CropX=0,CropY=0,CropW=1,CropH=1},Portrait=null,CircleCrop=false,FrameShape="Rectangle"};
            var b=item.Bounds(projectWidth,projectHeight);
            double r=sizes.SelectedIndex==1?MediaAspect(item):ratio;
            double z=filling?Math.Min(50,FillZoom(item,Aperture(b.W,b.H,r))):zoom.Value;
            return Reposition(item,projectWidth,projectHeight,r,z,x,y,Back(),color,blur.Value,path);
        }
        var apply=AddAction(actions,"Apply",()=>{
            if(!ReferenceEquals(c,Current))return;
            var targets=FrameTargets(scope.SelectedIndex);
            if(!CommitFrames(targets,Make,back.SelectedIndex>=3?media:null,out var error)){note.Text=error;return;}
            dialog.DialogResult=true;
        });
        apply.Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",dialog.Close).IsCancel=true;
        void Paint(){
            if(setting || stop.IsCancellationRequested)return;
            var sample=Make(c);
            var b=sample.Bounds(projectWidth,projectHeight) with{X=0,Y=0,Rotation=0,Opacity=1};
            if(path!=null)b=path.At(b,t);
            surface.Children.Clear();
            if(media!=null && back.SelectedIndex>=3)
                surface.Children.Add(new Image{Width=b.W,Height=b.H,Stretch=Stretch.UniformToFill,Source=media.Poster});
            var image=new Image{Source=picture,Stretch=Stretch.Fill};
            surface.Children.Add(Composition.Layout(sample,b,image));
            var area=Area();
            if(ratio>0){
                double unit=Math.Max(outer.W/500,outer.H/height);
                var edge=new Border{BorderBrush=ColorOf("#68EDBD"),BorderThickness=new(unit*1.6),
                    Width=area.Width,Height=area.Height,IsHitTestVisible=false};
                Canvas.SetLeft(edge,area.Left);Canvas.SetTop(edge,area.Top);surface.Children.Add(edge);
            }
            zoomText.Text=$"Zoom   {zoom.Value:P0}"+(path!=null?"   ·   Smart":filling?"   ·   Fill":"");
            blur.Visibility=back.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            choose.Visibility=back.SelectedIndex is 1 or 3 or 4?Visibility.Visible:Visibility.Collapsed;
            choose.Content=back.SelectedIndex==1?"Choose color   "+color:media?.Name??"Choose file…";
            int n=targetCounts[scope.SelectedIndex];
            scopeNote.Text=$"{n} eligible · locked and hidden clips are skipped";
            apply.IsEnabled=!busy && n>0 && (back.SelectedIndex<3 || media!=null);
            note.Text=busy?"Working…":picture==null?"Loading preview…":back.SelectedIndex>=3?"Media backgrounds are added as independent, muted layers. Video repeats to cover the range.":
                $"Drag to position. Pinch or Ctrl + wheel to zoom. Output stays {projectWidth} × {projectHeight}. Change the project ratio above the preview.";
        }
        void SetZoom(double value,bool fill=false){
            setting=true;zoom.Maximum=Math.Max(5,value);zoom.Value=value;
            x=y=0;filling=fill;path=null;reset=false;setting=false;Paint();
        }
        AddAction(modes,"Fit",()=>SetZoom(1)).ToolTip="Show the entire source";
        AddAction(modes,"Fill",()=>SetZoom(Math.Min(50,FillZoom(c,Area())),true)).ToolTip="Fill the selected frame";
        var smart=AddAction(modes,"Smart",()=>{});
        smart.IsEnabled=CanAnalyze(c);smart.ToolTip="Track a subject in 9:16 on videos up to five minutes";
        smart.Click+=async (_,_)=>{
            busy=true;scroll.IsEnabled=false;Paint();
            try{
                var result=await AnalyzePortrait(c,stop.Token);
                if(stop.IsCancellationRequested)return;
                sizes.SelectedIndex=3;
                scope.SelectedIndex=0;
                SetZoom(Math.Min(50,FillZoom(c,Area())*result.Zoom));
                path=result.Path;
            }catch(OperationCanceledException){}catch(Exception ex){if(dialog.IsVisible)MessageBox.Show(dialog,ex.Message,"Smart 9:16");}
            finally{busy=false;scroll.IsEnabled=true;Paint();}
        };
        sizes.SelectionChanged+=(_,_)=>{
            if(setting)return;
            ratio=ratios[sizes.SelectedIndex];SetZoom(1);
        };
        zoom.ValueChanged+=(_,_)=>{if(!setting){path=null;reset=filling=false;Paint();}};
        scope.SelectionChanged+=(_,_)=>{if(scope.SelectedIndex!=0)path=null;Paint();};
        blur.ValueChanged+=(_,_)=>Paint();
        back.SelectionChanged+=(_,_)=>{media=null;reset=false;Paint();};
        choose.Click+=async (_,_)=>{
            if(back.SelectedIndex==1){
                if(PickColor(color,false,out var value))color=value;
            }else{
                busy=true;scroll.IsEnabled=false;Paint();
                try{media=await PickBackdropMedia(back.SelectedIndex==4)??media;}
                finally{busy=false;scroll.IsEnabled=true;}
            }
            Paint();
        };
        AddAction(actions,"Reset",()=>{
            sizes.SelectedIndex=0;ratio=0;back.SelectedIndex=0;SetZoom(1);reset=true;Paint();
        });
        AddAction(actions,"Free crop and shapes…",()=>{free=true;dialog.Close();}).IsEnabled=selection.Count==1;
        Point drag=default;
        void Pan(Vector delta){
            if(busy)return;
            var area=Area();
            var current=Make(c).Frame;
            x=(current?.PanX??0)+delta.X/area.Width;
            y=(current?.PanY??0)+delta.Y/area.Height;
            path=null;reset=false;Paint();
        }
        surface.MouseLeftButtonDown+=(_,e)=>{
            if(e.StylusDevice!=null || busy)return;
            drag=e.GetPosition(surface);surface.CaptureMouse();e.Handled=true;
        };
        surface.MouseMove+=(_,e)=>{
            if(!surface.IsMouseCaptured)return;
            var pt=e.GetPosition(surface);Pan(pt-drag);drag=pt;
        };
        surface.MouseLeftButtonUp+=(_,_)=>surface.ReleaseMouseCapture();
        void Scale(double factor){
            if(!busy && double.IsFinite(factor) && factor>0)zoom.Value=Math.Clamp(zoom.Value*factor,.1,zoom.Maximum);
        }
        surface.PreviewMouseWheel+=(_,e)=>{
            if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
            Scale(Math.Pow(1.12,e.Delta/120d));e.Handled=true;
        };
        surface.ManipulationStarting+=(_,e)=>{
            e.ManipulationContainer=surface;e.Mode=ManipulationModes.Scale|ManipulationModes.Translate;e.Handled=true;
        };
        surface.ManipulationDelta+=(_,e)=>{
            var delta=e.DeltaManipulation;Scale(Math.Sqrt(delta.Scale.X*delta.Scale.Y));Pan(delta.Translation);e.Handled=true;
        };
        double span=0;
        IntPtr Gesture(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
            if(msg!=0x119 || surface.AreAnyTouchesOver)return IntPtr.Zero;
            var info=new GestureInfo{Size=(uint)Marshal.SizeOf<GestureInfo>()};
            if(!GetGestureInfo(lp,ref info) || info.Id!=3)return IntPtr.Zero;
            if(!new Rect(0,0,outer.W,outer.H).Contains(surface.PointFromScreen(new Point(info.X,info.Y))))return IntPtr.Zero;
            CloseGestureInfoHandle(lp);handled=true;
            double distance=info.Argument&0xffffffff;
            if((info.Flags&1)==0 && span>0 && distance>0)Scale(distance/span);
            span=(info.Flags&4)!=0?0:distance;
            return IntPtr.Zero;
        }
        dialog.SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(dialog).Handle)?.AddHook(Gesture);
        dialog.Loaded+=async (_,_)=>{
            if(c.Kind=="Video"){picture=await PictureAtStart(c with{Start=t})??picture;Paint();}
        };
        Paint();
        dialog.ShowDialog();
        if(free)FreeCropDialog();
    }
}

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Luma;
public partial class Editor
{
    void FreeCropDialog(){
        if(!CanEdit() || Current is not Clip {Kind:"Image" or "Video"} c)return;
        if(c.PositionLocked){Status.Text="Unlock position before cropping.";return;}
        var source=c.Kind=="Image"?PreviewStill(c):c.Poster;
        if(source==null){Status.Text="Relink the source before cropping.";return;}
        var box=c.Bounds(projectWidth,projectHeight);
        if(c.Portrait is {} path)box=path.At(box,c.Start+Math.Clamp(PreviewTime-c.At,0,c.Length)*c.Speed);
        var dialog=PanelDialog("Crop and frame",out var body,720);
        var bar=new DockPanel{Margin=new(0,0,0,12)};
        body.Children.Add(bar);
        var frames=new ComboBox{ItemsSource=FrameMask.Names,SelectedItem=FrameMask.Name(c),Width=192,Margin=new(4),MaxDropDownHeight=230};
        DockPanel.SetDock(frames,Dock.Right);bar.Children.Add(frames);
        var presets=new UniformGrid{Rows=1};bar.Children.Add(presets);
        double stageWidth=646,stageHeight=Math.Clamp(SystemParameters.WorkArea.Height-290,176,430);
        double scale=Math.Min((stageWidth-24)/source.PixelWidth,(stageHeight-24)/source.PixelHeight);
        double w=source.PixelWidth*scale,h=source.PixelHeight*scale;
        var canvas=new Canvas{Width=w,Height=h,Background=Brushes.Black,IsManipulationEnabled=true,Cursor=Cursors.SizeAll};
        var stage=new Border{Height=stageHeight,Background=ColorOf("#0B1722"),CornerRadius=new(7),Child=canvas};
        body.Children.Add(stage);
        var picture=new Image{Source=c.Kind=="Video" && c.Start>0?null:source,Width=w,Height=h,Stretch=Stretch.Fill};
        canvas.Children.Add(picture);
        var shade=new Path{Fill=Artwork.BrushFor("#A0061017")};
        var outline=new Path{Stroke=ColorOf("#83F4D4"),StrokeThickness=2};
        canvas.Children.Add(shade);canvas.Children.Add(outline);
        var note=new TextBlock{Margin=new(3,9,3,6),TextWrapping=TextWrapping.Wrap};
        body.Children.Add(note);
        var actions=new WrapPanel();body.Children.Add(actions);
        var area=new Rect(0,0,w,h);
        var crop=new Rect(box.CropX*w,box.CropY*h,box.CropW*w,box.CropH*h);
        string Shape()=>frames.SelectedItem as string??"Rectangle";
        double FrameRatio()=>Shape()=="Circle"?1:box.W/box.H;
        double ratio=Shape()=="Rectangle"?0:FrameRatio();
        double min=Math.Min(20,Math.Min(w,h)*.2);
        var grips=Enumerable.Range(0,8).Select(i=>new Border{
            Width=12,Height=12,Background=Brushes.White,BorderBrush=ColorOf("#27665F"),BorderThickness=new(1),
            CornerRadius=new(3),Cursor=(i%4) switch{0=>Cursors.SizeNWSE,1=>Cursors.SizeNS,2=>Cursors.SizeNESW,_=>Cursors.SizeWE}
        }).ToArray();
        foreach(var grip in grips)canvas.Children.Add(grip);

        bool Portrait()=>Math.Abs(ratio-9d/16)<.0001 && Shape()=="Rectangle";
        double displayScale=1;
        void Draw(){
            var frame=FrameMask.Create(Shape(),crop.Width,crop.Height);
            Geometry mask=new RectangleGeometry(crop);
            if(frame!=null){
                var group=new GeometryGroup{Transform=new TranslateTransform(crop.X,crop.Y)};
                group.Children.Add(frame);mask=group;
            }
            shade.Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(area),mask);
            outline.Data=mask;
            int[] dx=[0,1,2,2,2,1,0,0],dy=[0,0,0,1,2,2,2,1];
            for(int i=0;i<8;i++){
                Canvas.SetLeft(grips[i],crop.X+crop.Width*dx[i]/2-6);
                Canvas.SetTop(grips[i],crop.Y+crop.Height*dy[i]/2-6);
            }
            displayScale=Portrait()?Math.Min(w/crop.Width,h/crop.Height):1;
            canvas.ClipToBounds=Portrait();
            picture.Width=w*displayScale;picture.Height=h*displayScale;
            Canvas.SetLeft(picture,Portrait()?w/2-(crop.X+crop.Width/2)*displayScale:0);
            Canvas.SetTop(picture,Portrait()?h/2-(crop.Y+crop.Height/2)*displayScale:0);
            foreach(var grip in grips)grip.Visibility=Portrait()?Visibility.Collapsed:Visibility.Visible;
            if(Portrait()){
                Rect fixedFrame=new((w-crop.Width*displayScale)/2,(h-crop.Height*displayScale)/2,crop.Width*displayScale,crop.Height*displayScale);
                outline.Data=new RectangleGeometry(fixedFrame);
                shade.Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(area),outline.Data);
                note.Text=$"9:16   ·   {displayScale:0.00}×   ·   Drag video inside the frame. Pinch or Ctrl + wheel to zoom.";
                return;
            }
            note.Text=$"Drag inside to reframe. Drag handles or pinch to resize. Ctrl + wheel zooms.   {crop.Width/w:P0} × {crop.Height/h:P0}";
        }
        void FitRatio(Rect bounds){
            if(ratio<=0){Draw();return;}
            double width=Math.Min(bounds.Width,bounds.Height*ratio),height=width/ratio;
            crop=new Rect(bounds.X+(bounds.Width-width)/2,bounds.Y+(bounds.Height-height)/2,width,height);
            Draw();
        }
        void Move(Rect r,double dx,double dy){
            crop=new Rect(Math.Clamp(r.X+dx,0,Math.Max(0,w-r.Width)),Math.Clamp(r.Y+dy,0,Math.Max(0,h-r.Height)),r.Width,r.Height);
            Draw();
        }
        void Zoom(double factor,Point? focus=null){
            if(!double.IsFinite(factor) || factor<=0)return;
            double max=Math.Min(w/crop.Width,h/crop.Height);
            double s=Math.Clamp(1/factor,Math.Min(max,min/Math.Min(crop.Width,crop.Height)),max);
            var next=new Rect(crop.X,crop.Y,crop.Width*s,crop.Height*s);
            double u=.5,v=.5;
            if(Portrait() && focus is Point pt){
                u=Math.Clamp(.5+(pt.X-w/2)/(crop.Width*displayScale),0,1);
                v=Math.Clamp(.5+(pt.Y-h/2)/(crop.Height*displayScale),0,1);
            }
            Move(next,(crop.Width-next.Width)*u,(crop.Height-next.Height)*v);
        }
        foreach(var (label,value) in new (string,double)[]{("Free",0),("16:9",16d/9),("9:16",9d/16),("1:1",1),("4:3",4d/3)}){
            AddAction(presets,label,()=>{
                frames.SelectedIndex=0;
                ratio=value;
                FitRatio(area);
            }).ToolTip="Rectangular crop • "+label;
        }
        frames.SelectionChanged+=(_,_)=>{
            ratio=Shape()=="Rectangle"?0:FrameRatio();
            FitRatio(area);
        };
        int active=-1;
        Point anchor=default;
        Rect start=default;
        canvas.MouseLeftButtonDown+=(_,e)=>{
            if(e.StylusDevice!=null && canvas.AreAnyTouchesOver)return;
            anchor=e.GetPosition(canvas);start=crop;
            active=Array.FindIndex(grips,g=>g.IsMouseOver);
            canvas.CaptureMouse();e.Handled=true;
        };
        canvas.MouseLeftButtonUp+=(_,_)=>canvas.ReleaseMouseCapture();
        canvas.MouseMove+=(_,e)=>{
            if(!canvas.IsMouseCaptured)return;
            var d=e.GetPosition(canvas)-anchor;
            if(active<0){
                double drag=Portrait()?-1/displayScale:1;
                Move(start,d.X*drag,d.Y*drag);return;
            }
            bool left=active is 0 or 6 or 7,top=active is 0 or 1 or 2;
            bool vertical=active is 1 or 5,horizontal=active is 3 or 7;
            double x=left?start.Right:start.X,y=top?start.Bottom:start.Y;
            double maxW=vertical?2*Math.Min(start.X+start.Width/2,w-start.X-start.Width/2):left?x:w-x;
            double maxH=horizontal?2*Math.Min(start.Y+start.Height/2,h-start.Y-start.Height/2):top?y:h-y;
            double width=vertical?start.Width:start.Width+(left?-d.X:d.X);
            double height=horizontal?start.Height:start.Height+(top?-d.Y:d.Y);
            if(ratio>0){
                double limit=Math.Min(maxW,maxH*ratio);
                width=Math.Clamp(vertical || (!horizontal && Math.Abs(d.Y)>Math.Abs(d.X))?height*ratio:width,
                    Math.Min(limit,min*Math.Max(1,ratio)),limit);
                height=width/ratio;
            }else{
                width=Math.Clamp(width,Math.Min(min,maxW),maxW);
                height=Math.Clamp(height,Math.Min(min,maxH),maxH);
            }
            crop=new Rect(vertical?start.X+(start.Width-width)/2:left?x-width:x,
                horizontal?start.Y+(start.Height-height)/2:top?y-height:y,width,height);
            Draw();
        };
        canvas.PreviewMouseWheel+=(_,e)=>{
            if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
            Zoom(Math.Pow(1.12,e.Delta/120d),e.GetPosition(canvas));e.Handled=true;
        };
        canvas.ManipulationStarting+=(_,e)=>{
            e.ManipulationContainer=canvas;
            e.Mode=ManipulationModes.Scale|ManipulationModes.Translate;
            e.Handled=true;
        };
        canvas.ManipulationDelta+=(_,e)=>{
            var delta=e.DeltaManipulation;
            Zoom(Math.Sqrt(delta.Scale.X*delta.Scale.Y),e.ManipulationOrigin);
            double drag=Portrait()?-1/displayScale:1;
            Move(crop,delta.Translation.X*drag,delta.Translation.Y*drag);e.Handled=true;
        };
        double span=0;
        IntPtr OnGesture(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
            if(msg!=0x119 || canvas.AreAnyTouchesOver)return IntPtr.Zero;
            var info=new GestureInfo{Size=(uint)Marshal.SizeOf<GestureInfo>()};
            if(!GetGestureInfo(lp,ref info) || info.Id!=3)return IntPtr.Zero;
            var pt=canvas.PointFromScreen(new Point(info.X,info.Y));
            if(!area.Contains(pt))return IntPtr.Zero;
            CloseGestureInfoHandle(lp);handled=true;
            double distance=info.Argument & 0xffffffff;
            if((info.Flags&1)!=0)span=0;
            if(span>0 && distance>0)Zoom(distance/span,pt);
            span=(info.Flags&4)!=0?0:distance;
            return IntPtr.Zero;
        }
        dialog.SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(dialog).Handle)?.AddHook(OnGesture);
        AddAction(actions,"Apply",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        AddAction(actions,"Reset",()=>{frames.SelectedIndex=0;crop=area;ratio=0;Draw();});
        AddAction(actions,"−",()=>Zoom(1/1.2)).ToolTip="Zoom out";
        AddAction(actions,"+",()=>Zoom(1.2)).ToolTip="Zoom in";
        if(Shape()=="Rectangle" && Math.Abs(crop.Width/crop.Height-9d/16)<.002)ratio=9d/16;
        FitRatio(crop);
        if(c.Kind=="Video"){
            double sample=PreviewTime>=c.At && PreviewTime<c.Until?c.Start+(PreviewTime-c.At)*c.Speed:c.Start;
            SetPicture(picture,c with{Start=sample},()=>{});
        }
        if(dialog.ShowDialog()!=true || !ReferenceEquals(c,Current))return;
        var next=box with{CropX=Math.Max(0,crop.X/w),CropY=Math.Max(0,crop.Y/h),CropW=Math.Min(1,crop.Width/w),CropH=Math.Min(1,crop.Height/h),
            Cover=Shape()!="Rectangle"};
        ModifyCurrent(c with{Box=next,Frame=null,Portrait=null,CircleCrop=Shape()=="Circle",FrameShape=Shape()=="Circle"?"Rectangle":Shape()});
    }
}

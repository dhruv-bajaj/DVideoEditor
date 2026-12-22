using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Luma;
public partial class Editor
{
    double gestureZoom=1;
    readonly DispatcherTimer scaleIdle=new(){Interval=TimeSpan.FromMilliseconds(240)};
    Clip? scaleClip;
    TransformSpec? scaleBox;
    readonly Dictionary<int,Point> contacts=new();
    double lastDistance;
    bool pinch;
    int scaleTarget;
    void SetupGestures(){
        scaleIdle.Tick+=(_,_)=>FinishScale();
        PreviewMouseDown+=(_,_)=>FinishScale();
        PreviewKeyDown+=(_,_)=>FinishScale();
        Deactivated+=(_,_)=>{contacts.Clear();pinch=false;padDistance=0;FinishScale();};
        Viewport.PreviewMouseWheel+=(_,e)=>{
            if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
            e.Handled=true;
            ScaleAt(e.GetPosition(this),Math.Pow(1.10,e.Delta/120d),false);
        };
        PreviewTouchDown+=(_,e)=>{
            var p=e.GetTouchPoint(this).Position;
            if(!Over(Viewport,p) && !Over(Rail,p))return;
            contacts[e.TouchDevice.Id]=p;
            if(contacts.Count==2){
                FinishScale();
                EndBox(false);
                if(Lane.IsMouseCaptured)Lane.ReleaseMouseCapture();
                pinch=true;scaleTarget=0;
                lastDistance=(contacts.Values.First()-contacts.Values.Last()).Length;
                e.Handled=true;
            }
        };
        PreviewTouchMove+=(_,e)=>{
            if(!contacts.ContainsKey(e.TouchDevice.Id))return;
            contacts[e.TouchDevice.Id]=e.GetTouchPoint(this).Position;
            if(!pinch)return;
            e.Handled=true;
            if(contacts.Count!=2)return;
            var a=contacts.Values.First();var b=contacts.Values.Last();
            double d=(a-b).Length;
            if(d>4 && lastDistance>4)ScaleAt(a+(b-a)*.5,d/lastDistance,true);
            lastDistance=d;
        };
        PreviewTouchUp+=(_,e)=>{
            contacts.Remove(e.TouchDevice.Id);
            if(!pinch)return;
            e.Handled=true;
            if(contacts.Count<2){pinch=false;FinishScale();}
        };
        SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(ZoomMessage);
        Closed+=(_,_)=>scaleIdle.Stop();
    }
    // Windows touchpads may send a native zoom gesture instead of Ctrl+wheel.
    [StructLayout(LayoutKind.Sequential)]
    struct GestureInfo {
        public uint Size,Flags,Id;
        public IntPtr Target;
        public short X,Y;
        public uint Instance,Sequence;
        public ulong Argument;
        public uint Extra;
    }
    [DllImport("user32.dll")]static extern bool GetGestureInfo(IntPtr input,ref GestureInfo info);
    [DllImport("user32.dll")]static extern bool CloseGestureInfoHandle(IntPtr input);
    double padDistance;
    IntPtr ZoomMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        // WM_MOUSEHWHEEL is not routed through WPF's vertical MouseWheel event.
        if(msg==0x20E && Workspace.IsEnabled && !pinch){
            long xy=lp.ToInt64();
            var point=PointFromScreen(new Point((short)xy,(short)(xy>>16)));
            if(Over(Rail,point) && Rail.ScrollableWidth>0){
                Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset+(short)(wp.ToInt64()>>16));
                handled=true;
            }
            return IntPtr.Zero;
        }
        if(msg!=0x119 || pinch || !Workspace.IsEnabled)return IntPtr.Zero;
        var info=new GestureInfo{Size=(uint)Marshal.SizeOf<GestureInfo>()};
        if(!GetGestureInfo(lp,ref info) || info.Id!=3)return IntPtr.Zero;
        var p=PointFromScreen(new Point(info.X,info.Y));
        if(!Over(Viewport,p) && !Over(Rail,p))return IntPtr.Zero;
        CloseGestureInfoHandle(lp);handled=true;
        double distance=info.Argument & 0xffffffff;
        if((info.Flags&1)!=0){FinishScale();padDistance=0;scaleTarget=0;}
        if(padDistance>0 && distance>0)ScaleAt(p,distance/padDistance,true);
        padDistance=distance;
        if((info.Flags&4)!=0){FinishScale();padDistance=0;}
        return IntPtr.Zero;
    }
    bool Over(FrameworkElement item,Point p)=>item.IsVisible && new Rect(item.RenderSize).Contains(TranslatePoint(p,item));
    static TransformSpec ScaledBox(TransformSpec b,double factor){
        double f=Math.Clamp(factor,1/Math.Min(b.W,b.H),8192/Math.Max(b.W,b.H));
        var center=CenterOf(b);
        return b with{X=center.X-b.W*f/2,Y=center.Y-b.H*f/2,W=b.W*f,H=b.H*f};
    }
    void ScaleAt(Point p,double factor,bool continuous){
        if(!Workspace.IsEnabled || !double.IsFinite(factor) || factor<=0 || factor==1)return;
        if(!continuous && scaleClip!=null && ReferenceEquals(scaleClip,Current))scaleTarget=1;
        else if(!continuous || scaleTarget==0){
            var local=TranslatePoint(p,Handles);
            scaleTarget=Over(Rail,p)?3:Over(Handles,p) && Index>=0 && HitLayer(local,true)==Index?1:2;
        }
        if(scaleTarget==3){
            zoomAnchor=Seconds(TranslatePoint(p,Lane).X);
            Zoom.Value+=Math.Log2(factor);zoomAnchor=null;return;
        }
        if(scaleTarget==2){
            double z=Math.Clamp(StageView.Width/projectWidth*factor,.05,5);
            gestureZoom=z;
            CanvasScale.ItemsSource=new[]{"Fit","25%","50%","75%","100%","150%","200%",z.ToString("0%")};
            CanvasScale.SelectedIndex=7;
            SizeStage();return;
        }
        if(Current is not Clip c || c.PositionLocked || Locked(c) || selection.Count!=1 || !VisibleBox(c))return;
        if(!ReferenceEquals(scaleClip,c)){
            FinishScale();Pause();scaleClip=c;scaleBox=c.Bounds(projectWidth,projectHeight);
        }
        scaleBox=ScaledBox(scaleBox!,factor);
        if(layers.TryGetValue(c.Track,out var layer) && layer.View!=null){
            Composition.Position(layer.View,scaleBox);
            proposal=scaleBox;Outline();proposal=null;
        }
        scaleIdle.Stop();if(!pinch)scaleIdle.Start();
    }
    void FinishScale(){
        scaleIdle.Stop();
        var c=scaleClip;var b=scaleBox;scaleClip=null;scaleBox=null;
        if(c!=null && ReferenceEquals(c,Current) && b!=null && b!=c.Box)ModifyCurrent(c with{Box=b});
    }
}

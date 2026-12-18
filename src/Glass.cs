using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

namespace AirLyrics
{
    // An ordinary composed HWND is required for Windows' backdrop. The lyric window
    // is a layered, click-through surface and deliberately stays separate.
    internal class GlassWindow : Window
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
        internal bool Acrylic { get; private set; }
        protected readonly bool Dark;
        protected readonly Grid Surface=new Grid();
        static bool UseDark()
        {
            try {
                return (int)Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0;
            } catch {return false;}
        }

        protected GlassWindow(bool? theme=null)
        {
            Dark=theme??UseDark();
            WindowStyle=WindowStyle.None; AllowsTransparency=false;
            ResizeMode=ResizeMode.NoResize; ShowInTaskbar=false;
            ShowActivated=true; Topmost=true;
            WindowStartupLocation=WindowStartupLocation.Manual;
            SizeToContent=SizeToContent.Height;
            Background=Brushes.Transparent;
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
            FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Yu Gothic UI");
            Content=Surface;
            WindowChrome.SetWindowChrome(this,new WindowChrome{
                GlassFrameThickness=WindowChrome.GlassFrameCompleteThickness,
                CaptionHeight=0,ResizeBorderThickness=new Thickness(0),UseAeroCaptionButtons=false
            });
            Tint(true);
            SourceInitialized+=(s,e)=>{
                var h=new WindowInteropHelper(this).Handle;
                try {
                    var src=HwndSource.FromHwnd(h);
                    src.CompositionTarget.BackgroundColor=Colors.Transparent;
                    int dark=Dark?1:0, round=2, noBorder=-2, transient=3;
                    DwmSetWindowAttribute(h,20,ref dark,4);
                    DwmSetWindowAttribute(h,33,ref round,4);
                    DwmSetWindowAttribute(h,34,ref noBorder,4);
                    Acrylic=!SystemParameters.HighContrast &&
                        DwmSetWindowAttribute(h,38,ref transient,4)==0 &&
                        DwmGetWindowAttribute(h,38,out var value,4)==0 && value==transient;
                } catch(EntryPointNotFoundException){} catch(DllNotFoundException){}
                Tint(Acrylic);
            };
        }
        void Tint(bool glass)
        {
            Color C(string dark,string light)=>(Color)ColorConverter.ConvertFromString(Dark?dark:light);
            var tint=glass
                ? new LinearGradientBrush(C("#4A323654","#46D2E3FF"),C("#321F1C2D","#2EECDDF5"),73)
                : new LinearGradientBrush(C("#FF2A2D37","#FFF3F5FC"),C("#FF212229","#FFE5E9F3"),73);
            Surface.Background=tint;
        }
        internal void OpenAt(Drawing.Point mouse)
        {
            var screen=Forms.Screen.FromPoint(mouse).WorkingArea;
            var h=new WindowInteropHelper(this).EnsureHandle();
            var scale=HwndSource.FromHwnd(h).CompositionTarget.TransformFromDevice;
            var a=scale.Transform(new Point(screen.Left,screen.Top));
            var b=scale.Transform(new Point(screen.Right,screen.Bottom));
            var pointer=scale.Transform(new Point(mouse.X,mouse.Y));
            MaxHeight=b.Y-a.Y-14;
            Width=Math.Min(Width,b.X-a.X-14);
            Surface.Measure(new Size(Width,MaxHeight));
            double height=Math.Min(MaxHeight,Surface.DesiredSize.Height);
            double x=pointer.X+7;
            if(x+Width>b.X-7)x=pointer.X-Width-7;
            Left=Math.Max(a.X+7,Math.Min(x,b.X-Width-7));
            double y=pointer.Y+height+8<b.Y ? pointer.Y+3:pointer.Y-height-6;
            Top=Math.Max(a.Y+7,Math.Min(y,b.Y-height-7));
            Show();Activate();
            if(Top+ActualHeight>b.Y-6)Top=Math.Max(a.Y+7,b.Y-ActualHeight-6);
        }
    }

    // Use the same geometry for hit testing, clicks, dragging and keyboard steps.
    internal sealed class Fader : Slider
    {
        readonly Brush track,fill;
        static readonly Pen Outline=new Pen(Caption.Ink("#23000000"),.8);
        static readonly Brush Shadow=Caption.Ink("#20000000");
        public Fader(double low,double high,double step,double value,Brush inactive,Brush accent)
        {
            Height=30;Minimum=low; Maximum=high;TickFrequency=step;
            SmallChange=step;LargeChange=step*2;IsSnapToTickEnabled=true;
            track=inactive;fill=accent;
            Cursor=Cursors.Hand;Value=value;
            Template=new ControlTemplate(typeof(Slider));
            Focusable=true;
        }
        protected override void OnValueChanged(double oldValue,double newValue)
        {
            base.OnValueChanged(oldValue,newValue);InvalidateVisual();
        }
        void At(double x) {
            double f=Math.Max(0,Math.Min(1,(x-8)/Math.Max(1,ActualWidth-16)));
            Value=Minimum+Math.Round(f*(Maximum-Minimum)/TickFrequency)*TickFrequency;
        }
        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        { Focus();CaptureMouse();At(e.GetPosition(this).X);e.Handled=true; }
        protected override void OnPreviewMouseMove(MouseEventArgs e)
        { if(IsMouseCaptured && e.LeftButton==MouseButtonState.Pressed) { At(e.GetPosition(this).X);e.Handled=true; } }
        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        { if(IsMouseCaptured) {At(e.GetPosition(this).X);ReleaseMouseCapture();e.Handled=true;} }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            switch(e.Key){
                case Key.Home:Value=Minimum;break;
                case Key.End:Value=Maximum;break;
                case Key.Left:case Key.Down:Value-=SmallChange;break;
                case Key.Right:case Key.Up:Value+=SmallChange;break;
                default:base.OnPreviewKeyDown(e);return;
            }
            e.Handled=true;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double y=ActualHeight*.5, width=Math.Max(1,ActualWidth-16);
            double x=8+(Value-Minimum)/(Maximum-Minimum)*width;
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            dc.DrawRoundedRectangle(track,null,new Rect(6,y-2,width+4,4),2,2);
            dc.DrawRoundedRectangle(fill,null,new Rect(6,y-2,x-6,4),2,2);
            dc.DrawEllipse(Shadow,null,new Point(x,y+1.3),8.4,8.4);
            dc.DrawEllipse(Brushes.White,Outline,new Point(x,y),8,8);
        }
    }
}

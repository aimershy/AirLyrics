using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        const int NativeTopmost=0x8;
        const uint PreviousWindow=3,OwnerWindow=4;
        const uint NoSize=1,NoMove=2,NoActivate=0x10,NoOwnerOrder=0x200;
        const uint RaiseOnly=NoSize|NoMove|NoActivate|NoOwnerOrder;
        static readonly IntPtr AboveAll=new IntPtr(-1);
        [StructLayout(LayoutKind.Sequential)]
        struct WindowRect { public int Left,Top,Right,Bottom; }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int hgt,uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint direction);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out WindowRect rect);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern int GetClassName(IntPtr h,StringBuilder text,int count);
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out int cloaked,int size);

        static bool Covers(IntPtr other,Rect ink)
        {
            if(!IsWindowVisible(other) || IsIconic(other) || !GetWindowRect(other,out var r) ||
                r.Left>=ink.Right || r.Right<=ink.Left || r.Top>=ink.Bottom || r.Bottom<=ink.Top)return false;
            const int Cloaked=14;
            if(DwmGetWindowAttribute(other,Cloaked,out var hidden,4)==0 && hidden!=0)return false;
            var name=new StringBuilder(128);
            GetClassName(other,name,name.Capacity);
            switch(name.ToString()) {
                case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd":
                case "#32768": case "tooltips_class32": case "SysShadow":
                    return false;
                default: return true;
            }
        }

        bool LyricsCovered()
        {
            var bounds=caption.InkBounds;
            if(bounds.IsEmpty || !caption.IsVisible)return false;
            var ink=new Rect(caption.PointToScreen(bounds.TopLeft),caption.PointToScreen(bounds.BottomRight));
            // Only inspect windows above ours. Bound the walk in case handles
            // disappear or the order changes while another app is opening.
            IntPtr other=hwnd;
            for(int i=0;i<64;i++) {
                other=GetWindow(other,PreviousWindow);
                if(other==IntPtr.Zero || other==hwnd)break;
                if(GetWindow(other,OwnerWindow)!=hwnd && Covers(other,ink))return true;
            }
            return false;
        }

        // WPF Topmost can remain true after a native demotion. Even a topmost
        // HWND can end up behind a later floating window. Never activate, move,
        // resize, or show the overlay here, and leave menus and dialogs alone.
        void EnsureLayer(bool refresh=false)
        {
            if(closing || hwnd==IntPtr.Zero || !IsVisible || dragging || menu?.IsVisible==true ||
                !IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd) || IsIconic(hwnd))return;
            if(refresh || (GetStyle(hwnd,EXSTYLE)&NativeTopmost)==0 || LyricsCovered())
                SetWindowPos(hwnd,AboveAll,0,0,0,0,RaiseOnly);
        }
    }
}

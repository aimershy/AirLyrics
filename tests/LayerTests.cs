using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        // Run only in the transparent live test instance, never on user windows.
        async Task TestLayer()
        {
            if(!ephemeral || Opacity!=0)throw new Exception("Layer test requires the hidden test instance");
            void Check(bool ok,string label) {
                if(!ok)throw new Exception("Layer test: "+label);
            }
            bool Raised()=>(GetStyle(hwnd,EXSTYLE)&NativeTopmost)!=0;
            void Demote() {
                Check(SetWindowPos(hwnd,new IntPtr(-2),0,0,0,0,RaiseOnly) && !Raised(),"simulate a native demotion");
            }
            bool Ahead(IntPtr target,IntPtr reference) {
                for(int i=0;i<128 && reference!=IntPtr.Zero;i++) {
                    reference=GetWindow(reference,PreviousWindow);
                    if(reference==target)return true;
                }
                return false;
            }
            Top=SystemParameters.WorkArea.Top+64;
            UpdateLayout();
            var before=GetForegroundWindow();
            GetWindowRect(hwnd,out var rect);
            Demote();
            await Task.Delay(750);
            Check(Raised() && GetForegroundWindow()!=hwnd,"recover after losing native topmost");
            Check((GetStyle(hwnd,EXSTYLE)&Transparent)!=0,"preserve click-through");
            GetWindowRect(hwnd,out var after);
            Check(rect.Equals(after),"no resizing or repositioning");

            var cover=new Window { ShowInTaskbar=false,ShowActivated=false,Topmost=true,
                WindowStyle=WindowStyle.None,AllowsTransparency=true,Opacity=0,
                Width=100,Height=64,Left=Left+ActualWidth*.5-50,Top=Top+46+caption.InkBounds.Top-50 };
            try {
                cover.Show();
                var above=new WindowInteropHelper(cover).Handle;
                Check(SetWindowPos(above,AboveAll,0,0,0,0,RaiseOnly) && Raised() &&
                    Ahead(above,hwnd) && LyricsCovered(),"reproduce another topmost window covering the top of the first line");
                await Task.Delay(750);
                Check(Ahead(hwnd,above) && Raised(),"return above a competing floating window");
                Check((GetStyle(hwnd,EXSTYLE)&Transparent)!=0,"still locked after reordering");
            }
            finally {cover.Close();}

            menu=new GlassMenu(this){ShowActivated=false,Opacity=0,Left=Left,Top=Top};
            try {
                menu.Show();
                Demote();
                await Task.Delay(600);
                Check(!Raised() && menu.IsVisible,"do not cover the settings menu");
            }
            finally {menu.Close();menu=null;}
            await Task.Delay(650);
            Check(Raised(),"resume when the menu closes");
            Hide();
            Demote();
            await Task.Delay(650);
            Check(!IsWindowVisible(hwnd) && !Raised(),"stay hidden in the tray");
            Restore();
            Check(Raised() && IsWindowVisible(hwnd),"immediately restore native topmost");
            Check(GetForegroundWindow()!=hwnd,"do not take focus");
            Console.WriteLine("PASS native Z order, overlapping windows, preserved geometry, click-through, menu and tray. Same foreground="+
                (GetForegroundWindow()==before));
        }
    }
}

using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;

namespace AirLyrics
{
    // Use the Windows UI Automation 2 COM client. The older managed UIA client
    // automatically focuses a toggle, which can interrupt typing in another app.
    internal sealed class ApplePanel : IApplePanel
    {
        readonly IClient client;
        readonly IWalker walker;
        readonly IElement root,lyrics,queue;
        readonly int pid;
        readonly IntPtr window;
        readonly CancellationToken token;
        readonly Stopwatch lifetime=Stopwatch.StartNew();
        const int ProcessId=30002, ControlType=30003, IsEnabled=30010, AutomationId=30011, TogglePattern=10015;
        const int Button=50000,ListItem=50007,List=50008,Tree=50023,TreeItem=50024,DataGrid=50028,DataItem=50029;
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);

        public bool Responsive=>GetWindowThreadProcessId(window,out int owner)!=0 && owner==pid && !IsHungAppWindow(window);
        internal ApplePanel(Process process,CancellationToken cancellation)
        {
            pid=process.Id;
            token=cancellation;
            window=process.MainWindowHandle;
            if(!Responsive || token.IsCancellationRequested)return;
            client=(IClient)new AutomationClient();
            client.SetAutoSetFocus(0);
            if(client.GetAutoSetFocus()!=0)throw new InvalidOperationException();
            client.SetConnectionTimeout(450);
            client.SetTransactionTimeout(500);
            walker=client.RawWalker();
            root=client.ElementFromHandle(window);
            var bar=Locate("TransportBar");
            if(bar==null)return;
            foreach(var child in Walk(bar,true,0)) {
                var id=child.GetCurrentPropertyValue(AutomationId) as string;
                if(id=="LyricsToggleButton")lyrics=child;
                if(id=="PlayQueueToggleButton")queue=child;
                if(lyrics!=null && queue!=null)break;
            }
        }

        // Never issue a recursive UIA search. WinUI can get stuck inside a single
        // server-side search through repeated list items. Navigate one edge at a
        // time, pruning the library and bounding every walk on the client side.
        int remaining=320;
        IEnumerable<IElement> Walk(IElement parent,bool skipLists,int depth)
        {
            if(depth>=20 || !CanWalk())yield break;
            var item=walker.FirstChild(parent);
            for(int n=0;n<48 && item!=null && CanWalk();n++) {
                remaining--;
                if(item.GetCurrentPropertyValue(ProcessId) is int owner && owner==pid) {
                    yield return item;
                    if(!CanWalk())yield break;
                    int type=item.GetCurrentPropertyValue(ControlType) is int t ? t : 0;
                    if(type!=Button && (!skipLists || (type!=List && type!=ListItem && type!=Tree &&
                        type!=TreeItem && type!=DataGrid && type!=DataItem)))
                        foreach(var nested in Walk(item,skipLists,depth+1))yield return nested;
                }
                if(!CanWalk())yield break;
                item=walker.NextSibling(item);
            }
        }
        bool CanWalk()=>remaining>0 && !token.IsCancellationRequested && lifetime.ElapsedMilliseconds<2300 && Responsive;
        IElement Locate(string id)
        {
            foreach(var item in Walk(root,true,0))
                if(item.GetCurrentPropertyValue(AutomationId) as string==id)return item;
            return null;
        }
        static IToggle Pattern(IElement element) => (IToggle)element?.GetCurrentPattern(TogglePattern);
        public bool Available => CanWalk() && lyrics?.GetCurrentPropertyValue(IsEnabled) is true;
        public int LyricsState => Responsive ? Pattern(lyrics)?.State() ?? -1 : -1;
        public int QueueState => Responsive ? Pattern(queue)?.State() ?? -1 : -1;
        public string[] Cues()
        {
            var viewer=Locate("TimeBasedLyrics");
            if(viewer==null)return Array.Empty<string>();
            var rows=new List<string>();
            foreach(var item in Walk(viewer,false,0)) {
                if(item.GetCurrentPropertyValue(ControlType) is int type && type==Button &&
                   item.GetCurrentPropertyValue(30005) is string text && text.Length<=512)rows.Add(text);
                if(rows.Count>=16)break;
            }
            return rows.ToArray();
        }
        public void ToggleLyrics(){if(Responsive)Pattern(lyrics).Toggle();}
        public void ToggleQueue(){if(Responsive)Pattern(queue).Toggle();}

        // Partial projections of UIAutomationClient.h. Unused slots preserve the
        // IUnknown vtable layout; no extra runtime DLLs need to be distributed.
        [ComImport,Guid("e22ad333-b25f-460c-83d0-0581107395c9")]
        class AutomationClient {}
        [ComImport,Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            void Skip0(); void Skip1(); void Skip2();
            IElement ElementFromHandle(IntPtr window);
            void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9();
            void Skip10(); void Skip11(); void Skip12(); IWalker RawWalker(); void Skip14();
            void Skip15(); void Skip16(); void Skip17(); void Skip18(); void Skip19();
            void Skip20();
            void Skip21(); void Skip22(); void Skip23(); void Skip24();
            void Skip25(); void Skip26(); void Skip27(); void Skip28(); void Skip29();
            void Skip30(); void Skip31(); void Skip32(); void Skip33(); void Skip34();
            void Skip35(); void Skip36(); void Skip37(); void Skip38(); void Skip39();
            void Skip40(); void Skip41(); void Skip42(); void Skip43(); void Skip44();
            void Skip45(); void Skip46(); void Skip47(); void Skip48(); void Skip49();
            void Skip50(); void Skip51(); void Skip52(); void Skip53(); void Skip54();
            int GetAutoSetFocus();
            void SetAutoSetFocus(int value);
            uint GetConnectionTimeout();
            void SetConnectionTimeout(uint ms);
            uint GetTransactionTimeout();
            void SetTransactionTimeout(uint ms);
        }
        [ComImport,Guid("4042c624-389c-4afc-a630-9df854a541fc"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IWalker
        {
            void Skip0(); IElement FirstChild(IElement parent);
            void Skip2(); IElement NextSibling(IElement item);
        }
        [ComImport,Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IElement
        {
            void Skip0(); void Skip1();
            void Skip2(); void Skip3();
            void Skip4(); void Skip5(); void Skip6();
            [return:MarshalAs(UnmanagedType.Struct)]object GetCurrentPropertyValue(int property);
            void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12();
            [return:MarshalAs(UnmanagedType.IUnknown)]object GetCurrentPattern(int pattern);
        }
        [ComImport,Guid("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IToggle
        {
            void Toggle();
            int State();
        }
    }
}

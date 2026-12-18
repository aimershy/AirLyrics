using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AirLyrics
{
    // Use the Windows UI Automation 2 COM client. The older managed UIA client
    // automatically focuses a toggle, which can interrupt typing in another app.
    internal sealed class ApplePanel : IApplePanel
    {
        readonly IClient client;
        readonly IElement root;
        readonly int pid;
        readonly IElement lyrics,queue;
        const int Descendants=4, ProcessId=30002, IsEnabled=30010, AutomationId=30011, TogglePattern=10015;

        internal ApplePanel(Process process)
        {
            pid=process.Id;
            client=(IClient)new AutomationClient();
            client.SetAutoSetFocus(0);
            if(client.GetAutoSetFocus()!=0)throw new InvalidOperationException();
            client.SetConnectionTimeout(750);
            client.SetTransactionTimeout(900);
            root=client.ElementFromHandle(process.MainWindowHandle);
            IElement bar=Find(root,"TransportBar");
            lyrics=Find(bar,"LyricsToggleButton");
            queue=Find(bar,"PlayQueueToggleButton");
        }
        IElement Find(IElement scope,string id)
        {
            var element=scope?.FindFirst(Descendants,client.CreatePropertyCondition(AutomationId,id));
            return element?.GetCurrentPropertyValue(ProcessId) is int idFound && idFound==pid ? element : null;
        }
        static IToggle Pattern(IElement element) => (IToggle)element?.GetCurrentPattern(TogglePattern);
        public bool Available => lyrics?.GetCurrentPropertyValue(IsEnabled) is true;
        public int LyricsState => Pattern(lyrics)?.State() ?? -1;
        public int QueueState => Pattern(queue)?.State() ?? -1;
        public string[] Cues()
        {
            var viewer=Find(root,"TimeBasedLyrics");
            if(viewer==null)return Array.Empty<string>();
            const int ControlType=30003,Button=50000,Name=30005;
            var rows=viewer.FindAll(Descendants,client.CreatePropertyCondition(ControlType,Button));
            int length=rows?.Length()??0;
            int count=Math.Min(16,length);
            var result=new string[count];
            for(int i=0;i<count;i++) {
                var row=rows.GetElement(i*length/count);
                if(row?.GetCurrentPropertyValue(Name) is string text && text.Length<=512)
                    result[i]=text;
            }
            return result;
        }
        public void ToggleLyrics()=>Pattern(lyrics).Toggle();
        public void ToggleQueue()=>Pattern(queue).Toggle();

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
            void Skip10(); void Skip11(); void Skip12(); void Skip13(); void Skip14();
            void Skip15(); void Skip16(); void Skip17(); void Skip18(); void Skip19();
            ICondition CreatePropertyCondition(int property,[MarshalAs(UnmanagedType.Struct)]object value);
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
        [ComImport,Guid("352ffba8-0973-437c-a61f-f64cafd81df9"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICondition {}
        [ComImport,Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IElement
        {
            void Skip0(); void Skip1();
            IElement FindFirst(int scope,ICondition condition);
            IElements FindAll(int scope,ICondition condition);
            void Skip4(); void Skip5(); void Skip6();
            [return:MarshalAs(UnmanagedType.Struct)]object GetCurrentPropertyValue(int property);
            void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12();
            [return:MarshalAs(UnmanagedType.IUnknown)]object GetCurrentPattern(int pattern);
        }
        [ComImport,Guid("14314595-b4bc-4055-95f2-58f2e42c9855"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IElements
        {
            int Length();
            IElement GetElement(int index);
        }
        [ComImport,Guid("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IToggle
        {
            void Toggle();
            int State();
        }
    }
}

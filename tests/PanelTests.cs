using System;
using System.Threading;

namespace AirLyrics
{
    internal static class PanelTests
    {
        sealed class Panel : IApplePanel
        {
            public bool Available {get;set;}=true;
            public int LyricsState {get;set;}
            public int QueueState {get;set;}
            public bool Responsive {get;set;}=true;
            public int Changes,Reads;
            public Action OnOpen;
            public void ToggleLyrics() {
                Changes++;LyricsState=1-LyricsState;
                QueueState=0;
                if(LyricsState==1)OnOpen?.Invoke();
            }
            public void ToggleQueue() {Changes++;QueueState=1-QueueState;LyricsState=0;}
            public string[] Cues(){Reads++;return new[]{"first","second","third"};}
        }
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception("Apple panel: "+label);
        }
        public static void Run()
        {
            var match=new MatchResult(new Lyrics(),"Apple Music");
            MatchResult Read(Panel p)=>AppleLoader.Read(p,rows=>match,CancellationToken.None,0);
            var open=new Panel{LyricsState=1};
            Check(Read(open)==match && open.Changes==0 && open.LyricsState==1,"manual panel preserved");
            var closed=new Panel();
            Check(Read(closed)==match && closed.Changes==2 && closed.LyricsState==0,"temporary panel");
            var late=new Panel{QueueState=1};
            MatchResult Retry()=>AppleLoader.Read(late,rows=>match,CancellationToken.None,0,false);
            Check(Retry()==null && late.Changes==0 && late.QueueState==1,"no reopening during retry");
            late.LyricsState=1;late.QueueState=0;
            Check(Retry()==match && late.Changes==0,"read late lyrics without changing the sidebar");
            var queue=new Panel{QueueState=1};
            Check(Read(queue)==match && queue.Changes==2 && queue.QueueState==1 && queue.LyricsState==0,"restore queue");
            var disabled=new Panel{Available=false};
            Check(Read(disabled)==null && disabled.Changes==0,"disabled");
            var unknown=new Panel{QueueState=-1};
            Check(Read(unknown)==null && unknown.Changes==0 && Read(null)==null,"no guessing");
            var user=new Panel();
            AppleLoader.Read(user,rows=>{user.ToggleQueue();return null;},CancellationToken.None,0);
            Check(user.Changes==2 && user.QueueState==1,"respect manual change");
            var hung=new Panel{Responsive=false};
            Check(Read(hung)==null && hung.Changes==0 && hung.Reads==0,"never touch hung windows");
            var slow=new Panel{LyricsState=1};
            Check(AppleLoader.Read(slow,rows=>null,CancellationToken.None,800)==null &&
                  slow.Reads==1 && slow.Changes==0,"only one bounded sample");
            var timeout=new Panel();
            Check(AppleLoader.Read(timeout,rows=>null,CancellationToken.None,0)==null &&
                timeout.LyricsState==0 && timeout.Changes==2,"close on timeout");
            using var cts=new CancellationTokenSource();
            var skip=new Panel{OnOpen=cts.Cancel};
            bool cancelled=false;
            try {AppleLoader.Read(skip,rows=>match,cts.Token,0);}
            catch(OperationCanceledException){cancelled=true;}
            Check(cancelled && skip.Changes==2 && skip.LyricsState==0,"restore on rapid skip");
            var skipped=new Panel();
            Check(AppleLoader.Read(skipped,rows=>match,cts.Token,0)==null && skipped.Changes==0,"skip before opening");
            var fault=new Panel();
            try {AppleLoader.Read(fault,rows=>throw new InvalidOperationException(),CancellationToken.None,0);}
            catch(InvalidOperationException){}
            Check(fault.LyricsState==0 && fault.Changes==2,"close on failed lookup");
            Console.WriteLine("PASS Apple panel restoration, existing panel, queue, rapid skips, cancellation, unavailable controls and errors");
        }
    }
}

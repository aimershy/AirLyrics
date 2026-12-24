using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace AirLyrics
{
    internal interface IApplePanel
    {
        bool Available {get;}
        bool Responsive {get;}
        int LyricsState {get;}
        int QueueState {get;}
        void ToggleLyrics();
        void ToggleQueue();
        string[] Cues();
    }

    internal sealed class AppleLoader
    {
        int busy;
        volatile bool suspended;
        const int Off=0,On=1;

        static IApplePanel Connect(CancellationToken token)
        {
            foreach(var process in Process.GetProcessesByName("AppleMusic")) {
                using(process) {
                    if(!PlayerLifetime.IsPlayer(process) || process.MainWindowHandle==IntPtr.Zero)continue;
                    return new ApplePanel(process,token);
                }
            }
            return null;
        }

        // Never queue panel visits. If a native provider stops responding, stop
        // using it for this run and let lyrics continue without waiting for COM.
        internal async Task<MatchResult> Load(Track expected,Sources sources,CancellationToken cancellation,
            string previousId=null)
        {
            if(suspended || cancellation.IsCancellationRequested || Interlocked.Exchange(ref busy,1)!=0)return null;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var token=deadline.Token;
            var done=new TaskCompletionSource<MatchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker=new Thread(()=>{
                MatchResult match=null;
                try {
                    using var player=new Playback();
                    bool StillCurrent() {
                        if(token.IsCancellationRequested)return false;
                        var read=player.ReadFresh();
                        return read.Wait(700,token) && expected.SameRecording(read.Result) &&
                            read.Result.Playing && !token.IsCancellationRequested;
                    }
                    if(StillCurrent()) {
                        var panel=Connect(token);
                        match=Read(panel,rows=>sources.MatchPanel(expected,rows,token,previousId),token);
                        if(panel!=null && !panel.Responsive)suspended=true;
                        if(match!=null && StillCurrent())sources.RememberApple(expected,match);
                        else match=null;
                    }
                } catch(OperationCanceledException) { match=null; }
                catch { match=null; suspended=true; }
                finally {Interlocked.Exchange(ref busy,0);done.TrySetResult(match);}
            }) {Name="Apple Music lyric panel",IsBackground=true};
            try {
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            } catch {Interlocked.Exchange(ref busy,0);throw;}
            var timer=Task.Delay(3300,token);
            var winner=await Task.WhenAny(done.Task,timer).ConfigureAwait(false);
            if(winner!=done.Task && !cancellation.IsCancellationRequested)suspended=true;
            deadline.Cancel();
            return winner==done.Task && !cancellation.IsCancellationRequested ? done.Task.Result : null;
        }

        // Only undo our own transition. Leave an already-open panel alone, and
        // honor manual changes made while waiting for the cache to be populated.
        internal static MatchResult Read(IApplePanel panel,Func<string[],MatchResult> match,
            CancellationToken token,int budgetMs=2000,bool allowOpen=true)
        {
            if(panel==null || token.IsCancellationRequested || !panel.Responsive || !panel.Available)return null;
            int initial=panel.LyricsState,queue=panel.QueueState;
            if(initial!=On && (!allowOpen || initial!=Off || (queue!=Off && queue!=On)))return null;
            bool opened=false,observed=false;
            var timer=Stopwatch.StartNew();
            try {
                if(initial==Off) {
                    token.ThrowIfCancellationRequested();
                    if(panel.LyricsState!=Off || panel.QueueState!=queue)return null;
                    opened=true;
                    panel.ToggleLyrics();
                }
                do {
                    token.ThrowIfCancellationRequested();
                    if(!panel.Responsive)return null;
                    if(panel.LyricsState==On) {
                        observed=true;
                        // Give the player time to populate the panel. Sample it
                        // only once, even if no matching timed file is present.
                        if(opened && budgetMs>0)token.WaitHandle.WaitOne(Math.Min(budgetMs,600));
                        token.ThrowIfCancellationRequested();
                        if(!panel.Responsive || panel.LyricsState!=On)return null;
                        var cues=panel.Cues();
                        return cues.Length>0 ? match(cues) : null;
                    }
                    if(!opened || timer.ElapsedMilliseconds>=budgetMs)break;
                    Thread.Sleep(125);
                } while(timer.ElapsedMilliseconds<budgetMs);
                return null;
            } finally {
                if(opened && panel.Responsive) {
                    try {
                        // Toggle is asynchronous on some WinUI versions.
                        for(int i=0;!observed && panel.LyricsState==Off && i<6;i++)Thread.Sleep(40);
                        if(panel.LyricsState==On) {
                            int current=panel.QueueState;
                            if(queue==On && current==Off)panel.ToggleQueue();
                            else if(current==queue)panel.ToggleLyrics();
                        }
                    } catch { /* The player may have closed or replaced the window. */ }
                }
            }
        }
    }
}

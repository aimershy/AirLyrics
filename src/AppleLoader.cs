using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace AirLyrics
{
    internal interface IApplePanel
    {
        bool Available {get;}
        int LyricsState {get;}
        int QueueState {get;}
        void ToggleLyrics();
        void ToggleQueue();
        string[] Cues();
    }

    internal sealed class AppleLoader
    {
        readonly SemaphoreSlim serial=new SemaphoreSlim(1,1);
        const int Off=0,On=1;

        static IApplePanel Connect()
        {
            foreach(var process in Process.GetProcessesByName("AppleMusic")) {
                using(process) {
                    if(!PlayerLifetime.IsPlayer(process) || process.MainWindowHandle==IntPtr.Zero)continue;
                    return new ApplePanel(process);
                }
            }
            return null;
        }

        // Keep UI Automation calls off WPF's dispatcher. A short-lived MTA
        // worker may finish restoring the panel even when the overlay exits.
        internal async Task<MatchResult> Load(Track expected,Sources sources,CancellationToken token,
            bool allowOpen=true,string previousId=null)
        {
            await serial.WaitAsync(token).ConfigureAwait(false);
            try {
                var done=new TaskCompletionSource<MatchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                var worker=new Thread(()=>{
                    MatchResult match=null;
                    try {
                        var player=new Playback();
                        bool StillCurrent() {
                            if(token.IsCancellationRequested)return false;
                            var read=player.Read();
                            return read.Wait(700,token) && expected.SameRecording(read.Result) && !token.IsCancellationRequested;
                        }
                        if(StillCurrent()) {
                            match=Read(Connect(),rows=>sources.MatchPanel(expected,rows,token,previousId),
                                token,allowOpen?2000:0,allowOpen);
                            if(match!=null && StillCurrent())sources.RememberApple(expected,match);
                            else match=null;
                        }
                    } catch { match=null; /* The normal cache and online fallback can still run. */ }
                    finally {done.TrySetResult(match);}
                }) {Name="Apple Music lyric panel"};
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
                return await done.Task.ConfigureAwait(false);
            } finally {serial.Release();}
        }

        // Only undo our own transition. Leave an already-open panel alone, and
        // honor manual changes made while waiting for the cache to be populated.
        internal static MatchResult Read(IApplePanel panel,Func<string[],MatchResult> match,
            CancellationToken token,int budgetMs=2000,bool allowOpen=true)
        {
            if(panel==null || token.IsCancellationRequested || !panel.Available)return null;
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
                    if(panel.LyricsState==On) {
                        observed=true;
                        var cues=panel.Cues();
                        if(cues.Length>0) {
                            var found=match(cues);
                            if(found!=null)return found;
                        }
                    } else if(observed || !opened)break;
                    if(timer.ElapsedMilliseconds>=budgetMs)break;
                    Thread.Sleep(115);
                } while(timer.ElapsedMilliseconds<budgetMs);
                return null;
            } finally {
                if(opened) {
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

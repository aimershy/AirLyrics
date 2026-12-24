using System;

namespace AirLyrics
{
    // All time, queue transitions, transport acknowledgements and cache reads
    // are synthetic. Nothing here opens a media session or a cache directory.
    internal static class RetryQueueTests
    {
        const long Session=41;
        static readonly DateTimeOffset Epoch=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);

        static void Check(bool ok,string reason) {
            if(!ok)throw new Exception("Retry queue: "+reason);
        }

        static Track Song(string title,double now=0,double position=8)=>new Track {
            Title=title,Artist="Test artist",Album="Test release",Duration=210,Position=position,
            Playing=true,CanPrevious=true,CanSkip=true,CanPause=true,SessionId=Session,
            SessionRevision=3,MediaRevision=7,ReadAt=100+now,Updated=Epoch.AddSeconds(now)
        };

        static BatchMiss[] Targets(params string[] titles) =>
            Array.ConvertAll(titles,title=>new BatchMiss(Song(title)));

        static BatchRoute Route() {
            var route=new BatchRoute(Session);
            foreach(var title in new[]{"A","B","C","D","E","F"})route.Record(Song(title));
            return route;
        }

        static QueueBatch Retry(string from,params string[] targets) =>
            new QueueBatch(Song(from),0,retry:Targets(targets),route:Route());

        // A null result denotes a transit track. It must never trigger a cache
        // check or be counted, even on the return trip over a failed target.
        static void Visit(QueueBatch run,ref double now,string title,BatchAction expected,SavedLyrics? result=null)
        {
            if(run.Stage==BatchStage.AwaitingTrack) {
                now++;
                Check(run.Observe(Song(title,now),now)==BatchAction.None,"arrival cannot issue another command");
            }
            Check(run.Stage==BatchStage.Waiting && run.Passing==!result.HasValue && !run.FinalCheck,
                "expected route position "+title);
            int attempts=run.Attempts,count=run.Count;
            int seconds=!result.HasValue ? 2 : result==SavedLyrics.Word ? 3 : 21;
            for(int i=1;i<=seconds;i++) {
                now++;
                var action=run.Observe(Song(title,now),now);
                if(i==seconds) {
                    Check(action==expected,"unexpected action at "+title);
                    break;
                }
                if(action==BatchAction.Check) {
                    Check(result.HasValue && run.FinalCheck==(i==20),"unexpected cache read at "+title);
                    run.Checked(run.Index,now+.01,result.Value);
                } else Check(action==BatchAction.None && run.Active,"premature move or stop at "+title);
            }
            Check(run.Attempts==attempts+(result.HasValue?1:0) &&
                run.Count==count+(result.HasValue && result.Value!=SavedLyrics.None?1:0),"count once at "+title);
            if(expected==BatchAction.None) {
                Check(!run.Active && run.Stage==BatchStage.Retried,"stop on the last target");
                return;
            }
            Check(run.GoingBack==(expected==BatchAction.Previous) &&
                run.Observe(Song(title,now+.1),now+.1)==BatchAction.None,"one outstanding move at "+title);
            run.CommandFinished(true,now+.2);
            Check(run.Stage==BatchStage.AwaitingTrack,"wait for the requested neighbor");
        }

        static void Routes()
        {
            double now=0;
            var run=Retry("F","A","C","E");
            Check(run.Retry && run.Total==3 && run.AutoSkip && run.Missed.Count==3,"one reverse run");
            Visit(run,ref now,"F",BatchAction.Previous);
            Visit(run,ref now,"E",BatchAction.Previous,SavedLyrics.None);
            Visit(run,ref now,"D",BatchAction.Previous);
            Visit(run,ref now,"C",BatchAction.Previous,SavedLyrics.Line);
            Visit(run,ref now,"B",BatchAction.Previous);
            Visit(run,ref now,"A",BatchAction.None,SavedLyrics.Word);
            Check(run.Attempts==3 && run.Count==2 && run.Missed.Count==1 && run.Missed[0].Title=="E",
                "continue after a final miss without losing it");

            now=0;
            run=Retry("A","B","D");
            Visit(run,ref now,"A",BatchAction.Next);
            Visit(run,ref now,"B",BatchAction.Next,SavedLyrics.Word);
            Visit(run,ref now,"C",BatchAction.Next);
            Visit(run,ref now,"D",BatchAction.None,SavedLyrics.Line);
            Check(run.Count==2 && run.Missed.Count==0,"forward retry clears both targets");

            now=0;
            run=Retry("C","A","B","C","F");
            Visit(run,ref now,"C",BatchAction.Previous,SavedLyrics.Word);
            Visit(run,ref now,"B",BatchAction.Previous,SavedLyrics.None);
            Visit(run,ref now,"A",BatchAction.Next,SavedLyrics.Line);
            Visit(run,ref now,"B",BatchAction.Next);
            Visit(run,ref now,"C",BatchAction.Next);
            Visit(run,ref now,"D",BatchAction.Next);
            Visit(run,ref now,"E",BatchAction.Next);
            Visit(run,ref now,"F",BatchAction.None,SavedLyrics.Word);
            Check(run.Attempts==4 && run.Count==3 && run.Missed.Count==1 && run.Missed[0].Title=="B",
                "turn once and pass already attempted successes and misses without recounting");
        }

        static QueueBatch AwaitPrevious()
        {
            var run=Retry("C","A");
            double now=0;
            Visit(run,ref now,"C",BatchAction.Previous);
            return run; // sent at 2.0, accepted at 2.2
        }

        static void Boundaries()
        {
            foreach(var targets in new[]{Targets("A","X","F"),Targets("C","B"),Targets("B","B")})
                Check(Route().Plan(Song("C"),targets)==null,"unknown, reversed or duplicate targets");
            var start=Song("C");start.CanPrevious=false;
            Check(Route().Plan(start,Targets("A"))==null,"backward controls unavailable");
            start=Song("C");start.SessionId++;
            Check(Route().Plan(start,Targets("A"))==null,"cannot navigate a previous session");

            foreach(var change in new Action<Track>[] {t=>t.Title="X",t=>t.Album="Other release",t=>t.Duration+=.08}) {
                var wrong=AwaitPrevious();
                var neighbor=Song("B",2.6);change(neighbor);
                Check(wrong.Observe(neighbor,2.6)==BatchAction.None,"wait for complete neighbor metadata");
                neighbor=Song("B",4.3);change(neighbor);
                Check(wrong.Observe(neighbor,4.3)==BatchAction.None && wrong.Stage==BatchStage.Changed &&
                    wrong.Missed.Count==1 && wrong.Attempts==0,"stop on wrong title or different edition");
            }
            var run=AwaitPrevious();
            var replacement=Song("B",2.6);replacement.SessionId++;
            Check(run.Observe(replacement,2.6)==BatchAction.None && run.Stage==BatchStage.Lost &&
                run.Missed.Count==1,"session replacement stops movement");
            run=Retry("D","A","B","D");
            double now=0;
            Visit(run,ref now,"D",BatchAction.Previous,SavedLyrics.Word);
            run.Stop();
            Check(run.Observe(Song("C",4),4)==BatchAction.None && run.Count==1 && run.Attempts==1 &&
                run.Missed.Count==2 && run.Missed[0].Title=="A" && run.Missed[1].Title=="B",
                "stop retains unattempted entries in report order");

            var items=Targets("A","B","D");
            run=new QueueBatch(items);
            Check(run.Observe(Song("D"),1)==BatchAction.None,"disk retry never controls the queue");
            run.Rematched(items[0],SavedLyrics.None);
            run.Rematched(items[1],SavedLyrics.Line);
            run.Stop();
            run.Rematched(items[2],SavedLyrics.Word);
            Check(run.Count==1 && run.Attempts==2 && run.Missed.Count==2 &&
                run.Missed[0]==items[0] && run.Missed[1]==items[2],"ignore a late disk result after stop");
        }

        static void PreviousRestart()
        {
            var run=AwaitPrevious();
            var reset=Song("C",2.6,.2);
            Check(run.Observe(reset,2.6)==BatchAction.None,"one rewind sample is not enough");
            Check(run.Observe(Song("C",3,.6),3)==BatchAction.Previous,"confirm a restart before one extra Previous");
            Check(run.Observe(Song("C",3.1,.7),3.1)==BatchAction.None,"do not duplicate a pending command");
            run.CommandFinished(true,3.2);
            for(int i=4;i<=14;i++)
                Check(run.Observe(Song("C",i,.2),i)==BatchAction.None,"a second reset never triggers a third command");
            Check(run.Stage==BatchStage.Stalled && run.Missed.Count==1,"stop after unacknowledged second Previous");

            run=AwaitPrevious();
            run.Observe(reset,2.6);
            Check(run.Observe(reset,2.7)==BatchAction.None,"the identical sample cannot confirm its own restart");
            run=AwaitPrevious();
            run.Observe(reset,2.6);
            var revision=Song("C",3,.6);revision.MediaRevision++;
            Check(run.Observe(revision,3)==BatchAction.None && !run.Active,"changed media invalidates a restart");
            run=AwaitPrevious();
            run.Observe(reset,2.6);
            Check(run.Observe(Song("B",3,.6),3)==BatchAction.None && run.Stage==BatchStage.Waiting,
                "a delayed expected title wins over a possible rewind");
            run=AwaitPrevious();
            for(int i=3;i<=13;i++)
                Check(run.Observe(Song("C",i),i)==BatchAction.None,"no restart evidence, no repeated command");
            Check(run.Stage==BatchStage.Stalled && run.Attempts==0,"a missing acknowledgment preserves the report");
        }

        static void FromCompletedQueue()
        {
            // Use the trail collected during a normal run. Do not manufacture
            // the sequence for this test. The player is paused on the last song.
            var first=new QueueBatch(Song("A"),0,autoSkip:true);
            var now=0d;
            foreach(var name in new[]{"A","B","C"}) {
                var t=Song(name);
                t.CanSkip=name!="C";
                var proof=name=="B"?SavedLyrics.Word:SavedLyrics.None;
                if(name!="A")first.Observe(t,++now);
                for(int i=0;i<22;i++) {
                    var action=first.Observe(t,++now);
                    if(action==BatchAction.Check)first.Checked(first.Index,now+.01,proof);
                    if(action==BatchAction.Next) {first.CommandFinished(true,now+.1);break;}
                    if(!first.Active)break;
                }
            }
            Check(first.Stage==BatchStage.End && first.Missed.Count==2 && first.Count==1,"initial failures");
            var list=new[]{first.Missed[0],first.Missed[1]};
            Track Paused() {
                var t=Song("C");
                t.CanSkip=false;t.CanPlay=t.Paused=true;t.Playing=false;
                return t;
            }
            var retry=new QueueBatch(Paused(),0,BatchStartMode.Resume,retry:list,route:first.Route);
            Check(retry.Observe(Paused(),.4)==BatchAction.Resume,"resume at queue end");
            retry.CommandFinished(true,.6);
            now=1;
            Check(retry.Observe(Song("C"),now)==BatchAction.None,"wait for playback");
            Visit(retry,ref now,"C",BatchAction.Previous,SavedLyrics.Line);
            Visit(retry,ref now,"B",BatchAction.Previous);
            Visit(retry,ref now,"A",BatchAction.None,SavedLyrics.Word);
            Check(retry.Count==2 && retry.Missed.Count==0 && first.Missed.Count==2,
                "retry all failures without changing source report");
            var stale=new QueueBatch(Paused(),0,BatchStartMode.Resume,retry:list,route:first.Route);
            var other=Paused();other.Position+=1;
            Check(stale.Observe(other,.4)==BatchAction.None && !stale.Active && stale.Missed.Count==2,
                "must not resume after position changed");
            Console.WriteLine("PASS original batch to paused retry, confirmed neighbors, line and word readback");
        }

        internal static void Run()
        {
            FromCompletedQueue();
            Routes();
            Boundaries();
            PreviousRestart();
            Console.WriteLine("PASS synthetic retry routes, single turn, retained misses and guarded Previous");
        }
    }
}

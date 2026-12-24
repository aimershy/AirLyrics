using System;
using System.IO;
using System.Linq;

namespace AirLyrics
{
    // All playback and lyric readbacks are synthetic. Only the restart test
    // writes a report, in its own temporary directory.
    internal static class RetryQueueTests
    {
        const long Session=41;
        static readonly DateTimeOffset Epoch=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);

        static void Check(bool ok,string reason) {
            if(!ok)throw new Exception("Retry queue: "+reason);
        }

        static Track Song(string title,double now=0,double position=8,long session=Session)=>new Track {
            Title=title,Artist="Test artist",Album="Test release",Duration=210,Position=position,
            Playing=true,CanPrevious=true,CanSkip=true,CanPause=true,SessionId=session,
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
        static void Visit(QueueBatch run,ref double now,string title,BatchAction expected,SavedLyrics? result=null,
            long session=Session)
        {
            Track Sample(double at)=>Song(title,at,session:session);
            if(run.Stage==BatchStage.AwaitingTrack) {
                now++;
                Check(run.Observe(Sample(now),now)==BatchAction.None,"arrival cannot issue another command");
            }
            Check(run.Stage==BatchStage.Waiting && run.Passing==!result.HasValue && !run.FinalCheck,
                "expected route position "+title);
            int attempts=run.Attempts,count=run.Count;
            int seconds=!result.HasValue ? 2 : result==SavedLyrics.Word ? 3 : 21;
            for(int i=1;i<=seconds;i++) {
                now++;
                var action=run.Observe(Sample(now),now);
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
                run.Observe(Sample(now+.1),now+.1)==BatchAction.None,"one outstanding move at "+title);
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

        static QueueBatch CompletedQueue()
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
            return first;
        }

        static void FromCompletedQueue()
        {
            var first=CompletedQueue();
            var list=new[]{first.Missed[0],first.Missed[1]};
            Track Paused() {
                var t=Song("C");
                t.CanSkip=false;t.CanPlay=t.Paused=true;t.Playing=false;
                return t;
            }
            var retry=new QueueBatch(Paused(),0,BatchStartMode.Resume,retry:list,route:first.Route);
            Check(retry.Observe(Paused(),.4)==BatchAction.Resume,"resume at queue end");
            retry.CommandFinished(true,.6);
            double now=1;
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

        static void RestartedQueue()
        {
            string folder=Path.Combine(Path.GetTempPath(),"airlyrics-retry-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try {
                var first=CompletedQueue();
                string[] order=first.Route.Snapshot();
                Check(order.Length==3 && order.Distinct().Count()==3 && order.All(x=>!x.Contains("\n")) &&
                    new BatchReportStore(folder).Save(first.Missed.ToArray(),order),
                    "save all three visited positions, including the successful middle track");

                Track Paused(string title,long session,double at=0) {
                    var t=Song(title,at,session:session);
                    t.Playing=t.CanPause=false;
                    t.Paused=t.CanPlay=true;
                    t.CanSkip=title!="C";
                    return t;
                }

                QueueBatch Restart(string title,long session,params string[] expectedMisses) {
                    var report=new BatchReportStore(folder).LoadReport();
                    Check(report.Items.Select(x=>x.Title).SequenceEqual(expectedMisses) &&
                        report.Order.SequenceEqual(order),"reload only outstanding items and the original full order");
                    var route=BatchRoute.Restore(report.Order,report.Items);
                    var start=Paused(title,session);
                    Check(route!=null && route.Available(start,report.Items) &&
                        route.Plan(start,report.Items)==null && route.Plan(Paused(title,Session),report.Items)==null &&
                        first.Route.Plan(start,report.Items)==null,
                        "a matching recording alone never grants control of a new session");
                    var idle=new QueueBatch(start,0,BatchStartMode.Resume,retry:report.Items,route:route);
                    Check(!idle.Active && idle.Observe(start,.4)==BatchAction.None &&
                        idle.Missed.Count==report.Items.Length,"loading a detached route cannot resume playback");
                    foreach(var change in new Action<Track>[] {
                        t=>t.SessionId=0,t=>t.Title="Unknown",t=>t.Artist="Other",t=>t.Album="Alternate",
                        t=>t.Duration+=.08,t=>t.CanPrevious=false
                    }) {
                        var invalid=Paused(title,session);change(invalid);
                        Check(!route.Available(invalid,report.Items) && route.Bind(invalid,report.Items)==null,
                            "reject an unavailable direction or mismatched anchor");
                    }
                    if(title=="B") {
                        var noForward=Paused(title,session);noForward.CanSkip=false;
                        Check(!route.Available(noForward,report.Items) && route.Bind(noForward,report.Items)==null,
                            "a turnaround requires both directions");
                    }
                    // Simulate the explicit retry click only after the startup checks.
                    var bound=route.Bind(start,report.Items);
                    Check(bound!=null && bound.Plan(start,report.Items)!=null &&
                        bound.Plan(Paused(title,session+1),report.Items)==null,"bind one fresh session only");
                    var run=new QueueBatch(start,0,BatchStartMode.Resume,retry:report.Items,route:bound);
                    Check(run.Observe(Paused(title,session,.4),.4)==BatchAction.Resume &&
                        run.Observe(Paused(title,session,.5),.5)==BatchAction.None,"one explicit resume");
                    run.CommandFinished(true,.6);
                    Check(run.Observe(Song(title,1,session:session),1)==BatchAction.None &&
                        run.Stage==BatchStage.Waiting,"confirm resumed recording before navigation");
                    return run;
                }

                // A known song in the wrong slot is not the expected neighbor.
                var wrong=Restart("B",Session+1,"A","C");
                double now=1;
                Visit(wrong,ref now,"B",BatchAction.Previous,session:Session+1);
                now+=2.5;
                Check(wrong.Observe(Song("C",now,session:Session+1),now)==BatchAction.None &&
                    wrong.Stage==BatchStage.Changed && wrong.Attempts==0 && wrong.Missed.Count==2,
                    "changed queue order blocks further commands and retains both targets");

                var retry=Restart("B",Session+2,"A","C");
                now=1;
                Visit(retry,ref now,"B",BatchAction.Previous,session:Session+2);
                Visit(retry,ref now,"A",BatchAction.Next,SavedLyrics.None,Session+2);
                Visit(retry,ref now,"B",BatchAction.Next,session:Session+2);
                Visit(retry,ref now,"C",BatchAction.None,SavedLyrics.Word,Session+2);
                Check(retry.Count==1 && retry.Missed.Count==1 && retry.Missed[0].Title=="A" &&
                    new BatchReportStore(folder).Save(retry.Missed.ToArray(),retry.Route.Snapshot()),
                    "save the remaining target after the middle start and turnaround");

                retry=Restart("C",Session+3,"A");
                now=1;
                Visit(retry,ref now,"C",BatchAction.Previous,session:Session+3);
                Visit(retry,ref now,"B",BatchAction.Previous,session:Session+3);
                Visit(retry,ref now,"A",BatchAction.None,SavedLyrics.Line,Session+3);
                Check(retry.Total==1 && retry.Attempts==1 && retry.Count==1 && retry.Missed.Count==0,
                    "reverse from the paused end without retrying previously successful recordings");
                Console.WriteLine("PASS saved queue across restarts, explicit session binding, partial completion and wrong order guard");
            }
            finally {Directory.Delete(folder,true);}
        }

        static void Checkpoints()
        {
            var run=new QueueBatch(Song("A"),0,autoSkip:true);
            for(int i=1;i<=20;i++) {
                if(run.Observe(Song("A",i),i)==BatchAction.Check)run.Checked(run.Index,i,SavedLyrics.None);
                Check(!run.ShouldSave(i),"do not save a pending item");
            }
            Check(run.Observe(Song("A",20.5),20.5)==BatchAction.Next && run.ShouldSave(20.5) &&
                !run.ShouldSave(20.6) && run.Route.Snapshot().Single()==run.Missed.Single().Fingerprint,
                "first miss checkpoints the correct recording before navigation");
            run.CommandFinished(true,20.7);
            for(int i=21;i<=37;i++) {
                run.Observe(Song("B",i),i);
                Check(run.ShouldSave(i)==(i==36),"bounded checkpoint while waiting for a later song");
            }
            var route=BatchRoute.Restore(run.Route.Snapshot(),run.Missed.ToArray());
            Check(route.Position(Song("B",session:Session+5))==1,"checkpoint includes the current settled song");
            run.Stop();
            Check(!run.ShouldSave(60),"no checkpoint after stop");
            var targets=Targets("D","E","F");
            run=new QueueBatch(targets);
            Check(!run.ShouldSave(1),"retry must not overwrite the original on startup");
            run.Rematched(targets[0],SavedLyrics.Line);
            Check(run.ShouldSave(2) && !run.ShouldSave(20) && run.Missed.Count==2,"only new successes change retry checkpoint");
            Console.WriteLine("PASS bounded queue checkpoints during caching and retry");
        }

        internal static void Run()
        {
            FromCompletedQueue();
            RestartedQueue();
            Checkpoints();
            Routes();
            Boundaries();
            PreviousRestart();
            Console.WriteLine("PASS synthetic retry routes, single turn, retained misses and guarded Previous");
        }
    }
}

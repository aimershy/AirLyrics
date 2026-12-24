using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class BatchTests
    {
        static void Check(bool condition,string reason) {
            if(!condition)throw new Exception("Queue batch: "+reason);
        }

        static Track Sample(string title="A",bool playing=true,bool next=true,long session=1) =>
            new Track {Title=title,Artist="Demo",Album="Example",Duration=210,Playing=playing,
                SessionId=session,CanSkip=next,CanPause=playing,Paused=!playing,CanPlay=!playing,Position=3};

        static QueueBatch Ready()
        {
            var b=new QueueBatch(Sample(),0);
            Check(b.Observe(Sample(),.5)==BatchAction.None,"settle first");
            Check(b.Observe(Sample(),1.7)==BatchAction.Check,"obtain proof");
            b.Checked(b.Index,1.75,true);
            Check(b.Observe(Sample(),2)==BatchAction.Next && b.Count==1,"next after durable proof");
            Check(b.Observe(Sample(),2.1)==BatchAction.None,"one outstanding command");
            b.CommandFinished(true,2.2);
            return b;
        }

        static void Transitions()
        {
            var b=Ready();
            Check(b.Observe(Sample(),3)==BatchAction.None,"no repeat while waiting");
            b.Observe(Sample("B",false),3.2);
            Check(b.Observe(Sample("B"),3.7)==BatchAction.None && b.Index==2,"wait for B");
            Check(b.Observe(Sample("B"),4)==BatchAction.None,"no reuse of A's proof");
            Check(b.Observe(Sample("B"),5.4)==BatchAction.Check,"verify B separately");
            b.Checked(b.Index,5.5,true);
            Check(b.Observe(Sample("B",next:false),6)==BatchAction.None &&
                b.Stage==BatchStage.End && b.Count==2,"last song recorded, no next command");
            b=Ready();
            b.Observe(Sample("B"),3);b.Observe(Sample("B"),4);b.Observe(Sample("B"),4.8);
            b.Checked(b.Index,4.9,true);
            Check(b.Observe(Sample("B"),5.1)==BatchAction.Next,"second song");
            b.CommandFinished(true,5.3);
            Check(b.Observe(Sample(),6)==BatchAction.None && b.Stage==BatchStage.Loop,"repeated queue");
            b=Ready();
            for(int i=3;i<14;i++)Check(b.Observe(Sample(),i)==BatchAction.None,"no retry on stalled track");
            Check(b.Stage==BatchStage.Stalled,"no acknowledgement");
            b=Ready();
            b.Observe(Sample("B",session:2),2.6);
            Check(b.Stage==BatchStage.Lost,"session replacement");
            b=new QueueBatch(Sample(),0);
            b.Observe(Sample(),1);
            Check(b.Observe(Sample("X"),2)==BatchAction.None && b.Stage==BatchStage.Changed,"user changed song");
            b=new QueueBatch(Sample(),0);
            b.Observe(Sample(playing:false),.5);
            Check(!b.Active && b.Observe(Sample(),1)==BatchAction.None,"user pause is final");
            b=new QueueBatch(Sample(),0);
            b.Observe(Sample(),.2);b.Observe(Sample(),1.7);
            b.Stop();
            b.Checked(1,1.8);
            Check(b.Observe(Sample(),2)==BatchAction.None && b.Count==0,"stop while checking");
            b=new QueueBatch(Sample(),0);
            b.Observe(Sample(),.2);
            var revised=Sample();revised.Duration=235;
            Check(b.Observe(revised,2)==BatchAction.None && b.Index==2,"different master invalidates proof");
            b=new QueueBatch(Sample(),0);
            b.Observe(Sample(),12);
            Check(!b.Active,"suspend and resume require manual restart");
            var mixed=Sample();mixed.Shuffle=true;
            Check(!new QueueBatch(mixed,0).Active,"reject shuffle");
            mixed.Shuffle=false;mixed.Repeat=true;
            Check(!new QueueBatch(mixed,0).Active,"reject repeat");
        }

        static void ProofLifetime()
        {
            QueueBatch Verified() {
                var b=new QueueBatch(Sample(),0);
                b.Observe(Sample(),.5);
                Check(b.Observe(Sample(),1.7)==BatchAction.Check,"start proof");
                b.Checked(b.Index,1.75,true);
                return b;
            }
            foreach(var change in new Action<Track>[] {
                t=>t.Duration+=.08,t=>t.MediaRevision++,t=>t.SessionRevision++
            }) {
                var b=Verified();
                var t=Sample();change(t);
                Check(b.Observe(t,2)==BatchAction.None && b.Count==0,"revised sample discards proof");
            }
            var run=Verified();
            run.Invalidate(); // user requested a new lookup
            Check(run.Observe(Sample(),2)==BatchAction.None,"rematching invalidates proof");
            run=Verified();
            run.Observe(null,2);
            Check(run.Observe(Sample(),2.1)==BatchAction.None,"missing session invalidates proof");
            Check(run.Observe(Sample(),3)==BatchAction.Check,"check on recovery");
            int old=run.Index;
            run.Invalidate();
            Check(run.Observe(Sample(),3.5)==BatchAction.Check,"new check");
            run.Checked(old,3.6,true);
            Check(run.Checking && run.Observe(Sample(),3.8)==BatchAction.None,"ignore late success");
            run=new QueueBatch(Sample(),0);
            for(int i=1;i<=19;i++)run.Observe(Sample(),i);
            var other=Sample();other.Duration=245;
            Check(run.Observe(other,20)==BatchAction.None && run.Stage==BatchStage.Changed,
                "never pause another master on the old deadline");
        }

        static void SimulatedQueue()
        {
            // Synthetic player only. Alternate stalled metadata and fresh samples.
            int position=1,next=0,pauses=0,verifications=0;
            bool proof=false;
            var batch=new QueueBatch(Sample("Demo 1"),0);
            double now=0;
            while(batch.Active && now<1200) {
                now+=.42;
                var t=Sample("Demo "+position);
                var action=batch.Observe(t,now);
                if(action==BatchAction.Check) {
                    verifications++;
                    var saved=position<=180 ? SavedLyrics.Word : position==181 ? SavedLyrics.Line : SavedLyrics.None;
                    proof=saved==SavedLyrics.Word || (saved==SavedLyrics.Line && batch.FinalCheck);
                    batch.Checked(batch.Index,now,saved);
                } else if(action==BatchAction.Next) {
                    Check(proof && position<=181,"only verified words or final line readback permit next");
                    proof=false;
                    next++;
                    batch.CommandFinished(true,now);
                    Check(batch.Observe(t,now+=.42)==BatchAction.None,"old title after skip");
                    position++;
                } else if(action==BatchAction.Pause) {
                    pauses++;
                    batch.CommandFinished(true,now);
                    t.Playing=false;t.Paused=true;
                    batch.Observe(t,now+=.42);
                }
            }
            Check(!batch.AutoSkip && next==181 && pauses==1 && batch.Count==181 && position==182 &&
                batch.Missed.Count==1 && batch.Missed[0].Title=="Demo 182" &&
                verifications>181 && batch.Stage==BatchStage.Paused,"automatic queue stops on the first missing song");
            Console.WriteLine("PASS simulated queue: 180 word advances, one line advance, one pause without an original");
        }

        static void PausedStart()
        {
            var paused=Sample(playing:false);
            BatchStartMode Entry(Track t)=>QueueBatch.Entry(t,true,true,false);
            QueueBatch Resume()=>new QueueBatch(paused,0,BatchStartMode.Resume);
            Check(Entry(paused)==BatchStartMode.Resume && Entry(Sample())==BatchStartMode.Ready,
                "paused with cache enabled offers explicit resume, playing offers normal start");
            Check(QueueBatch.Entry(paused,false,true,false)==BatchStartMode.CacheOff &&
                QueueBatch.Entry(paused,true,false,false)==BatchStartMode.CacheBusy &&
                QueueBatch.Entry(paused,true,true,true)==BatchStartMode.Busy &&
                Entry(null)==BatchStartMode.NoSession,"specific cache and session reasons");
            var state=Sample(playing:false);
            state.CanPlay=false;
            Check(Entry(state)==BatchStartMode.ManualPlay,"unsupported resume asks for manual playback");
            state.CanPlay=true;state.Paused=false;
            Check(Entry(state)==BatchStartMode.ManualPlay,"changing state is not paused");
            state.Paused=true;state.Duration=0;
            Check(Entry(state)==BatchStartMode.NoDuration,"unknown duration");
            state.Duration=210;state.Repeat=true;
            Check(Entry(state)==BatchStartMode.Modes,"repeat blocks resume");
            Check(!new QueueBatch(paused,0).Active &&
                !new QueueBatch(Sample(),0,BatchStartMode.Resume).Active,
                "never reinterpret normal start as permission to play or vice versa");

            var b=Resume();
            Check(b.Active && b.Observe(Sample(playing:false),.4)==BatchAction.Resume,
                "one explicit resume on the same paused recording");
            Check(b.Observe(paused,.5)==BatchAction.None,"no duplicate resume");
            b.CommandFinished(true,.6);
            Check(b.Observe(paused,.8)==BatchAction.None && b.Stage==BatchStage.AwaitingResume,
                "wait for a real playing sample");
            Check(b.Observe(Sample(),1)==BatchAction.None && b.Stage==BatchStage.Waiting &&
                b.Remaining(1)==20 && b.Count==0,"new verification starts on playback acknowledgement");
            b.Observe(Sample(),1.4);
            Check(b.Observe(Sample(),2.6)==BatchAction.Check,"verify current song after resume");
            b.Checked(b.Index,2.7,true);
            Check(b.Observe(Sample(),3)==BatchAction.Next && b.Count==1,"only readback allows next");
            b=Resume();b.Observe(paused,.4);b.CommandFinished(true,.6);b.Observe(Sample(),1);
            for(int i=2;i<=20;i++) {
                var action=b.Observe(Sample(),i);
                Check(action==BatchAction.None || action==BatchAction.Check,"no skip after retry without proof");
                b.Checked(b.Index,i);
            }
            Check(b.Observe(Sample(),21)==BatchAction.Check && b.FinalCheck,
                "final read waits 20 seconds from resumed playback");
            b.Checked(b.Index,21.05,SavedLyrics.None);
            Check(b.Observe(Sample(),21.1)==BatchAction.Pause,"still missing stops on this song");
            b.CommandFinished(true,21.2);
            b.Observe(paused,21.5);
            Check(!b.Active && b.Stage==BatchStage.Paused && b.Observe(paused,22)==BatchAction.None,
                "a second pause cannot auto-resume");
            b=Resume();b.Stop();
            Check(b.Observe(paused,.4)==BatchAction.None,"cancel before resume");
            b=Resume();b.Observe(paused,.4);b.CommandFinished(false,.6);
            Check(b.Stage==BatchStage.NoResume && b.Observe(paused,1)==BatchAction.None,"resume denied");
            b=Resume();b.Observe(paused,.4);b.CommandFinished(true,.6);
            Check(b.Observe(paused,6)==BatchAction.None && b.Stage==BatchStage.NoResume,"no acknowledgement");
            b=Resume();
            Check(b.Observe(Sample("Other",false),.4)==BatchAction.None && b.Stage==BatchStage.Changed,
                "never resume a replacement track");
            b=Resume();
            Check(b.Observe(Sample(playing:false,session:2),.4)==BatchAction.None &&
                b.Stage==BatchStage.Lost,"never resume another session");
            b=Resume();
            Check(b.Observe(Sample(),.4)==BatchAction.None && b.Stage==BatchStage.Waiting,
                "manual resume before poll needs no play command");
            b=Resume();b.Observe(paused,.4);b.CommandFinished(true,.5);
            Check(b.Observe(Sample("Other"),1)==BatchAction.None && b.Stage==BatchStage.Changed,
                "new recording cannot acknowledge resume");
            Console.WriteLine("PASS paused batch: explicit resume, recheck current song, stop on miss or changed session");
        }

        static QueueBatch FinalRead(bool pending=false,bool autoSkip=false,SavedLyrics prior=SavedLyrics.Line)
        {
            var run=new QueueBatch(Sample(),0,autoSkip:autoSkip);
            for(int i=1;i<20;i++) {
                var action=run.Observe(Sample(),i);
                Check(!run.FinalCheck && (action==BatchAction.None || action==BatchAction.Check),
                    "lines and misses must wait the full 20 seconds for words");
                if(action==BatchAction.Check)run.Checked(run.Index,i,prior);
            }
            Check(run.HasLines==(prior==SavedLyrics.Line) && run.Observe(Sample(),19.99)==BatchAction.Check &&
                !run.FinalCheck && run.Missed.Count==0,"a regular check cannot authorize an unverified skip");
            int previous=run.Index;
            if(!pending)run.Checked(previous,19.99,prior);
            Check(run.Observe(Sample(),20)==BatchAction.Check && run.FinalCheck && run.Checking &&
                run.Index>previous && run.Count==0,"deadline supersedes both recent and pending checks");
            if(pending) {
                run.Checked(previous,20.01,SavedLyrics.Word);
                Check(run.Observe(Sample(),20.02)==BatchAction.None && run.Checking && run.Count==0,
                    "a late regular response cannot complete the final read");
            }
            return run;
        }

        static void LineOnly()
        {
            var run=FinalRead();
            run.Checked(run.Index,20.1,SavedLyrics.Line);
            Check(run.Observe(Sample(),20.2)==BatchAction.Next && run.Count==1,
                "confirmed original lines advance once after the deadline");
            Check(run.Observe(Sample(),20.3)==BatchAction.None && run.Count==1,"one outstanding line skip");
            run.CommandFinished(true,20.4);
            Check(run.Observe(Sample(),20.5)==BatchAction.None && run.Observe(Sample("B"),20.6)==BatchAction.None &&
                !run.FinalCheck && !run.HasLines && run.Count==1,"new track starts a fresh wait");

            run=FinalRead();
            run.Checked(run.Index,20.1,SavedLyrics.Line);
            Check(run.Observe(Sample(next:false),20.2)==BatchAction.None &&
                run.Stage==BatchStage.End && run.Count==1,"count the final line-only track without skipping");

            run=FinalRead(true);
            run.Checked(run.Index,20.1,SavedLyrics.Word);
            Check(run.Observe(Sample(),20.2)==BatchAction.Next && run.Count==1 && !run.HasLines,
                "words arriving at the deadline advance once");

            run=FinalRead(true);
            run.Checked(run.Index,20.1,SavedLyrics.None);
            Check(run.Observe(Sample(),20.2)==BatchAction.Pause && run.Count==0,
                "deleted or unverified lines cannot authorize a skip");

            run=FinalRead();
            Check(run.Observe(Sample(),21.99)==BatchAction.None && run.Checking &&
                run.Observe(Sample(),22)==BatchAction.Pause && run.Count==0,"bound a stalled final read to two seconds");
            run.Checked(run.Index,22.1,SavedLyrics.Word);
            Check(run.Observe(Sample(),22.2)==BatchAction.None && run.Count==0,
                "a response after timeout cannot undo the pause");

            run=FinalRead();
            int stale=run.Index;
            run.Invalidate();
            run.Checked(stale,20.1,SavedLyrics.Line);
            Check(!run.FinalCheck && !run.Checking && !run.HasLines && run.Count==0,
                "rematching discards pending final read and stale line status");

            run=new QueueBatch(Sample(),0);
            run.Observe(Sample(),1);
            run.Observe(Sample(),2);
            run.Checked(run.Index,2,SavedLyrics.Line);
            var ending=Sample();ending.Position=208;
            Check(run.HasLines && run.Observe(ending,3)==BatchAction.Pause && !run.FinalCheck && run.Count==0,
                "near the track end, lines cannot bypass the minimum wait");
            run.CommandFinished(true,3.1);
            run.Observe(Sample(playing:false),3.3);
            Check(run.HasLines && run.Stage==BatchStage.Paused,"line notice survives early pause acknowledgement");

            run=new QueueBatch(Sample(),0);
            run.Observe(Sample(),1);
            run.Observe(Sample(),2);
            run.Checked(run.Index,2,SavedLyrics.Line);
            int prior=run.Index;
            run.Invalidate();
            Check(!run.HasLines && run.Observe(Sample(),3)==BatchAction.Check,"invalidate previous line status");
            run.Checked(prior,3,SavedLyrics.Line);
            Check(!run.HasLines && run.Checking,"ignore delayed line proof");
            run.Checked(run.Index,3,SavedLyrics.Line);
            Check(run.Observe(Sample(),4)==BatchAction.Check,"recheck for original word upgrade");
            run.Checked(run.Index,4,SavedLyrics.Word);
            Check(!run.HasLines && run.Observe(Sample(),4.1)==BatchAction.Next && run.Count==1,
                "later verified words permit advance");
            Console.WriteLine("PASS batch: final line readback, late words, timeout, early pause and stale callbacks");
        }

        static void Missing()
        {
            var b=new QueueBatch(Sample(),0);
            for(int i=1;i<20;i++) {
                var action=b.Observe(Sample(),i);
                Check(b.Active && (action==BatchAction.None || action==BatchAction.Check),"never skip on a miss");
                b.Checked(b.Index,i);
            }
            Check(b.Observe(Sample(),20)==BatchAction.Check && b.FinalCheck && b.Count==0,
                "even a missing original gets a final read");
            b.Checked(b.Index,20.1,SavedLyrics.None);
            Check(b.Observe(Sample(),20.2)==BatchAction.Pause && b.Count==0 &&
                b.Missed.Count==1 && !b.AutoSkip,"pause and report without an original by default");
            b.CommandFinished(true,20.3);
            Check(b.Active && b.Observe(Sample(),20.4)==BatchAction.None,"pause acknowledgement required");
            b.Observe(Sample(playing:false),20.7);
            Check(b.Stage==BatchStage.Paused && b.Observe(Sample(),24)==BatchAction.None && !b.Active,
                "do not resume automatically");
            b=new QueueBatch(Sample(),0);
            var shortOne=Sample();shortOne.Position=208;
            Check(b.Observe(shortOne,.5)==BatchAction.Pause,"protect end of short tracks");
            b.CommandFinished(false,.6);
            Check(b.Stage==BatchStage.NoPause && !b.Active,"report unsupported pause, no next");
            b=new QueueBatch(Sample(),0);
            shortOne.CanPause=false;
            Check(b.Observe(shortOne,1)==BatchAction.None && b.Stage==BatchStage.NoPause,"pause unavailable");
            shortOne.CanPause=true;
            b=new QueueBatch(Sample(),0);
            b.Observe(shortOne,.5);
            b.CommandFinished(true,.6);
            Check(b.Observe(shortOne,5)==BatchAction.None && b.Stage==BatchStage.NoPause,"pause unconfirmed");
        }

        static void AutoSkip()
        {
            QueueBatch Pending()=>FinalRead(pending:true,autoSkip:true,prior:SavedLyrics.None);
            var run=Pending();
            int index=run.Index;
            run.Checked(index,20.1,SavedLyrics.None);
            Check(run.AutoSkip && run.Observe(Sample(),20.2)==BatchAction.Next &&
                run.Count==0 && run.Missed.Count==1,"skip exactly one confirmed miss");
            var miss=run.Missed[0];
            Check(miss.Title=="A" && miss.Artist=="Demo" && miss.Album=="Example" && miss.Duration==210,
                "report the missed recording");
            Check(run.Observe(Sample(),20.3)==BatchAction.None,"no retry during skip");
            run.CommandFinished(true,20.4);
            Check(run.Observe(Sample(),20.5)==BatchAction.None && run.Missed.Count==1,
                "stale title after a skip cannot duplicate the report");
            run.Observe(Sample("B"),21);
            run.Observe(Sample("B"),22);
            Check(run.Observe(Sample("B"),23)==BatchAction.Check,"verify the new recording");
            run.Checked(index,23.01,SavedLyrics.None);
            Check(run.Checking && !run.FinalCheck,"ignore the previous recording's delayed callback");
            run.Checked(run.Index,23.1,SavedLyrics.Word);
            Check(run.Observe(Sample("B"),23.2)==BatchAction.Next && run.Count==1,"normal advance after a skip");
            run.CommandFinished(true,23.3);
            Check(run.Observe(Sample(),24)==BatchAction.None && run.Stage==BatchStage.Loop &&
                run.Missed.Count==1 && run.Count==1,"a repeated miss ends the batch without duplicate results");

            run=Pending();
            run.Checked(run.Index,20.1,SavedLyrics.None);
            Check(run.Observe(Sample(next:false),20.2)==BatchAction.None && run.Stage==BatchStage.End &&
                run.Missed.Count==1 && run.Count==0,"report a missing final track without sending a command");
            run=Pending();
            Check(run.Observe(Sample(),21.99)==BatchAction.None && run.Missed.Count==0 &&
                run.Observe(Sample(),22)==BatchAction.Next && run.Missed.Count==1,"a stalled final read is bounded");
            run.Checked(run.Index,22.01,SavedLyrics.Word);
            run.CommandFinished(false,22.1);
            Check(run.Stage==BatchStage.NoNext && run.Observe(Sample(),23)==BatchAction.None &&
                run.Count==0 && run.Missed.Count==1,"late success and a failed skip never cause retries");
            foreach(var saved in new[]{SavedLyrics.Word,SavedLyrics.Line}) {
                run=Pending();
                run.Checked(run.Index,21.7,saved);
                Check(run.Observe(Sample(),21.8)==BatchAction.Next && run.Count==1 && run.Missed.Count==0,
                    "a late original is a success, not a skip");
            }
            run=FinalRead(autoSkip:true);
            Check(run.Observe(Sample(),22)==BatchAction.Pause && run.HasLines &&
                run.Count==0 && run.Missed.Count==0,"a stalled recheck cannot turn known lines into a miss");
            run=FinalRead(autoSkip:true);
            run.Checked(run.Index,22.01,SavedLyrics.None);
            Check(run.Observe(Sample(),22.2)==BatchAction.Pause && run.HasLines && run.Missed.Count==0,
                "a late empty callback cannot erase known lines between two polls");
            run=FinalRead(autoSkip:true);
            var ending=Sample();ending.Position=208;
            Check(run.Observe(ending,20.1)==BatchAction.Pause && run.HasLines && run.Missed.Count==0,
                "preserve known lines at a natural boundary during final read");

            run=new QueueBatch(Sample(),0,autoSkip:true);
            Check(run.Observe(ending,1)==BatchAction.Pause && run.Missed.Count==1,
                "an early ending still pauses, never skips");
            run=new QueueBatch(Sample(),0,autoSkip:true);
            for(int i=1;i<=19;i++)run.Observe(Sample(),i);
            run.Stop();
            Check(run.Observe(Sample(),20)==BatchAction.None && run.Missed.Count==0,
                "a user stop before the deadline is not a miss");
            run=new QueueBatch(Sample(),0,autoSkip:true);
            for(int i=1;i<=19;i++)run.Observe(Sample(),i);
            Check(run.Observe(Sample(),22)==BatchAction.Pause && !run.FinalCheck && run.Missed.Count==1,
                "a delayed poll can report a miss but cannot skip without a final read");
            run=Pending();
            int stale=run.Index;
            run.Invalidate();
            run.Checked(stale,21,SavedLyrics.None);
            Check(run.Observe(Sample(),22)!=BatchAction.Next && run.Missed.Count==0,
                "a rematch invalidates the check and its timeout");
            foreach(var change in new Action<Track>[] {
                t=>t.MediaRevision++, t=>t.SessionRevision++, t=>t.SessionId++, t=>t.Duration+=.08,
                t=>t.Title="Other", t=>{t.Playing=false;t.Paused=true;}
            }) {
                run=Pending();
                var changed=Sample();change(changed);
                Check(run.Observe(changed,22)!=BatchAction.Next && run.Missed.Count==0,
                    "never skip on an interrupted or replaced final read");
            }
        }

        static void MixedLimit()
        {
            var batch=new QueueBatch(Sample("Mix 0"),0,autoSkip:true);
            double now=0;
            for(int i=0;i<4096;i++) {
                var t=Sample("Mix "+i);
                if(i!=0)Check(batch.Observe(t,++now)==BatchAction.None && !batch.FinalCheck,"fresh track");
                var proof=i<=1 || i==4095 ? SavedLyrics.None : i==2 ? SavedLyrics.Line : SavedLyrics.Word;
                BatchAction action=BatchAction.None;
                int elapsed=0;
                while(elapsed<21 && batch.Active) {
                    elapsed++;
                    action=batch.Observe(t,++now);
                    if(action==BatchAction.Check)batch.Checked(batch.Index,now,proof);
                    else if(action!=BatchAction.None)break;
                }
                Check(elapsed==(proof==SavedLyrics.Word ? 3 : 21),"mixed queue honors each timing deadline");
                if(i==4095)Check(action==BatchAction.None && batch.Stage==BatchStage.Limit,
                    "the combined limit must not request a 4097th track");
                else {
                    Check(action==BatchAction.Next,"exactly one advance for each earlier recording");
                    batch.CommandFinished(true,now);
                }
            }
            Check(batch.Count==4093 && batch.Missed.Count==3 && batch.Missed[0].Title=="Mix 0" &&
                batch.Missed[1].Title=="Mix 1" && batch.Missed[2].Title=="Mix 4095","success and miss totals stay separate and ordered");
            Console.WriteLine("PASS batch auto-skip: consecutive misses, 4093 saved + 3 misses, ordered report, queue limit");
        }

        static void Proof()
        {
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-batch-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                var store=new AppleWordCache(Path.Combine(root,"words"));
                string links=Path.Combine(root,"links.json");
                const string id="701234567";
                var track=Sample();
                var index=new Dictionary<string,long> { [Preferences.Hash(Sources.CacheKey(track))]=long.Parse(id) };
                File.WriteAllText(links,new JavaScriptSerializer().Serialize(index));
                var sources=new Sources(Path.Combine(root,"apple"),links,words:store);
                bool Saved(Track t)=>sources.BatchSaved(t,CancellationToken.None);
                Lyrics Timed(string number)=>Lyrics.ParseApple(new JavaScriptSerializer().Serialize(new {
                    data=new[] {new { id=number,attributes=new {
                        ttml="<tt><body dur='210s'><p begin='5s' end='8s'><span begin='5.1s' end='6s'>Demo</span> "+
                            "<span begin='6.2s' end='8s'>row</span></p></body></tt>"}}}
                }));
                Check(!Saved(track),"association alone is not enough");
                store.Save("7654321",Timed("7654321"));
                Check(!Saved(track),"delayed words from another song");
                store.Save(id,Timed(id));
                Check(Saved(track) && Saved(track) && !Saved(Sample("Other")),"exact original on disk and cache hit");
                var other=Sample();other.Duration=202;
                Check(!Saved(other),"duration change");
                store.Clear();
                Check(!Saved(track),"deleted file cannot authorize skip");
                store.Save(id,Timed(id));
                File.WriteAllBytes(Directory.GetFiles(Path.Combine(root,"words"))[0],new byte[]{2,0,1});
                Check(!Saved(track),"corrupt ciphertext");
                store.Clear();
                var low=Timed(id);low.Lines.Add(new Line{Start=12,End=16,Text="Unverified line without word timing"});
                store.Save(id,low);
                Check(!Saved(track),"sparse timed text does not suffice");
                sources.SetWordCache(false);
                store.Save(id,Timed(id));
                Check(!Saved(track),"disabled cache");
            }
            finally {Directory.Delete(root,true);}
        }

        internal static void Run()
        {
            try {Transitions();ProofLifetime();PausedStart();LineOnly();Missing();Proof();SimulatedQueue();AutoSkip();MixedLimit();}
            catch(Exception e) {Console.WriteLine(e.Message);throw;}
            Console.WriteLine("PASS batch queue: verified cache, pause on miss, stable sessions, stop, no retries or loops");
        }
    }
}

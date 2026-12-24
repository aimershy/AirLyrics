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
                    proof=position<=180;
                    batch.Checked(batch.Index,now,proof);
                } else if(action==BatchAction.Next) {
                    Check(proof && position<=180,"no skip for an unverified recording");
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
            Check(next==180 && pauses==1 && batch.Count==180 && position==181 &&
                verifications>180 && batch.Stage==BatchStage.Paused,"automatic queue stops on the first missing song");
            Console.WriteLine("PASS simulated queue: 180 verified advances, one pause on missing timing, no commands after stop");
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
            Check(b.Observe(Sample(),21)==BatchAction.Pause,"still missing stops on this song");
            b.CommandFinished(true,21.1);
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

        static void LineOnly()
        {
            var run=new QueueBatch(Sample(),0);
            for(int i=1;i<20;i++) {
                var action=run.Observe(Sample(),i);
                Check(action==BatchAction.None || action==BatchAction.Check,"no skip on original line timing");
                if(action==BatchAction.Check)run.Checked(run.Index,i,SavedLyrics.Line);
            }
            Check(run.HasLines && run.Observe(Sample(),20)==BatchAction.Pause && run.Count==0,
                "saved lines explain the pause but do not count as verified words");
            run.CommandFinished(true,20.1);
            run.Observe(Sample(playing:false),20.3);
            Check(run.HasLines && run.Stage==BatchStage.Paused,"line notice survives pause acknowledgement");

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
            Console.WriteLine("PASS batch: line readback pauses, stale results ignored, upgrade permits next");
        }

        static void Missing()
        {
            var b=new QueueBatch(Sample(),0);
            for(int i=1;i<20;i++) {
                var action=b.Observe(Sample(),i);
                Check(b.Active && (action==BatchAction.None || action==BatchAction.Check),"never skip on a miss");
                b.Checked(b.Index,i);
            }
            Check(b.Observe(Sample(),20)==BatchAction.Pause && b.Count==0,"pause this song at timeout");
            b.CommandFinished(true,20.1);
            Check(b.Active && b.Observe(Sample(),20.3)==BatchAction.None,"pause acknowledgement required");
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
            try {Transitions();ProofLifetime();PausedStart();LineOnly();Missing();Proof();SimulatedQueue();}
            catch(Exception e) {Console.WriteLine(e.Message);throw;}
            Console.WriteLine("PASS batch queue: verified cache, pause on miss, stable sessions, stop, no retries or loops");
        }
    }
}

using System;

namespace AirLyrics
{
    internal static class PlaybackTests
    {
        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("Playback metadata: "+name);
        }

        // Pure samples only. Do not initialize SMTC or send any player commands.
        static void BatchChecks()
        {
            const string apple="AppleInc.AppleMusicWin_nzyj5cx40ttqa!AppleMusic";
            Check(Playback.AppleSource(apple) && !Playback.AppleSource("AppleInc.AppleMusicWin_fake!Player") &&
                !Playback.AppleSource("OtherPlayer!"+apple) && !Playback.AppleSource(null),
                "only the Apple Music package can receive batch requests");
            var time=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);
            Track Playing(double offset=0)=>new Track {
                Title="Test A",Artist="Artist",Album="Album",Duration=230,Position=7+offset,
                Playing=true,CanSkip=true,CanPrevious=true,CanPause=true,SessionId=20,SessionRevision=7,MediaRevision=91,
                ReadAt=5+offset,Updated=time.AddSeconds(offset)
            };
            Track Paused() {
                var t=Playing();
                t.Playing=false;t.Paused=true;t.CanPlay=true;
                return t;
            }
            var expected=Playing();
            var live=Playing(.42);
            live.Position=8;
            Check(Playback.CanSend(expected,live,BatchAction.Pause) && Playback.CanSend(expected,live,BatchAction.Next),
                "normal progress with coarse timestamps");
            live.CanSkip=false;
            Check(!Playback.CanSend(expected,live,BatchAction.Next) && Playback.CanSend(expected,live,BatchAction.Pause) &&
                Playback.CanSend(expected,live,BatchAction.Previous),
                "skip capability checked independently");
            live.CanSkip=true;
            live.CanPrevious=false;
            Check(!Playback.CanSend(expected,live,BatchAction.Previous) && Playback.CanSend(expected,live,BatchAction.Next),
                "previous needs its own live capability");
            live.CanPrevious=true;
            expected.CanPrevious=false;
            Check(!Playback.CanSend(expected,live,BatchAction.Previous),"previous disabled on the original sample");
            expected.CanPrevious=true;
            live.CanPause=false;
            Check(Playback.CanSend(expected,live,BatchAction.Next) && !Playback.CanSend(expected,live,BatchAction.Pause),
                "pause capability checked independently");
            var paused=Paused();
            live=Paused();live.ReadAt+=.25;
            Check(Playback.CanSend(paused,live,BatchAction.Resume) &&
                !Playback.CanSend(paused,live,BatchAction.Pause) && !Playback.CanSend(paused,live,BatchAction.Next) &&
                !Playback.CanSend(paused,live,BatchAction.Previous) &&
                !Playback.CanSend(expected,expected,BatchAction.Resume),"resume only a confirmed pause");
            foreach(var action in new[]{BatchAction.None,BatchAction.Check,(BatchAction)999})
                Check(!Playback.CanSend(paused,paused,action) && !Playback.CanSend(expected,expected,action),
                    "non-transport actions rejected");
            foreach(var change in new Action<Track>[] {
                t=>t.CanPlay=false,t=>t.Paused=false,t=>t.Playing=true,t=>t.Position+=.02,t=>t.Position-=.02,
                t=>t.Title="Test B",t=>t.Duration+=.002,t=>t.SessionId++,t=>t.MediaRevision++,
                t=>t.SessionRevision++,t=>t.ReadAt+=4,t=>t.Position=double.NaN
            }) {
                live=Paused();
                change(live);
                Check(!Playback.CanSend(paused,live,BatchAction.Resume) &&
                    !Playback.CanSend(live,paused,BatchAction.Resume),"resume requires unchanged paused recording");
            }
            live=Paused();live.Updated=time.AddSeconds(-1);
            Check(!Playback.CanSend(paused,live,BatchAction.Resume),"resume rejects out-of-order timeline");
            foreach(var t in new[]{Playing(),Paused()}) {
                t.Shuffle=true;
                Check(!Playback.CanSend(t,t,BatchAction.Resume) && !Playback.CanSend(t,t,BatchAction.Next),
                    "shuffle disabled even when unchanged");
                t.Shuffle=false;t.Repeat=true;
                Check(!Playback.CanSend(t,t,BatchAction.Resume) && !Playback.CanSend(t,t,BatchAction.Pause),
                    "repeat disabled even when unchanged");
            }
            var unknown=Paused();unknown.Paused=false;
            Check(!Playback.CommandSettled(paused,Paused()) && !Playback.CommandSettled(paused,unknown) &&
                !Playback.CommandSettled(paused,null) && Playback.CommandSettled(paused,Playing()) &&
                !Playback.CommandSettled(expected,Playing()) && Playback.CommandSettled(expected,Paused()),
                "only confirmed state changes unlock another request");
            foreach(var change in new Action<Track>[] {
                t=>t.SessionId++,t=>t.SessionRevision++,t=>t.MediaRevision++,
                t=>t.Title="Test B",t=>t.Artist="Other",t=>t.Album="Edition",
                t=>t.Playing=false,t=>t.Duration=0,t=>t.Duration+=1,t=>t.Duration+=.08,t=>t.Position=0,
                t=>t.Position+=20,t=>t.Updated=time.AddSeconds(-1),t=>t.ReadAt+=4,
                t=>t.Shuffle=true,t=>t.Repeat=true,t=>t.Position=double.NaN
            }) {
                live=Playing(.25);
                change(live);
                Check(!Playback.CanSend(expected,live,BatchAction.Pause) && !Playback.CanSend(expected,live,BatchAction.Next) &&
                    !Playback.CanSend(expected,live,BatchAction.Previous),
                    "session, recording, capability, progress or revision changed");
            }

            Track Restart() {
                var t=Playing(.42);
                t.Position=.25;
                return t;
            }
            live=Restart();
            Check(Playback.PreviousRestarted(expected,live) &&
                Playback.CommandSettled(expected,live,BatchAction.Previous) &&
                !Playback.CanSend(expected,live,BatchAction.Previous),
                "a confirmed restart acknowledges Previous but cannot authorize stale dispatch");
            foreach(var action in new[]{BatchAction.Next,BatchAction.Pause,BatchAction.Resume,BatchAction.None})
                Check(!Playback.CommandSettled(expected,live,action),"a rewind unlocks Previous only");
            Check(!Playback.PreviousRestarted(null,live) && !Playback.PreviousRestarted(expected,null) &&
                !Playback.PreviousRestarted(expected,Playing(.42)),"missing and ordinary progress are not restarts");
            foreach(var change in new Action<Track>[] {
                t=>t.CanPrevious=false,t=>t.Playing=false,t=>t.Paused=true,t=>t.Shuffle=true,t=>t.Repeat=true,
                t=>t.SessionId++,t=>t.SessionRevision++,t=>t.MediaRevision++,t=>t.Duration=0,t=>t.Duration+=.002,
                t=>t.Title="Test B",t=>t.Artist="Other",t=>t.Album="Another release",
                t=>t.ReadAt=expected.ReadAt,t=>t.ReadAt+=3,t=>t.Updated=time,t=>t.Updated=time.AddSeconds(-1),
                t=>t.Position=-.25,t=>t.Position=2,t=>t.Position=double.NaN
            }) {
                live=Restart();
                change(live);
                Check(!Playback.PreviousRestarted(expected,live),"reject ambiguous or stale rewind samples");
            }
            foreach(var change in new Action<Track>[] {
                t=>t.Position=2.9,t=>t.Position=t.Duration-1,t=>t.CanPrevious=false,t=>t.Playing=false,
                t=>t.SessionId=0,t=>t.Position=double.NaN
            }) {
                var sent=Playing();
                change(sent);
                Check(!Playback.PreviousRestarted(sent,Restart()),"restart requires a valid mid-track Previous");
            }
            var early=Playing();early.Position=3;
            live=Restart();live.Position=1.25;
            Check(!Playback.PreviousRestarted(early,live),"small backward jumps cannot acknowledge Previous");
            expected.Position=expected.Duration-.1;
            Check(!Playback.CanSend(expected,expected,BatchAction.Pause),"near the natural track boundary");
            expected=Playing();
            expected.SessionId=0;
            Check(!Playback.CanSend(expected,expected,BatchAction.Next) && !Playback.CanSend(null,null,BatchAction.Resume),
                "missing or unbound sample");
        }

        public static void Run()
        {
            BatchChecks();
            Track Sample(double p,double duration=240,bool playing=true)=>new Track {
                Position=p,Duration=duration,Playing=playing,Rate=1.25,
                Updated=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero).AddSeconds(p)
            };
            var cache=new PlaybackMetadata();
            var first=Track.From("Test A","Artist","Album");
            int reads=0;
            for(int i=0;i<144;i++) {
                var sample=Sample(i*.42);
                bool refresh=cache.NeedsRead(sample,0,i*.42);
                if(refresh)reads++;
                var result=cache.Apply(sample,refresh?first:null,0,i*.42);
                Check(result.Key==first.Key && result.Position==i*.42 &&
                    result.Updated==new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero).AddSeconds(i*.42) && result.Rate==1.25,"fresh timeline");
                result.Title="changed by consumer";
            }
            Check(reads==12,"periodic identity refresh");
            Check(cache.NeedsRead(Sample(61),1,60.1),"media event");
            Check(cache.NeedsRead(Sample(61,265),0,60.1),"duration change");
            Check(cache.NeedsRead(Sample(61,240,false),0,60.1),"pause");
            Check(cache.NeedsRead(Sample(0),0,60.1),"repeat or skip");
            cache.Apply(Sample(0),first,0,60.1);
            Check(cache.NeedsRead(Sample(.4),0,60.5),"timeline arrived before the new metadata");
            var second=Track.From("Test B","Artist","Album");
            var updated=cache.Apply(Sample(.4),second,1,60.5);
            Check(updated.Title=="Test B" && updated.Position==.4 &&
                !cache.NeedsRead(Sample(.8),1,60.9),"switch completed");
            Check(new PlaybackMetadata().NeedsRead(Sample(.8),1,60.9),"new session");
            var stopped=Sample(3,240,false);
            cache.Apply(stopped,second,1,61);
            var paused=Sample(3,240,false);paused.Paused=true;
            Check(cache.NeedsRead(paused,1,61.1),"distinguish paused from stopped");
            Console.WriteLine("PASS metadata cache, progress, session identity and guarded resume, skip and pause");
        }
    }
}

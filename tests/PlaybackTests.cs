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
                Playing=true,CanSkip=true,CanPause=true,SessionId=20,SessionRevision=7,MediaRevision=91,
                ReadAt=5+offset,Updated=time.AddSeconds(offset)
            };
            var expected=Playing();
            var live=Playing(.42);
            live.Position=8;
            Check(Playback.CanSend(expected,live,true) && Playback.CanSend(expected,live,false),
                "normal progress with coarse timestamps");
            live.CanSkip=false;
            Check(!Playback.CanSend(expected,live,false) && Playback.CanSend(expected,live,true),
                "skip capability checked independently");
            live.CanSkip=true;
            live.CanPause=false;
            Check(Playback.CanSend(expected,live,false) && !Playback.CanSend(expected,live,true),
                "pause capability checked independently");
            foreach(var change in new Action<Track>[] {
                t=>t.SessionId++,t=>t.SessionRevision++,t=>t.MediaRevision++,
                t=>t.Title="Test B",t=>t.Artist="Other",t=>t.Album="Edition",
                t=>t.Playing=false,t=>t.Duration=0,t=>t.Duration+=1,t=>t.Duration+=.08,t=>t.Position=0,
                t=>t.Position+=20,t=>t.Updated=time.AddSeconds(-1),t=>t.ReadAt+=4,
                t=>t.Shuffle=true,t=>t.Repeat=true,t=>t.Position=double.NaN
            }) {
                live=Playing(.25);
                change(live);
                Check(!Playback.CanSend(expected,live,true) && !Playback.CanSend(expected,live,false),
                    "session, recording, capability, progress or revision changed");
            }
            expected.Position=expected.Duration-.1;
            Check(!Playback.CanSend(expected,expected,true),"near the natural track boundary");
            expected=Playing();
            expected.SessionId=0;
            Check(!Playback.CanSend(expected,expected,false) && !Playback.CanSend(null,null,true),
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
            Console.WriteLine("PASS metadata cache, progress, session identity and guarded batch conditions");
        }
    }
}

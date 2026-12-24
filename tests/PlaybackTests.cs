using System;

namespace AirLyrics
{
    internal static class PlaybackTests
    {
        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("Playback metadata: "+name);
        }

        public static void Run()
        {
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
            Console.WriteLine("PASS metadata cache, fresh progress, media change, timeline reset and fallback refresh");
        }
    }
}

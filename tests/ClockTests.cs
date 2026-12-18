using System;

namespace AirLyrics
{
    internal static class ClockTests
    {
        static void Near(double actual,double expected,string name)
        {
            if(Math.Abs(actual-expected)>.0001) throw new Exception(name+" "+actual+" vs "+expected);
        }
        public static void Run()
        {
            double now=0;
            var origin=new DateTimeOffset(2025,1,1,0,0,0,TimeSpan.Zero);
            var clock=new PlayClock(()=>now,()=>origin.AddSeconds(now));
            Track Sample(double seconds,double updated,bool playing=true,string title="A",double rate=1)
            {
                var t=Track.From(title,"Artist","");
                t.Position=seconds;t.Duration=800;t.Rate=rate;t.Playing=playing;
                t.Updated=origin.AddSeconds(updated);
                clock.Sync(t);
                return t;
            }
            int skips=0;
            double previous=0;
            for(int i=0;i<600;i++) {
                // Truncated reports jump by two every ~45 seconds. Vary polling latency
                // independently and re-read each report just like the overlay.
                double time=i*1.02257, pos=Math.Floor(time);
                if(pos-previous==2)skips++;
                previous=pos;
                now=time+(i%5)*.079;
                var t=Sample(pos,time);
                Near(clock.Seconds,now,"whole-second report");
                now+=.42;
                clock.Sync(t);
                Near(clock.Seconds,now,"repeat poll");
            }
            if(skips<10)throw new Exception("missing simulated jump seconds");
            now=618;Sample(22,617.75);Near(clock.Seconds,22.25,"backward seek");
            now++;Sample(95,618.91);Near(clock.Seconds,95.09,"forward seek");
            now++;Sample(11,618);Near(clock.Seconds,96.09,"stale report");
            now++;Sample(97,now,false);
            now+=12;Near(clock.Seconds,97,"pause");
            Sample(97,now-12);Near(clock.Seconds,97,"stale resume time");
            now+=.5;Near(clock.Seconds,97.5,"resume");
            Sample(100,now,true,"A",2);
            now+=2;Near(clock.Seconds,104,"rate change");
            Sample(0,now,true,"B");Near(clock.Seconds,0,"new song");
            now+=1.02;Sample(1,now,true,"B");Near(clock.Seconds,1.02,"new song report");
            now+=5;Sample(6,now,true,"B");Near(clock.Seconds,6.02,"dropped reports");
            now+=.5;Sample(0,now,true,"B");Near(clock.Seconds,0,"repeat same track");
            now+=2;Sample(799,now,true,"B");
            now+=10;Near(clock.Seconds,800,"clamp to duration");
            double start=now;
            double last=0;
            foreach(double elapsed in new[]{0,.47,.7,.77,1.21,1.58,2.33,3.35,4.38,5.41,6.43,7.45}) {
                now=start+elapsed;
                double pos=elapsed<1?0:elapsed<3?1:Math.Floor(elapsed)-1;
                Sample(pos,now,true,"C");
                if(clock.Seconds<last)throw new Exception("startup rewind");
                last=clock.Seconds;
            }
            Near(last,7.45-.85,"startup stabilized");
            Console.WriteLine("PASS 10-minute clock replay, "+skips+" skips, pause, resume, stale data, seeks, rate, track change and repeat");
        }
    }
}

using System;

namespace AirLyrics
{
    internal static class ClockTests
    {
        static void Near(double actual,double expected,string name)
        {
            if(Math.Abs(actual-expected)>.0001) {
                Console.Error.WriteLine(name+" "+actual+" vs "+expected);
                throw new Exception(name);
            }
        }
        static void CheckCalibration()
        {
            double now=0;
            var origin=new DateTimeOffset(2025,1,1,0,0,0,TimeSpan.Zero);
            var auto=new PlayClock(()=>now,()=>origin.AddSeconds(now));
            var manual=new PlayClock(()=>now,()=>origin.AddSeconds(now)){Automatic=false};
            void Feed(double updated,double position,int title=1,double length=800) {
                var t=Track.From(title.ToString(),"Artist","");
                t.Position=position;t.Duration=length;t.Playing=true;
                t.Updated=origin.AddSeconds(updated);
                auto.Sync(t);
                manual.Sync(t);
            }
            void Require(bool condition,string why) {
                if(!condition){Console.Error.WriteLine(why);throw new Exception(why);}
            }

            // Start in the middle of a quantized second. Small sustained errors
            // used to stay below the seek threshold for the entire track.
            double last=0;
            for(int i=0;i<160;i++) {
                double time=i*1.023;
                double truth=31.77+time;
                now=time+i%4*.087;
                Feed(time,Math.Floor(truth));
                double measured=auto.Seconds;
                Require(measured>=last,"mid-track rewind");
                last=measured;
                if(i>18)Require(Math.Abs(measured-now-31.77)<.05,"lost initial phase "+(measured-now));
            }
            Near(manual.Seconds,now+31,"manual mode isolation");
            double keep=auto.Seconds;
            auto.Automatic=false;
            Near(auto.Seconds,keep,"disable while playing");
            auto.Automatic=true;
            Near(auto.Seconds,keep,"enable while playing");

            // A provisional zero duration followed by short startup stalls.
            now=200;
            Feed(now,0,2,0);
            Near(auto.Seconds,0,"no phase leakage");
            now+=.08;Feed(now,0,2);
            Near(auto.Seconds,.08,"duration hydration");
            last=auto.Seconds;
            for(int i=0;i<130;i++) {
                double time=1.27+i*1.023;
                now=200+time+.18;
                Feed(200+time,Math.Floor(time-1),2);
                Require(auto.Seconds>=last,"buffered start rewind");
                last=auto.Seconds;
                if(i>=6)Require(Math.Abs(last-(now-201))<(i>=36 ? .045 : .25),"startup convergence "+i+" "+(last-(now-201)));
            }
            // A small drift appears *after* the first calibration. The clock must
            // catch both directions without cumulative lag or a redraw jump.
            foreach(double direction in new[]{1.0,-1.0}) {
                double begin=now+5;
                int song=direction>0?3:4;
                double max=0;
                for(int i=0;i<250;i++) {
                    double t=i*1.023;
                    double drift=direction*Math.Min(.72,Math.Max(0,t-45)*.009);
                    now=begin+t;
                    double previous=auto.Seconds;
                    Feed(now,Math.Floor(t+drift),song);
                    if(i>0)Near(auto.Seconds,previous,"continuous slew");
                    if(i>=180)max=Math.Max(max,Math.Abs(auto.Seconds-t-drift));
                }
                Require(max<.06,"did not settle after in-song drift "+direction+" peak "+max);
            }
            // Repeated polls and a single outlier are not independent evidence.
            now+=5;Feed(now,0,5);
            double zero=now;
            for(int i=1;i<=8;i++) {
                now=zero+i;
                Feed(now,i==4?5:i,5);
                for(int j=0;j<6;j++) {now+=.06;Feed(zero+i,i==4?5:i,5);}
                Near(auto.Seconds,now-zero,"outlier filtered");
            }
            now+=4;Feed(now,13.35,6);
            now+=1;Feed(now,14.61,6);
            Near(auto.Seconds,14.35,"fractional correction has no jump");
            now+=2;Near(auto.Seconds,16.61,"fractional correction converged");
            now+=4;Feed(now,5,7);
            now+=2;Feed(now,5,7);
            double held=auto.Seconds;
            for(int i=0;i<5;i++) {
                now++;
                Feed(now,5,7);
                Near(auto.Seconds,held,"do not run or rewind during buffering");
            }
            now++;Feed(now,6,7);
            Near(auto.Seconds,held,"resume without jumping");
            now+=6;Feed(now,12,7);
            Near(auto.Seconds,12,"recover after buffering");
            auto.Reset();Near(auto.Seconds,0,"missing session");
            var transition=new LyricTransition();
            transition.Align(45,1,.9,1.005);
            Near(transition.Read(45,1),46*1.005+.9,"preserve word mid-upgrade");
            Near(transition.Read(45,1),46*1.005+.9,"transition holds on pause");
            Near(transition.Read(52,1),53,"remove transition but keep manual advance");
            transition.Align(52,1,-.8,1);
            transition.Reset();
            Near(transition.Read(4,1),5,"clear transition on seek");
            Console.WriteLine("PASS automatic phase recovery, drift in both directions, startup, outliers, manual mode, source transitions");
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
            // Once buffered startup reports settle, these observations place
            // the playhead between 6.12 and 7.0. Check the center, not an
            // implementation-specific jump on a particular poll.
            if(last<6.4 || last>6.8)throw new Exception("startup stabilized "+last);
            CheckCalibration();
            Console.WriteLine("PASS 10-minute clock replay, "+skips+" skips, pause, resume, stale data, seeks, rate, track change and repeat");
        }
    }
}

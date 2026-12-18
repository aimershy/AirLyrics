using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace AirLyrics
{
    // Project each fresh report back to a common origin. If a whole-second
    // report reads p at u, the true position at u is in [p,p+1). Intersect
    // those bounds instead of smoothing the player's 0/1/2-second increments.
    internal sealed class PhaseWindow
    {
        readonly List<(double At,double Origin)> samples=new List<(double,double)>();
        public void Reset()=>samples.Clear();

        public double Estimate(double instant,double sample,double rate,double prediction)
        {
            double elapsed=instant*rate;
            samples.Add((instant,sample-elapsed));
            while(samples.Count>80 || instant-samples[0].At>60)samples.RemoveAt(0);
            while(samples.Count>=3) {
                double min=double.PositiveInfinity,secondMin=min;
                double max=double.NegativeInfinity,secondMax=max;
                foreach(var item in samples) {
                    double point=item.Origin;
                    if(point<min) {secondMin=min;min=point;}
                    else if(point<secondMin)secondMin=point;
                    if(point>max) {secondMax=max;max=point;}
                    else if(point>secondMax)secondMax=point;
                }
                // One isolated packet cannot move the clock. A sustained
                // discrepancy makes the older part of the window obsolete.
                if(secondMin-min>.075)min=secondMin;
                if(max-secondMax>.075)max=secondMax;
                double lower=max+elapsed, upper=min+1+elapsed;
                if(lower>upper+.055) {
                    samples.RemoveAt(0);
                    continue;
                }
                // A valid anchor stays put even as the bounds get narrower.
                // Only a measured contradiction produces a new target.
                double margin=upper-lower<.10 ? .012 : .035;
                if(prediction>=lower-margin && prediction<=upper+margin)return prediction;
                // The first few zero notifications can be loading time. If two
                // successive reports disprove that start, seed from that pair.
                double recent=samples[samples.Count-2].Origin+elapsed;
                if(instant-samples[0].At<8 && Math.Abs(sample-recent)<.09 &&
                   ((prediction>sample+1.15 && prediction>recent+1.15) ||
                    (prediction<sample-.15 && prediction<recent-.15))) {
                    samples.RemoveRange(0,samples.Count-2);
                    return (recent+sample+1)*.5;
                }
                return (lower+upper)*.5;
            }
            return prediction;
        }
    }

    // A late, verified reference may retime an entire transcript. First show the
    // same word under the new mapping, then remove the difference as music plays.
    internal sealed class LyricTransition
    {
        double at,offset;
        public void Reset()=>offset=0;
        public void Align(double media,double manual,double shift,double scale)
        {
            double previous=Read(media,manual);
            offset=previous*scale+shift-(media+manual);
            at=media;
        }
        public double Read(double media,double manual)
        {
            double progress=Math.Max(0,media-at);
            return media+manual+Math.Sign(offset)*Math.Max(0,Math.Abs(offset)-progress*.20);
        }
    }

    internal sealed class PlayClock
    {
        readonly Func<double> now;
        readonly Func<DateTimeOffset> utcNow;
        readonly PhaseWindow window=new PhaseWindow();
        double anchor, at, rate, length, correction;
        int suspect;
        Track last;
        bool automatic=true;
        public PlayClock(Func<double> timer=null, Func<DateTimeOffset> utc=null)
        {
            now=timer ?? (()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency);
            utcNow=utc ?? (()=>DateTimeOffset.UtcNow);
        }

        public bool Automatic {
            get=>automatic;
            set {
                if(value==automatic)return;
                automatic=value;
                double instant=now();
                SetAnchor(instant,Position(instant),rate);
            }
        }
        public void Reset()
        {
            last=null;
            length=0;
            SetAnchor(now(),0,0);
        }
        void SetAnchor(double instant,double position,double speed)
        {
            window.Reset();
            suspect=0;correction=0;
            at=instant;anchor=position;rate=speed;
        }
        // Slew toward the target in playback seconds, independently of poll
        // frequency. Holding the target fixed avoids reapplying a correction.
        double Position(double instant) {
            double elapsed=Math.Max(0,instant-at)*rate;
            double limit=automatic ? .22 : .35;
            return Math.Max(0,anchor+elapsed+
                Math.Sign(correction)*Math.Max(0,Math.Abs(correction)-elapsed*limit));
        }
        void Steer(double instant,double target)
        {
            correction=Position(instant)-target;
            at=instant;
            anchor=target;
        }
        public double Seconds {
            get {
                double p=Position(now());
                return length>0 ? Math.Min(p,length) : p;
            }
        }
        // Return true only for a discontinuity, so lyric-source transitions
        // can also be cleared on skips, repeats and explicit seeks.
        public bool Sync(Track t)
        {
            bool same=t.SameRecording(last);
            bool running=same && t.Playing && last.Playing && t.Rate==last.Rate;
            if(running && t.Updated<last.Updated)return false;
            if(t.Duration>0 || !same)length=t.Duration;
            if(same && t.Position==last.Position && t.Updated==last.Updated &&
                t.Playing==last.Playing && t.Rate==last.Rate)return false;
            double instant=now();
            double age=(utcNow()-t.Updated).TotalSeconds;
            // A resume can still carry the pre-pause timestamp.
            if(age<0 || age>Math.Max(30,t.Duration) ||
               (same && !last.Playing && t.Updated<=last.Updated))age=0;
            double sample=t.Position+(t.Playing?age*t.Rate:0);
            bool whole=t.Position==Math.Truncate(t.Position);
            double predicted=anchor+rate*(instant-at);
            double error=sample-predicted;
            // Some buffering notifications still say Playing. Hold the displayed
            // word while new timestamps keep reporting a stationary position.
            if(automatic && running && t.Position==last.Position && (rate==0 || error< -1.8)) {
                if(rate!=0)SetAnchor(instant,Position(instant),0);
                last=t;
                return false;
            }
            bool jump=!same || (running && (Math.Abs(error)>=2.1 ||
                (t.Position==0 && last.Position>=1)));
            if(running && rate==0 && !jump) {
                double held=Position(instant);
                SetAnchor(instant,sample,t.Rate);
                correction=held-sample;
                if(whole)window.Estimate(instant,sample,rate,sample);
            } else if(!running || jump || (!automatic && t.Position<last.Position)) {
                SetAnchor(instant,sample,t.Playing?t.Rate:0);
                if(automatic && t.Playing && whole)window.Estimate(instant,sample,rate,sample);
            } else if(automatic) {
                // Sub-second positions are already precise, and should never
                // be rounded to the whole-second player's interval.
                if(!whole)window.Reset();
                double target=whole ? window.Estimate(instant,sample,rate,predicted) : sample;
                if(Math.Abs(target-predicted)>.012)Steer(instant,target);
            } else {
                // Manual mode keeps the previous coarse seek/buffering guard.
                double tolerance=whole && last.Position==Math.Truncate(last.Position)?1.12:.08;
                if(Math.Abs(error)<=tolerance)suspect=0;
                else if(!whole || suspect==Math.Sign(error)) {
                    Steer(instant,sample+(whole && error<0 ? .5 : 0));
                    suspect=0;
                } else suspect=Math.Sign(error);
            }
            last=t;
            return jump;
        }
    }
}

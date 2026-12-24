using System;
using System.Collections.Generic;
using System.Threading;

namespace AirLyrics
{
    internal enum BatchAction { None, Check, Next, Pause }
    internal enum BatchStage {
        Waiting, SendingNext, AwaitingTrack, SendingPause, AwaitingPause,
        Stopped, Paused, NoPause, Changed, Lost, Modes, Loop, End, Limit, NoNext, Stalled, Interrupted
    }

    // An explicit, non-persistent run. Only the UI thread advances it. A successful
    // Next is a request, not an acknowledgement that the next track is playing.
    internal sealed class QueueBatch
    {
        const double WaitSeconds=20, TransitionSeconds=10;
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
        readonly long session;
        Track current;
        double started,stable,probeAt,commandAt,lastSample;
        int samples;
        bool confirmed;
        internal int Count {get;private set;}
        internal BatchStage Stage {get;private set;}
        internal bool Active=>Stage==BatchStage.Waiting || Stage==BatchStage.SendingNext ||
            Stage==BatchStage.AwaitingTrack || Stage==BatchStage.SendingPause || Stage==BatchStage.AwaitingPause;
        internal bool Checking {get;private set;}
        internal int Index {get;private set;}
        internal int Remaining(double now)=>(int)Math.Ceiling(Math.Max(0,WaitSeconds-(now-started)));

        internal QueueBatch(Track first,double now)
        {
            session=first.SessionId;
            Begin(first,now);
        }

        void Begin(Track track,double now)
        {
            Stage=BatchStage.Waiting;
            current=track;
            lastSample=started=stable=now;
            probeAt=now+.8;
            samples=0;
            Invalidate();
            if(track.Shuffle || track.Repeat)Stage=BatchStage.Modes;
            else if(!seen.Add(track.Key))Stage=BatchStage.Loop;
        }

        internal void Stop(BatchStage reason=BatchStage.Stopped) {Stage=reason;Checking=false;}

        // A cache read authorizes just this lookup generation. A late result
        // from a cancelled request must not even clear a newer read in progress.
        internal void Invalidate()
        {
            if(Stage!=BatchStage.Waiting)return;
            Index++;Checking=false;confirmed=false;
        }

        internal BatchAction Observe(Track sample,double now)
        {
            if(!Active || Stage==BatchStage.SendingNext || Stage==BatchStage.SendingPause)
                return BatchAction.None;
            if(now-lastSample>7) {Stop(BatchStage.Interrupted);return BatchAction.None;}
            if(sample==null) {
                Invalidate();
                if(now-lastSample>=3)Stop(BatchStage.Lost);
                return BatchAction.None;
            }
            lastSample=now;
            if(sample.SessionId!=session)Stop(BatchStage.Lost);
            else if(sample.Shuffle || sample.Repeat)Stop(BatchStage.Modes);
            if(!Active)return BatchAction.None;
            if(Stage==BatchStage.AwaitingPause) {
                if(!sample.SameRecording(current))Stop(BatchStage.Changed);
                else if(!sample.Playing)Stop(BatchStage.Paused);
                else if(now-commandAt>=4)Stop(BatchStage.NoPause);
                return BatchAction.None;
            }
            if(Stage==BatchStage.AwaitingTrack) {
                // A media transition may expose an empty/paused session, then a
                // new duration with the old title. None of these authorize a skip.
                if(now-commandAt>=TransitionSeconds)Stop(BatchStage.Stalled);
                else if(!sample.Playing) {
                    if(now-commandAt>=3)Stop(BatchStage.Stalled);
                } else if(sample.Key!=current.Key)Begin(sample,now);
                return BatchAction.None;
            }
            if(!sample.Playing)Stop(BatchStage.Stopped);
            else if(sample.Key!=current.Key)Stop(BatchStage.Changed);
            if(!Active)return BatchAction.None;

            // A new title can briefly arrive with the last song's duration.
            // Once settled, never apply the old deadline to a different master.
            if(!current.SameRecording(sample) && now-started>2) {
                Stop(BatchStage.Changed);
                return BatchAction.None;
            }
            if(Sources.CacheKey(sample)!=Sources.CacheKey(current)) {
                Invalidate();
                samples=0;stable=now;probeAt=now+.8;
            } else if(sample.MediaRevision!=current.MediaRevision ||
                sample.SessionRevision!=current.SessionRevision)Invalidate();
            current=sample;
            samples++;
            bool valid=sample.Duration>0 && !string.IsNullOrWhiteSpace(sample.Title);
            bool nearEnd=valid && sample.Duration-sample.Position<=Math.Max(3,3*sample.Rate);
            if(confirmed && valid && samples>=2 && now-stable>=1.5) {
                Checking=false;Count++;
                if(!sample.CanSkip)Stop(BatchStage.End);
                else if(Count>=4096)Stop(BatchStage.Limit);
                else {
                    Stage=BatchStage.SendingNext;
                    return BatchAction.Next;
                }
                return BatchAction.None;
            }
            if(now-started>=WaitSeconds || nearEnd) {
                Checking=false;
                if(!sample.CanPause) {Stop(BatchStage.NoPause);return BatchAction.None;}
                Stage=BatchStage.SendingPause;
                return BatchAction.Pause;
            }
            if(valid && !Checking && now>=probeAt && samples>=2 && now-stable>=1.5) {
                Checking=true;
                return BatchAction.Check;
            }
            return BatchAction.None;
        }

        internal void Checked(int index,double now,bool saved=false)
        {
            if(!Checking || index!=Index || Stage!=BatchStage.Waiting)return;
            confirmed=saved;
            Checking=false;
            probeAt=now+.85;
        }

        internal void CommandFinished(bool accepted,double now)
        {
            if(Stage==BatchStage.SendingPause) {
                if(!accepted)Stop(BatchStage.NoPause);
                else { Stage=BatchStage.AwaitingPause;lastSample=commandAt=now; }
            }
            else if(Stage==BatchStage.SendingNext) {
                if(!accepted)Stop(BatchStage.NoNext);
                else {Stage=BatchStage.AwaitingTrack;lastSample=commandAt=now;}
            }
        }
    }

    internal sealed partial class Sources
    {
        // A line shown by the overlay could come from an import or a provider.
        // For automatic advancement require a known recording, the matching ID
        // and actual usable word timing read back from the private cache.
        internal bool BatchSaved(Track t,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(t==null || t.Duration<=0 || string.IsNullOrWhiteSpace(t.Title) ||
                string.IsNullOrWhiteSpace(t.Artist))return false;
            string id=RememberedId(t);
            if(string.IsNullOrEmpty(id))return false;
            lock(cacheGate) {
                token.ThrowIfCancellationRequested();
                if(!cacheEnabled || wordCache==null)return false;
                var saved=wordCache.Load(id);
                return saved?.Id==id && FitsVerified(t,saved) && WordQuality.Credible(saved);
            }
        }
    }
}

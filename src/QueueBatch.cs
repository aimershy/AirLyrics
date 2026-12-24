using System;
using System.Collections.Generic;
using System.Threading;

namespace AirLyrics
{
    internal enum SavedLyrics { None, Line, Word }
    internal enum BatchAction { None, Check, Next, Pause, Resume }
    internal enum BatchStartMode {
        CacheOff, CacheBusy, NoSession, NoDuration, Modes, ManualPlay, Ready, Resume, Busy
    }
    internal enum BatchStage {
        ReadyToResume, SendingResume, AwaitingResume, NoResume,
        Waiting, SendingNext, AwaitingTrack, SendingPause, AwaitingPause,
        Stopped, Paused, NoPause, Changed, Lost, Modes, Loop, End, Limit, NoNext, Stalled, Interrupted
    }

    // An explicit, non-persistent run. Only the UI thread advances it. A successful
    // Next is a request, not an acknowledgement that the next track is playing.
    internal sealed class QueueBatch
    {
        const double WaitSeconds=20, FinalReadBudget=2, TransitionSeconds=10, SettleSeconds=1.5;
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
        readonly List<BatchMiss> missed=new List<BatchMiss>();
        readonly long session;
        Track current;
        double started,stable,probeAt,commandAt,lastSample;
        int samples;
        SavedLyrics proof;
        internal bool AutoSkip {get;}
        internal IReadOnlyList<BatchMiss> Missed {get;}
        internal bool HasLines=>proof==SavedLyrics.Line;
        internal int Count {get;private set;}
        internal BatchStage Stage {get;private set;}
        internal bool Active=>Stage==BatchStage.ReadyToResume || Stage==BatchStage.SendingResume ||
            Stage==BatchStage.AwaitingResume || Stage==BatchStage.Waiting || Stage==BatchStage.SendingNext ||
            Stage==BatchStage.AwaitingTrack || Stage==BatchStage.SendingPause || Stage==BatchStage.AwaitingPause;
        internal bool Checking {get;private set;}
        internal bool FinalCheck {get;private set;}
        internal int Index {get;private set;}
        internal int Remaining(double now)=>(int)Math.Ceiling(Math.Max(0,WaitSeconds-(now-started)));

        internal static BatchStartMode Entry(Track sample,bool enabled,bool cacheReady,bool busy)
        {
            if(busy)return BatchStartMode.Busy;
            if(!enabled)return BatchStartMode.CacheOff;
            if(!cacheReady)return BatchStartMode.CacheBusy;
            if(sample==null || sample.SessionId<=0 || string.IsNullOrWhiteSpace(sample.Title))
                return BatchStartMode.NoSession;
            if(!(sample.Duration>0))return BatchStartMode.NoDuration;
            if(sample.Shuffle || sample.Repeat)return BatchStartMode.Modes;
            if(sample.Playing && !sample.Paused)return BatchStartMode.Ready;
            if(sample.Paused && !sample.Playing && sample.CanPlay &&
                sample.Position>=0 && sample.Position<sample.Duration-.25)return BatchStartMode.Resume;
            return BatchStartMode.ManualPlay;
        }

        internal QueueBatch(Track first,double now,BatchStartMode choice=BatchStartMode.Ready,bool autoSkip=false)
        {
            AutoSkip=autoSkip;
            Missed=missed.AsReadOnly();
            session=first.SessionId;
            var actual=Entry(first,true,true,false);
            if(actual==BatchStartMode.Modes)Stop(BatchStage.Modes);
            else if(actual!=choice)Stop(BatchStage.Changed);
            else if(choice==BatchStartMode.Ready)Begin(first,now);
            else if(choice==BatchStartMode.Resume) {
                // Only an explicit click on Resume may ever enter this stage.
                // Do not count the 20-second lookup budget until playback starts.
                current=first;
                lastSample=started=now;
                Stage=BatchStage.ReadyToResume;
            } else Stop();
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
            // A rematch or a new media revision during the last read must not
            // spend the previous request's timeout as permission to skip.
            if(FinalCheck || lastSample-started>=WaitSeconds-SettleSeconds) {samples=0;stable=lastSample;}
            Index++;Checking=FinalCheck=false;proof=SavedLyrics.None;
        }

        BatchAction Advance(Track sample)
        {
            Checking=false;
            if(!sample.CanSkip)Stop(BatchStage.End);
            else if(Count+missed.Count>=4096)Stop(BatchStage.Limit);
            else {
                Stage=BatchStage.SendingNext;
                return BatchAction.Next;
            }
            return BatchAction.None;
        }

        internal BatchAction Observe(Track sample,double now)
        {
            if(!Active || Stage==BatchStage.SendingResume || Stage==BatchStage.SendingNext || Stage==BatchStage.SendingPause)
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
            if(Stage==BatchStage.ReadyToResume || Stage==BatchStage.AwaitingResume) {
                bool pending=Stage==BatchStage.ReadyToResume;
                if(Sources.CacheKey(sample)!=Sources.CacheKey(current))Stop(BatchStage.Changed);
                else if((pending && now-started>3) || (!pending && now-commandAt>=5))
                    Stop(BatchStage.NoResume);
                else if(sample.Playing && !sample.Paused)Begin(sample,now);
                else if(pending) {
                    // Revalidate against the *clicked* sample, not just the
                    // latest poll. Don't queue a request for a later track.
                    if(!Playback.CanSend(current,sample,BatchAction.Resume))Stop(BatchStage.NoResume);
                    else {
                        Stage=BatchStage.SendingResume;
                        return BatchAction.Resume;
                    }
                }
                return BatchAction.None;
            }
            if(Stage==BatchStage.AwaitingPause) {
                if(!sample.SameRecording(current))Stop(BatchStage.Changed);
                else if(sample.Paused)Stop(BatchStage.Paused);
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
            if(!sample.Playing || sample.Paused)Stop(BatchStage.Stopped);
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
            bool settled=valid && samples>=2 && now-stable>=SettleSeconds;
            bool due=now-started>=WaitSeconds;
            bool inBudget=now-started<WaitSeconds+FinalReadBudget;
            // Lines may advance only on the fresh read at the deadline. A previous
            // observation (even 100 ms earlier) cannot authorize that command.
            bool accepted=proof==SavedLyrics.Word || (proof==SavedLyrics.Line && due && FinalCheck && !Checking);
            if(accepted && settled && (!FinalCheck || inBudget)) {
                Count++;
                return Advance(sample);
            }
            if(due && !nearEnd && settled && inBudget) {
                if(!FinalCheck) {
                    // Supersede even a pending lookup. The final check is disk only,
                    // so a hung provider cannot delay the decision or race the result.
                    // Keep earlier line evidence for reporting if this read
                    // hangs. Only its own callback can qualify lines for Next.
                    Index++;
                    FinalCheck=Checking=true;
                    return BatchAction.Check;
                }
                if(Checking)return BatchAction.None;
            }
            if(due || nearEnd) {
                bool finalMiss=due && settled && FinalCheck && (!Checking || !inBudget);
                Checking=false;
                if(proof==SavedLyrics.None && ((due && settled) || nearEnd)) {
                    missed.Add(new BatchMiss(sample));
                    if(AutoSkip && finalMiss && !nearEnd)return Advance(sample);
                }
                if(!sample.CanPause) {Stop(BatchStage.NoPause);return BatchAction.None;}
                Stage=BatchStage.SendingPause;
                return BatchAction.Pause;
            }
            if(settled && !Checking && now>=probeAt) {
                Checking=true;
                return BatchAction.Check;
            }
            return BatchAction.None;
        }

        internal void Checked(int index,double now,bool saved=false) =>
            Checked(index,now,saved ? SavedLyrics.Word : SavedLyrics.None);

        internal void Checked(int index,double now,SavedLyrics saved)
        {
            if(!Checking || index!=Index || Stage!=BatchStage.Waiting)return;
            // The deadline can pass between media polls. A late empty result
            // must not erase the last known line copy or authorize its skip.
            if(FinalCheck && now-started>=WaitSeconds+FinalReadBudget && saved==SavedLyrics.None)return;
            proof=saved;
            Checking=false;
            probeAt=now+.85;
        }

        internal void CommandFinished(bool accepted,double now)
        {
            if(Stage==BatchStage.SendingResume) {
                if(!accepted)Stop(BatchStage.NoResume);
                else {Stage=BatchStage.AwaitingResume;lastSample=commandAt=now;}
            }
            else if(Stage==BatchStage.SendingPause) {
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
        // Only credible original words qualify for immediate advancement. The
        // queue may accept an exact original line copy after the full wait.
        internal bool BatchSaved(Track t,CancellationToken token) => BatchCache(t,token)==SavedLyrics.Word;

        internal SavedLyrics BatchCache(Track t,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(t==null || t.Duration<=0 || string.IsNullOrWhiteSpace(t.Title) ||
                string.IsNullOrWhiteSpace(t.Artist))return SavedLyrics.None;
            string id=RememberedId(t);
            if(string.IsNullOrEmpty(id))return SavedLyrics.None;
            lock(cacheGate) {
                token.ThrowIfCancellationRequested();
                if(!cacheEnabled || wordCache==null)return SavedLyrics.None;
                var saved=wordCache.Load(id);
                if(FitsCatalog(t,saved,id) && WordQuality.Credible(saved))return SavedLyrics.Word;
                return FitsCatalog(t,lineCache.Load(id),id) ? SavedLyrics.Line : SavedLyrics.None;
            }
        }
    }
}

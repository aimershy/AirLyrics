using System;
using System.Collections.Generic;
using System.Threading;

namespace AirLyrics
{
    internal enum SavedLyrics { None, Line, Word }
    internal enum BatchAction { None, Check, Next, Pause, Resume, Previous }
    internal enum BatchStartMode {
        CacheOff, CacheBusy, NoSession, NoDuration, Modes, ManualPlay, Ready, Resume, Busy
    }
    internal enum BatchStage {
        ReadyToResume, SendingResume, AwaitingResume, NoResume,
        Waiting, SendingNext, AwaitingTrack, SendingPause, AwaitingPause,
        Stopped, Paused, NoPause, Changed, Lost, Modes, Loop, End, Limit, NoNext, Stalled, Interrupted,
        Rematching, Retried
    }

    // An explicit, non-persistent run. Only the UI thread advances it. A successful
    // Next is a request, not an acknowledgement that the next track is playing.
    internal sealed class QueueBatch
    {
        const double WaitSeconds=20, FinalReadBudget=2, TransitionSeconds=10, SettleSeconds=1.5;
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
        readonly List<BatchMiss> missed=new List<BatchMiss>();
        readonly Dictionary<string,BatchMiss> pending=new Dictionary<string,BatchMiss>(StringComparer.Ordinal);
        readonly Queue<(BatchAction Action,string Key)> steps;
        Track previousSent,restarted;
        bool repeatedPrevious,recorded;
        internal BatchRoute Route {get;}
        internal bool Retry {get;}
        internal int Total {get;}
        internal int Attempts {get;private set;}
        internal bool Passing=>current!=null && Bypass(current);
        internal bool Bypass(Track sample)=>Retry && Route!=null && Active &&
            !pending.ContainsKey(Sources.CacheKey(sample));
        internal bool GoingBack=>previousSent!=null;
        readonly long session;
        Track current;
        double started,stable,probeAt,commandAt,lastSample;
        int samples;
        int savedProgress;
        double nextSave;
        SavedLyrics proof;
        internal bool AutoSkip {get;}
        internal IReadOnlyList<BatchMiss> Missed {get;}
        internal bool HasLines=>proof==SavedLyrics.Line;
        internal int Count {get;private set;}
        internal BatchStage Stage {get;private set;}
        internal bool Active=>Stage==BatchStage.Rematching || Stage==BatchStage.ReadyToResume || Stage==BatchStage.SendingResume ||
            Stage==BatchStage.AwaitingResume || Stage==BatchStage.Waiting || Stage==BatchStage.SendingNext ||
            Stage==BatchStage.AwaitingTrack || Stage==BatchStage.SendingPause || Stage==BatchStage.AwaitingPause;
        internal bool Checking {get;private set;}
        internal bool FinalCheck {get;private set;}
        internal int Index {get;private set;}
        internal int Remaining(double now)=>(int)Math.Ceiling(Math.Max(0,WaitSeconds-(now-started)));

        internal bool ShouldSave(double now)
        {
            if(!Active || missed.Count==0 || now<nextSave)return false;
            int progress=Retry ? Count : Route.Count+missed.Count;
            if(progress==savedProgress)return false;
            savedProgress=progress;
            nextSave=now+15;
            return true;
        }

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

        // Unattempted or interrupted items stay in their original order. Only
        // verified disk readback can remove a row, even when stopping early.
        internal QueueBatch(BatchMiss[] items)
        {
            Retry=true;
            Total=items.Length;
            missed.AddRange(items);
            Missed=missed.AsReadOnly();
            Stage=BatchStage.Rematching;
        }

        internal void Rematched(BatchMiss item,SavedLyrics saved)
        {
            if(Stage!=BatchStage.Rematching || !missed.Contains(item))return;
            Attempts++;
            if(saved!=SavedLyrics.None && missed.Remove(item))Count++;
            if(Attempts==Total)Stop(BatchStage.Retried);
        }

        internal QueueBatch(Track first,double now,BatchStartMode choice=BatchStartMode.Ready,bool autoSkip=false,
            BatchMiss[] retry=null,BatchRoute route=null)
        {
            Retry=retry!=null;
            AutoSkip=autoSkip || Retry;
            Missed=missed.AsReadOnly();
            session=first.SessionId;
            Route=route??new BatchRoute(session);
            if(Retry) {
                Total=retry.Length;
                missed.AddRange(retry);
                steps=Route.Plan(first,retry);
                if(steps==null) {Stop(BatchStage.Changed);return;}
                foreach(var item in retry)pending.Add(item.Key,item);
            }
            var actual=Entry(first,true,true,false);
            if(actual==BatchStartMode.Modes)Stop(BatchStage.Modes);
            else if(actual!=choice)Stop(BatchStage.Changed);
            else if(choice==BatchStartMode.Ready)Begin(first,now);
            else if(choice==BatchStartMode.Resume) {
                // Resume must be indicated on the sheet when the user clicks.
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
            recorded=repeatedPrevious=false;
            previousSent=restarted=null;
            lastSample=started=stable=now;
            probeAt=now+.8;
            samples=0;
            Invalidate();
            if(track.Shuffle || track.Repeat)Stage=BatchStage.Modes;
            else if(!Retry && !seen.Add(track.Key))Stage=BatchStage.Loop;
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

        BatchAction Move(Track sample,BatchAction action)
        {
            bool back=action==BatchAction.Previous;
            if(back ? !sample.CanPrevious : !sample.CanSkip) {
                Stop(Retry ? BatchStage.NoNext : BatchStage.End);
                return BatchAction.None;
            }
            previousSent=back ? sample : null;
            Stage=BatchStage.SendingNext;
            return action;
        }

        void RecordResult(Track sample,bool success)
        {
            if(Retry) {
                string key=Sources.CacheKey(sample);
                if(!pending.TryGetValue(key,out var item))return;
                pending.Remove(key);
                Attempts++;
                if(success)missed.Remove(item);
            }
            else {
                Route.Record(sample);
                if(!success)missed.Add(new BatchMiss(sample));
            }
            if(success)Count++;
        }

        BatchAction Advance(Track sample)
        {
            Checking=false;
            if(Retry) {
                if(pending.Count==0)Stop(BatchStage.Retried);
                else if(steps.Count==0)Stop(BatchStage.Changed);
                else return Move(sample,steps.Peek().Action);
            }
            else if(sample.CanSkip && Count+missed.Count>=4096)Stop(BatchStage.Limit);
            else return Move(sample,BatchAction.Next);
            return BatchAction.None;
        }

        internal BatchAction Observe(Track sample,double now)
        {
            if(!Active || Stage==BatchStage.Rematching || Stage==BatchStage.SendingResume || Stage==BatchStage.SendingNext || Stage==BatchStage.SendingPause)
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
                } else if(sample.Key!=current.Key) {
                    if(!Retry)Begin(sample,now);
                    else if(BatchRoute.Fingerprint(sample)==steps.Peek().Key && !sample.Paused) {
                        steps.Dequeue();
                        Begin(sample,now);
                    }
                    // Wait for the title and duration to agree. If a different
                    // song settles, no further commands are allowed.
                    else if(now-commandAt>=2)Stop(BatchStage.Changed);
                } else if(GoingBack && !repeatedPrevious) {
                    // Some players first rewind the current song. Send one more
                    // Previous only after a confirmed rewind and a fresh poll.
                    if(restarted==null) {
                        if(Playback.PreviousRestarted(previousSent,sample))restarted=sample;
                    } else if(sample.ReadAt>restarted.ReadAt && sample.Position<2.5 &&
                        Playback.CanSend(restarted,sample,BatchAction.Previous)) {
                        repeatedPrevious=true;
                        return Move(sample,BatchAction.Previous);
                    } else Stop(BatchStage.Stalled);
                }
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
                if(Retry) {Stop(BatchStage.Changed);return BatchAction.None;}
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
            if(!Retry && settled && !recorded) {Route.Record(sample);recorded=true;}
            if(Passing) {
                if(nearEnd || due)Stop(BatchStage.Interrupted);
                else if(settled)return Advance(sample);
                return BatchAction.None;
            }
            bool inBudget=now-started<WaitSeconds+FinalReadBudget;
            // Lines may advance only on the fresh read at the deadline. A previous
            // observation (even 100 ms earlier) cannot authorize that command.
            bool accepted=proof==SavedLyrics.Word || (proof==SavedLyrics.Line && due && FinalCheck && !Checking);
            if(accepted && settled && (!FinalCheck || inBudget)) {
                RecordResult(sample,true);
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
                    RecordResult(sample,false);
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

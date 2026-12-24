using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Control;

namespace AirLyrics
{
    internal sealed class Track
    {
        public string Title = "", Artist = "", Album = "";
        public double Duration, Position, Rate = 1;
        public bool Playing, Paused, CanPlay, CanSkip, CanPrevious, CanPause, Shuffle, Repeat;
        public long SessionId;
        internal int SessionRevision,MediaRevision;
        internal double ReadAt;
        public DateTimeOffset Updated;
        public string Key => Title + "\n" + Artist + "\n" + Album;
        public bool SameRecording(Track other) => other!=null && Key==other.Key &&
            (Duration<=0 || other.Duration<=0 || Math.Abs(Duration-other.Duration)<=1.5);
        public string Label => Title + (Artist.Length == 0 ? "" : "  ·  " + Artist);
        public static Track From(string title, string artist, string album)
        {
            string[] fields = Regex.Split(artist ?? "", @"\s*[—–]\s*|\s+-\s+");
            return new Track {
                Title = (title ?? "").Trim(), Artist = fields[0].Trim(),
                Album = !string.IsNullOrWhiteSpace(album) ? album.Trim() : string.Join(" — ", fields.Skip(1)).Trim()
            };
        }
    }

    // Cache identity only. The timeline and playback status belong to this poll,
    // never to the previous track or even the previous sample.
    internal sealed class PlaybackMetadata
    {
        Track identity;
        double expires,position,duration;
        bool playing,paused;
        int revision;

        public bool NeedsRead(Track sample,int current,double now) =>
            identity==null || revision!=current || now>=expires || playing!=sample.Playing || paused!=sample.Paused ||
            sample.Position+.1<position || Math.Abs(duration-sample.Duration)>.1;

        public Track Apply(Track sample,Track fresh,int current,double now)
        {
            if(fresh!=null) {
                // Sometimes the new timeline precedes the title. Verify once
                // again on the next poll if the old title survived a reset.
                bool reset=identity!=null && fresh.Key==identity.Key &&
                    (sample.Position+.1<position || Math.Abs(duration-sample.Duration)>.1);
                identity=fresh;
                revision=current;
                expires=reset ? now : now+5;
            }
            sample.Title=identity.Title;
            sample.Artist=identity.Artist;
            sample.Album=identity.Album;
            position=sample.Position;
            duration=sample.Duration;
            playing=sample.Playing;
            paused=sample.Paused;
            return sample;
        }
    }

    internal sealed class Playback : IDisposable
    {
        const string AppleFamily="AppleInc.AppleMusicWin_nzyj5cx40ttqa!";
        const int CommandTimeoutMs=2500;
        static long nextSessionId;
        long sessionId;
        GlobalSystemMediaTransportControlsSessionManager manager;
        GlobalSystemMediaTransportControlsSession player;
        PlaybackMetadata metadata=new PlaybackMetadata();
        Track lastSample;
        sealed class PendingCommand
        {
            internal readonly Track Sample;
            internal readonly BatchAction Action;
            internal PendingCommand(Track sample,BatchAction action) {Sample=sample;Action=action;}
        }
        volatile PendingCommand issued;
        Task<bool> command;
        int revision,sessions,selected,reading;
        double scanAt;
        bool watching;
        volatile bool disposed;
        static double Now=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;

        void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender,SessionsChangedEventArgs args) =>
            Interlocked.Increment(ref sessions);
        void MetadataChanged(GlobalSystemMediaTransportControlsSession sender,MediaPropertiesChangedEventArgs args) =>
            Interlocked.Increment(ref revision);

        void Select(GlobalSystemMediaTransportControlsSession next)
        {
            if(player==next)return;
            if(player!=null)try {player.MediaPropertiesChanged-=MetadataChanged;}catch {}
            player=next;
            sessionId=player==null ? 0 : Interlocked.Increment(ref nextSessionId);
            metadata=new PlaybackMetadata();
            if(player!=null)player.MediaPropertiesChanged+=MetadataChanged;
        }

        static Track Timeline(GlobalSystemMediaTransportControlsSession session)
        {
            var info=session.GetPlaybackInfo();
            var time=session.GetTimelineProperties();
            var controls=info.Controls;
            double rate=info.PlaybackRate??1;
            return new Track {
                Position=Math.Max(0,time.Position.TotalSeconds),
                Duration=Math.Max(0,time.EndTime.TotalSeconds),
                Updated=time.LastUpdatedTime,
                Playing=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                Paused=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused,
                CanPlay=controls?.IsPlayEnabled==true,
                CanSkip=controls?.IsNextEnabled==true,
                CanPrevious=controls?.IsPreviousEnabled==true,
                CanPause=controls?.IsPauseEnabled==true,
                Shuffle=info.IsShuffleActive??false,
                Repeat=(info.AutoRepeatMode??Windows.Media.MediaPlaybackAutoRepeatMode.None)
                    !=Windows.Media.MediaPlaybackAutoRepeatMode.None,
                Rate=rate>0 && rate<=4 ? rate : 1
            };
        }

        public async Task<Track> Read()
        {
            if(disposed || Interlocked.Exchange(ref reading,1)!=0)return null;
            try {
                lastSample=null;
                if(disposed)return null;
                if(manager==null)manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if(disposed)return null;
                if(!watching) {
                    manager.SessionsChanged+=SessionChanged;
                    watching=true;
                }
                int generation=Volatile.Read(ref sessions);
                var session=player;
                if(session==null || selected!=generation || Now>=scanAt) {
                    session=manager.GetSessions().Where(x =>
                        x.SourceAppUserModelId.StartsWith("AppleInc.AppleMusicWin_",StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(x=>x.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        .FirstOrDefault();
                    Select(session);
                    selected=generation;
                    scanAt=Now+5;
                }
                if(session==null || disposed)return null;
                int current=Volatile.Read(ref revision);
                var sample=Timeline(session);
                Track fresh=null;
                if(metadata.NeedsRead(sample,current,Now)) {
                    var meta=await session.TryGetMediaPropertiesAsync();
                    if(disposed || meta==null || string.IsNullOrWhiteSpace(meta.Title))return null;
                    fresh=Track.From(meta.Title,meta.Artist,meta.AlbumTitle);
                    sample=Timeline(session);
                }
                // A notification during an asynchronous read invalidates the pair.
                if(disposed || current!=Volatile.Read(ref revision) ||
                    generation!=Volatile.Read(ref sessions))return null;
                sample.SessionId=sessionId;
                sample.SessionRevision=generation;
                sample.MediaRevision=current;
                sample.ReadAt=Now;
                lastSample=metadata.Apply(sample,fresh,current,sample.ReadAt);
                var pending=issued;
                if(pending!=null && CommandSettled(pending.Sample,sample,pending.Action))issued=null;
                return lastSample;
            }
            catch { Reset();throw; }
            finally {Release();}
        }

        void Release()
        {
            Interlocked.Exchange(ref reading,0);
            if(disposed)Dispose();
        }

        internal static bool AppleSource(string appId) =>
            appId!=null && appId.Length>AppleFamily.Length &&
            appId.StartsWith(AppleFamily,StringComparison.OrdinalIgnoreCase);

        // Changing, stopped and unknown states never acknowledge an attempted resume.
        internal static bool CommandSettled(Track sent,Track sample,BatchAction action=BatchAction.None) =>
            sent!=null && sample!=null && sample.Playing!=sample.Paused &&
            (sample.SessionId!=sent.SessionId || sample.Key!=sent.Key || sample.Playing!=sent.Playing ||
             (action==BatchAction.Previous && PreviousRestarted(sent,sample)));

        static bool Supports(Track t,BatchAction action)
        {
            if(t==null || t.Playing==t.Paused || t.Shuffle || t.Repeat)return false;
            switch(action) {
                case BatchAction.Resume:return t.Paused && t.CanPlay;
                case BatchAction.Next:return t.Playing && t.CanSkip;
                case BatchAction.Previous:return t.Playing && t.CanPrevious;
                case BatchAction.Pause:return t.Playing && t.CanPause;
                default:return false;
            }
        }

        // Both confirmation and dispatch require a fresh sample of the same
        // recording. Unknown duration must never act as a wildcard here.
        static bool SameTransport(Track expected,Track live,BatchAction action)
        {
            if(!Supports(expected,action) || !Supports(live,action) ||
                expected.SessionId<=0 || live.SessionId!=expected.SessionId ||
                expected.SessionRevision!=live.SessionRevision || expected.MediaRevision!=live.MediaRevision ||
                string.IsNullOrWhiteSpace(expected.Title) || expected.Key!=live.Key ||
                !(expected.Duration>0 && live.Duration>0 && live.Duration<double.PositiveInfinity &&
                    Sources.CacheKey(expected)==Sources.CacheKey(live)))return false;
            double elapsed=live.ReadAt-expected.ReadAt;
            return elapsed>=0 && elapsed<=3 && live.Updated>=expected.Updated &&
                expected.Position>=0 && live.Position>=0 && live.Position<live.Duration-.25;
        }

        // Previous may restart the current recording. Require an updated
        // timeline, a substantial rewind and a sample near the beginning.
        // This only acknowledges the command. The queue decides what to do next.
        internal static bool PreviousRestarted(Track sent,Track sample) =>
            SameTransport(sent,sample,BatchAction.Previous) &&
            sample.ReadAt>sent.ReadAt && sample.Updated>sent.Updated &&
            sent.Position>=3 && sent.Duration-sent.Position>Math.Max(3,3*sent.Rate) &&
            sample.Position<=1.5 && sent.Position-sample.Position>=2;

        internal static bool CanSend(Track expected,Track live,BatchAction action)
        {
            if(!SameTransport(expected,live,action))return false;
            // Only an unchanged paused position may resume. A rewind is never
            // valid progress in the pre-dispatch check, even for Previous.
            if(action==BatchAction.Resume)return Math.Abs(live.Position-expected.Position)<=.001;
            double elapsed=live.ReadAt-expected.ReadAt;
            return live.Position>=expected.Position-.1 &&
                live.Position<=expected.Position+elapsed*Math.Max(1,live.Rate)+2;
        }

        // Consume just the latest poll. Do not enqueue commands behind a read or a
        // pending native call. On timeout polling can resume even if WinRT never returns.
        internal async Task<bool> SendBatchCommand(Track expected,BatchAction action,CancellationToken token)
        {
            if(disposed || expected==null || Interlocked.CompareExchange(ref reading,1,0)!=0)return false;
            try {
                if(!ReferenceEquals(expected,lastSample))return false;
                lastSample=null;
                var session=player;
                var source=manager;
                if(disposed || token.IsCancellationRequested || session==null || source==null ||
                    issued!=null || command?.IsCompleted==false || !CanSend(expected,expected,action))return false;
                double until=Now+CommandTimeoutMs/1000.0;
                bool Current() => !disposed && !token.IsCancellationRequested && Now<until &&
                    ReferenceEquals(session,player) && ReferenceEquals(source,manager) &&
                    sessionId==expected.SessionId && selected==expected.SessionRevision &&
                    Volatile.Read(ref sessions)==expected.SessionRevision &&
                    Volatile.Read(ref revision)==expected.MediaRevision;
                if(!Current())return false;
                command=Task.Run(async ()=>{
                    try {
                        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
                        budget.CancelAfter(CommandTimeoutMs);
                        if(!Current() || !AppleSource(session.SourceAppUserModelId) ||
                            !source.GetSessions().Any(s=>ReferenceEquals(s,session)) || !Current())return false;
                        // Bypass the five-second display cache, including for a final pause.
                        var meta=await session.TryGetMediaPropertiesAsync().AsTask(budget.Token).ConfigureAwait(false);
                        if(!Current() || meta==null || string.IsNullOrWhiteSpace(meta.Title))return false;
                        var identity=Track.From(meta.Title,meta.Artist,meta.AlbumTitle);
                        var live=Timeline(session);
                        live.Title=identity.Title;
                        live.Artist=identity.Artist;
                        live.Album=identity.Album;
                        live.SessionId=sessionId;
                        live.SessionRevision=Volatile.Read(ref sessions);
                        live.MediaRevision=Volatile.Read(ref revision);
                        live.ReadAt=Now;
                        if(!CanSend(expected,live,action) || budget.IsCancellationRequested || !Current())return false;
                        // A timed-out dispatch has an unknown outcome. Wait for a
                        // confirmed status or recording change before allowing another.
                        issued=new PendingCommand(expected,action);
                        var operation=action switch {
                            BatchAction.Resume=>session.TryPlayAsync(),
                            BatchAction.Pause=>session.TryPauseAsync(),
                            BatchAction.Next=>session.TrySkipNextAsync(),
                            BatchAction.Previous=>session.TrySkipPreviousAsync(),
                            _=>throw new InvalidOperationException()
                        };
                        return await operation.AsTask(budget.Token).ConfigureAwait(false) &&
                            !budget.IsCancellationRequested;
                    }
                    catch {return false;}
                });
                var done=await Task.WhenAny(command,Task.Delay(CommandTimeoutMs,token)).ConfigureAwait(false);
                return done==command && !disposed && !token.IsCancellationRequested &&
                    await command.ConfigureAwait(false);
            }
            catch {return false;}
            finally {Release();}
        }

        void Reset()
        {
            Select(null);
            var source=manager;manager=null;
            if(watching && source!=null)try {source.SessionsChanged-=SessionChanged;}catch {}
            watching=false;
        }

        public void Dispose()
        {
            disposed=true;
            if(Interlocked.CompareExchange(ref reading,1,0)==0)Reset();
        }
    }
}

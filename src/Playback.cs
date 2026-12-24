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
        public bool Playing;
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
        bool playing;
        int revision;

        public bool NeedsRead(Track sample,int current,double now) =>
            identity==null || revision!=current || now>=expires || playing!=sample.Playing ||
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
            return sample;
        }
    }

    internal sealed class Playback : IDisposable
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        GlobalSystemMediaTransportControlsSession player;
        PlaybackMetadata metadata=new PlaybackMetadata();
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
            metadata=new PlaybackMetadata();
            if(player!=null)player.MediaPropertiesChanged+=MetadataChanged;
        }

        static Track Timeline(GlobalSystemMediaTransportControlsSession session)
        {
            var info=session.GetPlaybackInfo();
            var time=session.GetTimelineProperties();
            double rate=info.PlaybackRate??1;
            return new Track {
                Position=Math.Max(0,time.Position.TotalSeconds),
                Duration=Math.Max(0,time.EndTime.TotalSeconds),
                Updated=time.LastUpdatedTime,
                Playing=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                Rate=rate>0 && rate<=4 ? rate : 1
            };
        }

        public Task<Track> Read()=>ReadCore(false);
        public Task<Track> ReadFresh()=>ReadCore(true);

        async Task<Track> ReadCore(bool force)
        {
            if(disposed || Interlocked.Exchange(ref reading,1)!=0)return null;
            try {
                if(disposed)return null;
                if(manager==null)manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if(disposed)return null;
                // Short-lived panel checks must not install persistent event handlers.
                if(!force && !watching) {
                    manager.SessionsChanged+=SessionChanged;
                    watching=true;
                }
                int generation=Volatile.Read(ref sessions);
                var session=player;
                if(force || session==null || selected!=generation || Now>=scanAt) {
                    session=manager.GetSessions().Where(x =>
                        x.SourceAppUserModelId.StartsWith("AppleInc.AppleMusicWin_",StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(x=>x.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        .FirstOrDefault();
                    if(!force) {
                        Select(session);
                        selected=generation;
                        scanAt=Now+5;
                    }
                }
                if(session==null || disposed)return null;
                int current=Volatile.Read(ref revision);
                var sample=force ? null : Timeline(session);
                Track fresh=null;
                if(force || metadata.NeedsRead(sample,current,Now)) {
                    var meta=await session.TryGetMediaPropertiesAsync();
                    if(disposed || meta==null || string.IsNullOrWhiteSpace(meta.Title))return null;
                    fresh=Track.From(meta.Title,meta.Artist,meta.AlbumTitle);
                    sample=Timeline(session);
                }
                // A notification during an asynchronous read invalidates the pair.
                if(disposed || current!=Volatile.Read(ref revision) ||
                    generation!=Volatile.Read(ref sessions))return null;
                return (force ? new PlaybackMetadata() : metadata).Apply(sample,fresh,current,Now);
            }
            catch { Reset();throw; }
            finally {
                Interlocked.Exchange(ref reading,0);
                if(disposed)Dispose();
            }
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

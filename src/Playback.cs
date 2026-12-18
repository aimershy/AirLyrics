using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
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

    internal sealed class Playback
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        public async Task<Track> Read()
        {
            try
            {
                if (manager == null)
                    manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var player = manager.GetSessions().Where(x =>
                    x.SourceAppUserModelId.StartsWith("AppleInc.AppleMusicWin_", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x => x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing).FirstOrDefault();
                if (player == null) return null;
                var meta = await player.TryGetMediaPropertiesAsync();
                if (meta == null || string.IsNullOrWhiteSpace(meta.Title)) return null;
                var info = player.GetPlaybackInfo();
                var time = player.GetTimelineProperties();
                var track = Track.From(meta.Title, meta.Artist, meta.AlbumTitle);
                track.Position = Math.Max(0, time.Position.TotalSeconds);
                track.Duration = Math.Max(0, time.EndTime.TotalSeconds);
                track.Updated = time.LastUpdatedTime;
                track.Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                double rate = info.PlaybackRate ?? 1;
                if (rate > 0 && rate <= 4) track.Rate = rate;
                return track;
            }
            catch { manager = null; throw; }
        }
    }

    // The player sends whole seconds roughly every 1.02 s. A pair of readings
    // can advance by 0 or 2 even during uninterrupted playback. Stay on a
    // monotonic clock inside this quantization band instead of chasing each tick.
    internal sealed class PlayClock
    {
        readonly Func<double> now;
        readonly Func<DateTimeOffset> utcNow;
        double anchor, at, rate, length, correction;
        int suspect;
        Track last;
        public PlayClock(Func<double> timer=null, Func<DateTimeOffset> utc=null)
        {
            now=timer ?? (()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency);
            utcNow=utc ?? (()=>DateTimeOffset.UtcNow);
        }
        // A confirmed small discrepancy (e.g. several zero reports at startup)
        // is taken up at no more than 35% of playback rate. Never rewind a word
        // on screen to account for buffering. Explicit seeks still jump immediately.
        double Position(double instant) {
            double elapsed=Math.Max(0,instant-at)*rate;
            return Math.Max(0,anchor+elapsed+
                Math.Sign(correction)*Math.Max(0,Math.Abs(correction)-elapsed*.35));
        }
        public double Seconds {
            get {
                double p=Position(now());
                return length>0 ? Math.Min(p,length) : p;
            }
        }
        public void Sync(Track t)
        {
            bool same=last!=null && t.Key==last.Key && Math.Abs(t.Duration-last.Duration)<=1.5;
            bool running=same && t.Playing && last.Playing && t.Rate==last.Rate;
            if(running && t.Updated<last.Updated)return;
            if(same && t.Position==last.Position && t.Updated==last.Updated &&
                t.Playing==last.Playing && t.Rate==last.Rate && t.Duration==last.Duration)return;
            double instant=now();
            double age=(utcNow()-t.Updated).TotalSeconds;
            // Some resume notifications still carry the pre-pause timestamp.
            if(age<0 || age>Math.Max(30,t.Duration) ||
               (same && !last.Playing && t.Updated<=last.Updated))age=0;
            double sample=t.Position+(t.Playing?age*t.Rate:0);
            length=t.Duration;
            double smooth=0;
            if(running && t.Position>=last.Position) {
                double predicted=anchor+rate*(instant-at);
                double error=sample-predicted;
                bool whole=t.Position==Math.Truncate(t.Position) && last.Position==Math.Truncate(last.Position);
                double tolerance=whole ? 1.12 : .08;
                if(Math.Abs(error)<=tolerance) {
                    suspect=0;
                    last=t;
                    return;
                }
                // One late update at startup or during buffering is not a seek.
                // Confirm small discontinuities on a fresh report, never a re-poll.
                if(whole && Math.Abs(error)<2.1) {
                    if(suspect!=Math.Sign(error)) {
                        suspect=Math.Sign(error);
                        last=t;
                        return;
                    }
                    if(error<0)sample+=.5;
                    smooth=Position(instant)-sample;
                }
            }
            suspect=0;
            at=instant;
            anchor=sample;
            correction=smooth;
            rate=t.Playing?t.Rate:0;
            last=t;
        }
    }
}

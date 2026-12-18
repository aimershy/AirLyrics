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

    // Apple Music publishes whole seconds. Smooth rounding, but snap on seek or pause.
    internal sealed class PlayClock
    {
        static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        double anchor, at, rate, length;
        Track last;
        public double Seconds {
            get {
                double p = Math.Max(0, anchor + rate * (Now - at));
                return length > 0 ? Math.Min(p, length) : p;
            }
        }
        public void Sync(Track t)
        {
            bool same = last != null && t.Key == last.Key;
            if(same && t.Position == last.Position && t.Updated == last.Updated &&
                t.Playing == last.Playing && t.Rate == last.Rate && t.Duration == last.Duration) return;
            double elapsed = (DateTimeOffset.UtcNow - t.Updated).TotalSeconds;
            if (elapsed < 0 || elapsed > Math.Max(30, t.Duration)) elapsed = 0;
            double sample = t.Position + (t.Playing ? elapsed * t.Rate : 0);
            double old = Seconds;
            if(same && t.Playing && last.Playing && Math.Abs(old - sample) < 0.7)
                sample = old * 0.77 + sample * 0.23;
            at = Now; anchor = sample; rate = t.Playing ? t.Rate : 0;
            last = t; length = t.Duration;
        }
    }
}

using System;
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

}

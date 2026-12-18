using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    // https://amll.dev/reference/http-api/lrclib
    internal static class Online
    {
        private const int ResponseLimit = 512 * 1024;
        private static readonly HttpClient Client = CreateClient();
        private static readonly Regex Guest = new Regex(
            @"(?:\s*[\[(]\s*(?:feat(?:uring)?|ft)\.?\s+[^\[\]()]+[\])]|\s+(?:feat(?:uring)?|ft)\.?\s+[^\[\]()]+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Separator = new Regex(
            @"[,、;]|\s+[/&]\s+|\s+(?:feat(?:uring)?|ft)\.?\s+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex TimedLine = new Regex(
            @"(?m)^[ \t\uFEFF]*\[\d{1,3}:[0-5]\d(?:[.:]\d{1,3})?\][ \t]*\S");

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                SslProtocols = SslProtocols.Tls12,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler) { MaxResponseContentBufferSize = ResponseLimit };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AirLyrics/1.0 (Windows)");
            return client;
        }

        public static async Task<string> FindAsync(string title, string artist, string album,
            double seconds, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) ||
                title.Length > 512 || artist.Length > 512) return null;

            string track = WithoutGuest(title);
            string performer = Separator.Split(artist.Normalize(NormalizationForm.FormKC), 2)[0].Trim();
            if (track.Length == 0 || performer.Length == 0) return null;
            // Send only the title and main credit. Album and duration stay on this PC.
            string url = "https://api.amll.dev/v1/lrclib/search?pageSize=8&track_name=" +
                Uri.EscapeDataString(track) + "&artist_name=" + Uri.EscapeDataString(performer);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(6));
            try
            {
                using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead,
                    deadline.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                string result = SelectBest(Encoding.UTF8.GetString(bytes), title, artist, album, seconds);
                deadline.Token.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception ex) when (deadline.IsCancellationRequested)
            {
                cancellation.ThrowIfCancellationRequested();
                throw new TimeoutException("AMLL 歌词查询超时", ex);
            }
        }

        private sealed class Song
        {
            public string trackName { get; set; }
            public string artistName { get; set; }
            public string albumName { get; set; }
            public string syncedLyrics { get; set; }
            public double duration { get; set; }
        }

        internal static string SelectBest(string json, string title, string artist, string album, double seconds)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = ResponseLimit, RecursionLimit = 8 };
            var songs = serializer.Deserialize<Song[]>(json);
            if (songs == null) throw new InvalidDataException("AMLL 返回格式无效");
            string track = Key(WithoutGuest(title)), credit = Key(artist), release = Key(album);
            if (track.Length == 0 || credit.Length == 0) return null;
            string[] artists = Separator.Split(artist.Normalize(NormalizationForm.FormKC)).Select(Key).ToArray();
            double bestScore = double.NegativeInfinity;
            string best = null;
            foreach (var song in songs.Take(8))
            {
                if (song == null || song.trackName?.Length > 1024 || song.artistName?.Length > 1024 ||
                    song.albumName?.Length > 1024 || string.IsNullOrEmpty(song.syncedLyrics) ||
                    song.syncedLyrics.Length > 128 * 1024 || !TimedLine.IsMatch(song.syncedLyrics)) continue;
                // Keep version markers such as Live, 现场, Remix and 伴奏 in the match key.
                if (Key(WithoutGuest(song.trackName)) != track) continue;
                string singer = Key(song.artistName);
                if (singer.Length == 0 || (singer != credit && !artists.Contains(singer))) continue;
                // AMLL reports the end of the last lyric, not the length of the recording.
                double gap = seconds > 0 && song.duration > 0 ? seconds - song.duration : 0;
                if (gap < -3 || gap > Math.Max(60, seconds * 0.35)) continue;
                double score = (release.Length > 0 && Key(song.albumName) == release ? 40 : 0)
                    + (singer == credit || singer == artists[0] ? 20 : 0)
                    + (Key(song.trackName) == Key(title) ? 10 : 0) - Math.Abs(gap);
                if (score <= bestScore) continue;
                bestScore = score;
                best = song.syncedLyrics;
            }
            return best;
        }

        private static string WithoutGuest(string value) =>
            Guest.Replace((value ?? "").Normalize(NormalizationForm.FormKC).Trim(), "").Trim();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int LCMapStringEx(string locale, uint flags, string source, int length,
            StringBuilder destination, int capacity, IntPtr version, IntPtr reserved, IntPtr handle);

        internal static string Key(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            value = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            const uint SimplifiedChinese = 0x02000000;
            var output = new StringBuilder(value.Length * 2 + 1);
            if (LCMapStringEx("zh-CN", SimplifiedChinese, value, -1,
                output, output.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0)
                value = output.ToString();
            return Regex.Replace(value, @"[\s\p{P}\p{Cf}]+", "");
        }
    }
}

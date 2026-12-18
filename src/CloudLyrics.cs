using System;
using System.Collections.Generic;
using System.Globalization;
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
    internal static class CloudLyrics
    {
        private const int MaxBytes = 512 * 1024;
        private const int MaxLyrics = 128 * 1024;
        private static readonly HttpClient Client = CreateClient();
        private static readonly Regex EastAsian = new Regex(@"[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af]");
        private static readonly Regex Variant = new Regex(
            @"\b(live|remix|instrumental|karaoke|acoustic|cover|demo|dj)\b|演唱会|现场|翻唱|伴奏|纯音乐",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Timed = new Regex(
            @"^\s*\[([0-9]{1,4}):([0-5]?[0-9])(?:[.:,]([0-9]{1,3}))?\]\s*(?=\S)");
        private static readonly Regex YLine = new Regex(@"^\[([0-9]{1,9}),([0-9]{1,9})\]");
        private static readonly Regex YWord = new Regex(@"\(([0-9]{1,9}),([0-9]{1,9}),[0-9]+\)");
        private static readonly Regex CreditLine = new Regex(
            @"^(?:作词|作曲|填词|编曲|词曲|词[/&、]曲|演唱|主唱|原唱|词|曲|唱|制作人?|监制|混音|发行|录音|和声|吉他|lyrics|composer|arranger|vocal)[:：]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                SslProtocols = SslProtocols.Tls12,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler) { MaxResponseContentBufferSize = MaxBytes };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AirLyrics/1.0 (Windows)");
            return client;
        }

        public static Task<string> FindAsync(string title, string artist, string album,
            double seconds, CancellationToken cancellation) =>
            LookupAsync(title, artist, album, seconds, false, cancellation);

        public static Task<string> FindWordsAsync(string title, string artist, string album,
            double seconds, CancellationToken cancellation) =>
            LookupAsync(title, artist, album, seconds, true, cancellation);

        private static async Task<string> LookupAsync(string title, string artist, string album,
            double seconds, bool wordsOnly, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) ||
                title.Length > 512 || artist.Length > 512) return null;

            // Search Chinese titles alone when Apple's artist credit may be romanized.
            // Album and duration are used only to compare the results on this computer.
            string query = Simplify(title);
            if (!EastAsian.IsMatch(query) && !EastAsian.IsMatch(artist))
                query += " " + Simplify(artist);
            string search = "https://music.163.com/api/search/get?s=" + Uri.EscapeDataString(query) +
                "&type=1&limit=20&offset=0";
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            string fallback = null;
            try
            {
                var json = await GetAsync(search, deadline.Token).ConfigureAwait(false);
                var ids = SelectTracks(json, title, artist, album, seconds);
                deadline.Token.ThrowIfCancellationRequested();
                foreach (long id in ids)
                {
                    if (id != ids[0]) await Task.Delay(250, deadline.Token).ConfigureAwait(false);
                    string url = "https://music.163.com/api/song/lyric/v1?id=" + id.ToString(Inv) +
                        "&lv=-1&kv=-1&tv=-1&yv=-1&rv=-1";
                    var reply = Parse(await GetAsync(url, deadline.Token).ConfigureAwait(false));
                    string lrc = ConvertLyrics(reply, title, out bool hasWords);
                    deadline.Token.ThrowIfCancellationRequested();
                    if (hasWords) return lrc;
                    if (lrc == null) continue;
                    // Same recording may have only line timing on the first compilation.
                    fallback ??= lrc;
                }
                return wordsOnly ? null : fallback;
            }
            catch (Exception e) when (!wordsOnly && fallback != null && !cancellation.IsCancellationRequested &&
                (e is HttpRequestException || e is OperationCanceledException || e is InvalidDataException))
            {
                return fallback;
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new TimeoutException("网易云歌词查询超时");
            }
        }

        private static async Task<string> GetAsync(string url, CancellationToken token)
        {
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead,
                token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return Encoding.UTF8.GetString(bytes);
        }

        private sealed class Credit
        {
            public string name { get; set; }
            public string[] alias { get; set; }
        }

        private sealed class Song
        {
            public long id { get; set; }
            public int duration { get; set; }
            public string name { get; set; }
            public Credit[] artists { get; set; }
            public Credit album { get; set; }
        }

        private sealed class SearchResult { public Song[] songs { get; set; } }
        private sealed class Block { public string lyric { get; set; } }
        private sealed class Reply
        {
            public int code { get; set; }
            public SearchResult result { get; set; }
            public Block lrc { get; set; }
            public Block yrc { get; set; }
            public Block ytlrc { get; set; }
            public Block tlyric { get; set; }
            public bool nolyric { get; set; }
            public bool uncollected { get; set; }
        }

        private static Reply Parse(string json)
        {
            var parser = new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 16 };
            Reply reply = parser.Deserialize<Reply>(json);
            if (reply == null || reply.code == 0) throw new InvalidDataException("网易云返回格式无效");
            // No login, retry, redirect or alternate endpoint on a service error.
            if (reply.code != 200) throw new HttpRequestException("网易云返回状态码 " + reply.code);
            return reply;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int LCMapStringEx(string locale, uint flags, string source, int length,
            StringBuilder destination, int capacity, IntPtr version, IntPtr reserved, IntPtr handle);

        internal static string Simplify(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            value = value.Normalize(NormalizationForm.FormKC).Trim();
            const uint SimplifiedChinese = 0x02000000;
            var output = new StringBuilder(value.Length * 2 + 1);
            // Include the terminating NUL so StringBuilder never reads beyond the mapped text.
            return LCMapStringEx("zh-CN", SimplifiedChinese, value, -1, output,
                output.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0 ? output.ToString() : value;
        }

        private static string Key(string value) =>
            Regex.Replace(Simplify(value).ToLowerInvariant(), @"[\s\p{P}\p{Cf}&]+", "");

        private static bool DifferentScripts(string a, string b) =>
            EastAsian.IsMatch(a) && Regex.IsMatch(b, @"^[a-z0-9]+$") && Regex.IsMatch(b, "[a-z]") ||
            EastAsian.IsMatch(b) && Regex.IsMatch(a, @"^[a-z0-9]+$") && Regex.IsMatch(a, "[a-z]");

        internal static long SelectTrack(string json, string title, string artist, string album, double seconds) =>
            SelectTracks(json, title, artist, album, seconds).FirstOrDefault();

        internal static long[] SelectTracks(string json, string title, string artist, string album, double seconds)
        {
            var songs = Parse(json).result?.songs;
            string track = Key(title), singer = Key(artist), release = Key(album);
            if (songs == null || track.Length == 0 || singer.Length == 0) return Array.Empty<long>();
            bool hasDuration = seconds > 0 && !double.IsInfinity(seconds);
            bool special = Variant.IsMatch(Simplify(title + " " + album));
            var candidates = new List<(long Id, string Artist, bool Match, bool Album, double Gap, int Ms)>();
            foreach (var song in songs.Take(20))
            {
                if (song == null || song.id <= 0 || Key(song.name) != track ||
                    song.artists == null || song.artists.Length == 0 ||
                    song.artists.Any(a => string.IsNullOrWhiteSpace(a?.name))) continue;
                // A live recording sometimes has the variant marker only in its album name.
                if (Variant.IsMatch(Simplify(song.name + " " + song.album?.name)) != special) continue;
                double gap = hasDuration ? Math.Abs(seconds - song.duration / 1000.0) : 0;
                if (hasDuration && (song.duration <= 0 || gap > 3)) continue;
                string credit = string.Concat(song.artists.Select(a => Key(a.name)));
                bool matched = credit == singer || (song.artists.Length == 1 &&
                    song.artists[0].alias?.Any(a => Key(a) == singer) == true);
                candidates.Add((song.id, credit, matched, release != "" && release == Key(song.album?.name), gap, song.duration));
            }

            var ranked = candidates.Where(c => c.Match).OrderByDescending(c => c.Album).ThenBy(c => c.Gap);
            if (!ranked.Any())
            {
                // A romanized credit is usable only with one possible artist and a close duration.
                if (!hasDuration || candidates.Select(c => c.Artist).Distinct().Count() != 1)
                    return Array.Empty<long>();
                ranked = candidates.Where(c => c.Gap <= 1 && DifferentScripts(c.Artist, singer))
                    .OrderBy(c => c.Gap).ThenByDescending(c => c.Album);
            }
            var first = ranked.FirstOrDefault();
            return ranked.Where(c => c.Artist == first.Artist && c.Ms == first.Ms)
                .Select(c => c.Id).Distinct().Take(hasDuration ? 3 : 1).ToArray();
        }

        private static int Stamp(Match m) =>
            (int.Parse(m.Groups[1].Value, Inv) * 60 + int.Parse(m.Groups[2].Value, Inv)) * 1000 +
            int.Parse(m.Groups[3].Value.PadRight(3, '0'), Inv);

        private static string Clock(int ms) =>
            string.Format(Inv, "{0:00}:{1:00}.{2:000}", ms / 60000, ms / 1000 % 60, ms % 1000);

        private static bool IsCredit(string text, int time, string title)
        {
            if (time == 0 && !string.IsNullOrWhiteSpace(title) && Key(text) == Key(title)) return true;
            return CreditLine.IsMatch(Regex.Replace(Simplify(text), @"\s+", ""));
        }

        // A YRC time is absolute, including the first word of every subsequent line.
        // Adjacent closing/opening tags preserve rests without stretching the prior syllable.
        private static string Enhanced(string raw, string title)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxLyrics) return null;
            var lines = new List<(int Start, int End, string Lrc)>();
            bool hasWords = false;
            foreach (string row in raw.TrimStart('\uFEFF').Split('\r', '\n'))
            {
                var header = YLine.Match(row);
                if (!header.Success) continue; // v1 credit metadata is one JSON object per line.
                int start = int.Parse(header.Groups[1].Value, Inv);
                int end = start + int.Parse(header.Groups[2].Value, Inv);
                if (end >= 600000000 || row.Length > 16384) return null;
                var text = new StringBuilder();
                var output = new StringBuilder("[" + Clock(start) + "]");
                int lastEnd = -1, firstWord = -1, lastWord = -1;
                var word = YWord.Match(row, header.Length);
                if (!word.Success || word.Index != header.Length) continue;
                while (word.Success)
                {
                    var next = word.NextMatch();
                    int from = word.Index + word.Length;
                    string chunk = row.Substring(from, (next.Success ? next.Index : row.Length) - from);
                    int onset = int.Parse(word.Groups[1].Value, Inv);
                    int duration = int.Parse(word.Groups[2].Value, Inv);
                    int until = next.Success ? int.Parse(next.Groups[1].Value, Inv) : end;
                    if (onset < start || onset >= 600000000 || (next.Success && until < onset)) return null;
                    if (duration > 0) until = next.Success ? Math.Min(until, onset + duration) : onset + duration;
                    if (until >= 600000000) return null;
                    if (!string.IsNullOrWhiteSpace(chunk))
                    {
                        if (firstWord < 0) firstWord = onset;
                        lastWord = onset;
                    }
                    if (onset != lastEnd) output.Append('<').Append(Clock(onset)).Append('>');
                    output.Append(chunk);
                    text.Append(chunk);
                    lastEnd = Math.Max(onset + 1, until);
                    output.Append('<').Append(Clock(lastEnd)).Append('>');
                    word = next;
                }
                if (firstWord < 0 || IsCredit(text.ToString(), start, title)) continue;
                if (output.Length > 16384) return null;
                hasWords |= lastWord > firstWord;
                lines.Add((start, lastEnd, output.ToString()));
            }
            if (!hasWords) return null; // A single whole-line tag is not karaoke timing.
            var result = new StringBuilder();
            lines = lines.OrderBy(l => l.Start).ToList();
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                result.Append(line.Lrc).Append('\n');
                // A blank LRC cue clears the caption for an interlude and after the final word.
                if (i + 1 == lines.Count || lines[i + 1].Start - line.End >= 3000)
                    result.Append('[').Append(Clock(line.End)).Append("]\n");
            }
            return result.ToString().TrimEnd();
        }

        internal static string ExtractLyrics(string json, bool wordsOnly = false, string title = "")
        {
            string lrc = ConvertLyrics(Parse(json), title, out bool words);
            return wordsOnly && !words ? null : lrc;
        }

        private static string ConvertLyrics(Reply reply, string title, out bool words)
        {
            words = false;
            if (reply.nolyric || reply.uncollected) return null;
            string original = Enhanced(reply.yrc?.lyric, title);
            words = original != null;
            if (!words)
            {
                original = reply.lrc?.lyric?.TrimStart('\uFEFF');
                if (string.IsNullOrWhiteSpace(original) || original.Length > MaxLyrics) return null;
            }
            var times = new HashSet<int>();
            var combined = new StringBuilder();
            foreach (string row in original.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (row.TrimStart().StartsWith("{", StringComparison.Ordinal)) continue;
                Match m = Timed.Match(row);
                if (m.Success)
                {
                    int ms = Stamp(m);
                    if (!words && IsCredit(row.Substring(m.Length), ms, title)) continue;
                    times.Add(ms);
                }
                if (combined.Length > 0) combined.Append('\n');
                combined.Append(row);
            }
            if (times.Count == 0) return null;

            // The LRC reader treats a second line with the same timestamp as a translation.
            foreach (string translation in new[] { words ? reply.ytlrc?.lyric : null, reply.tlyric?.lyric })
            {
                if (string.IsNullOrWhiteSpace(translation) || translation.Length > MaxLyrics) continue;
                foreach (string row in translation.TrimStart('\uFEFF').Split('\r', '\n'))
                {
                    Match m = Timed.Match(row);
                    if (m.Success && times.Remove(Stamp(m))) combined.Append('\n').Append(row);
                }
            }
            return combined.ToString();
        }
    }
}

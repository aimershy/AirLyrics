using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal sealed class Preferences
    {
        public string Locale = "zh-CN";
        public int Size = 34, Theme = 0;
        public double Spacing = 2;
        public bool LockOnStart = false, Second = true, OnlineEnabled = true, Panel = false, Highlight = true, Translation = true;
        public double? Left, Top;
        public Dictionary<string, double> Adjustments = new Dictionary<string, double>();
        public Dictionary<string, string> LocalFiles = new Dictionary<string, string>();
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirLyrics");
        static readonly string FileName = Path.Combine(Folder, "settings.json");
        public static string Hash(string key)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-", "").Substring(0, 32);
        }
        public static Preferences Load()
        {
            try {
                var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FileName));
                if(p.Adjustments == null || p.LocalFiles == null) return new Preferences();
                p.Size = Math.Min(60, Math.Max(18, p.Size));
                p.Spacing = double.IsNaN(p.Spacing) ? 2 : Math.Max(0, Math.Min(8, Math.Round(p.Spacing*2)/2));
                if (p.Theme < 0 || p.Theme >= Palette.Count) p.Theme = 0;
                if (Array.IndexOf(Language.Codes,p.Locale)<0) p.Locale="zh-CN";
                return p;
            } catch { return new Preferences(); }
        }
        public bool Save()
        {
            try {
                Directory.CreateDirectory(Folder);
                var tmp = FileName + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(FileName)) File.Replace(tmp, FileName, null);
                else File.Move(tmp, FileName);
                return true;
            } catch { return false; }
        }
    }

    internal sealed class MatchResult
    {
        public Lyrics Song;
        public string Source;
        public readonly int TimedLines;
        public bool WordSync => TimedLines>0;
        public MatchResult(Lyrics song, string source) {
            Song=song; Source=source;
            TimedLines=song?.Lines.Count(x=>x.Words.Count>0)??0;
        }
        public string Detail => Song == null ? Source : Source + (WordSync ? "  ·  逐字时间" : "  ·  估算扫色");
        public string Label(bool highlight,string locale="zh-CN") {
            string src=Language.Text(Source,locale);
            return Song==null ? src : src+"  ·  "+Language.Text(!highlight ? "高亮已关" : WordSync ? "逐字时间" : "估算扫色",locale);
        }
    }

    internal sealed class Sources
    {
        const string Apple = "Apple Music";
        class Entry {
            public Lyrics Song; public DateTime Written; public string Fingerprint;
        }
        readonly Dictionary<string,Entry> index = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,MatchResult> known = new Dictionary<string,MatchResult>();
        static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Packages\AppleInc.AppleMusicWin_nzyj5cx40ttqa\AC\INetCache");
        readonly object gate = new object();
        static readonly HttpClient client = new HttpClient(new HttpClientHandler {
            UseCookies = false, AllowAutoRedirect = false, SslProtocols = SslProtocols.Tls12,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { MaxResponseContentBufferSize = 1024 * 1024, Timeout = TimeSpan.FromSeconds(4) };

        public static Lyrics LoadFile(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) return null;
            try {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if(ext != ".lrc" && ext != ".ttml") return null;
                if(new FileInfo(file).Length > 4*1024*1024) return null;
                string text;
                try { text = File.ReadAllText(file, new UTF8Encoding(false,true)); }
                catch (DecoderFallbackException) { text = File.ReadAllText(file, Encoding.GetEncoding(936)); }
                return ext == ".lrc" ? Lyrics.ParseLrc(text) : Lyrics.ParseTtml(text);
            } catch { return null; }
        }

        static IEnumerable<FileInfo> Files(string directory)
        {
            var folder = new DirectoryInfo(directory);
            DirectoryInfo[] dirs;
            FileInfo[] files;
            try {
                if(!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield break;
                files = folder.GetFiles("syllable-lyrics*.json").Concat(folder.GetFiles("ttmlLyrics*.json")).ToArray();
                dirs = folder.GetDirectories();
            } catch { yield break; }
            foreach(var item in files)
                if(!item.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield return item;
            foreach(var d in dirs) foreach(var item in Files(d.FullName)) yield return item;
        }

        Entry[] Current(Track t, CancellationToken token)
        {
            lock(gate) {
                token.ThrowIfCancellationRequested();
                // Never read unrelated HTTP cache entries. Bound work for very large libraries.
                var recent = Files(Cache).Where(f => f.Length > 10 && f.Length < 4194304)
                    .OrderByDescending(f=>f.LastWriteTimeUtc).Take(500).ToArray();
                var live = new HashSet<string>(recent.Select(f=>f.FullName), StringComparer.OrdinalIgnoreCase);
                foreach (var key in index.Keys.Where(k=>!live.Contains(k)).ToArray()) index.Remove(key);
                foreach(var file in recent) {
                    token.ThrowIfCancellationRequested();
                    try {
                        if(index.TryGetValue(file.FullName, out var old) && old.Written == file.LastWriteTimeUtc) continue;
                        using var reader = new StreamReader(new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete), Encoding.UTF8);
                        var song = Lyrics.ParseApple(reader.ReadToEnd());
                        if(song == null) continue;
                        index[file.FullName] = new Entry { Song=song, Written=file.LastWriteTimeUtc,
                            Fingerprint=Online.Key(string.Join(" ",song.Lines.Select(l=>l.Text))) };
                    }
                    catch { /* Apple may still be writing. Try again at the next scan. */ }
                }
                return index.Values.Where(e => t.Duration > 0 && Math.Abs(e.Song.Duration-t.Duration) < 1.35)
                    .OrderBy(e=>Math.Abs(e.Song.Duration-t.Duration)).ThenByDescending(e=>e.Written).ToArray();
            }
        }

        static Entry Richest(Entry[] choices,Entry e)
        {
            if(e==null || string.IsNullOrEmpty(e.Song.Id))return e;
            return choices.Where(c=>c.Song.Id==e.Song.Id)
                .OrderByDescending(c=>c.Song.Lines.Count(x=>x.Words.Count>0))
                .ThenByDescending(c=>c.Written).FirstOrDefault()??e;
        }

        static Entry Local(Entry[] choices, Track t)
        {
            if (choices.Length == 0) return null;
            string key = Online.Key(t.Title);
            var estimated = DateTime.UtcNow.AddSeconds(-Math.Min(t.Position,86400));
            var recent = choices.Where(e => Math.Abs((e.Written-estimated).TotalSeconds) < 12 ||
                (DateTime.UtcNow-e.Written).TotalSeconds < 9).ToList();
            if (recent.Count == 1) return Richest(choices,recent[0]);
            if (key.Length >= 3) {
                var candidates = choices.Where(e=>e.Fingerprint.Contains(key)).ToList();
                if(candidates.Count == 1 || (candidates.Count>1 && candidates[0].Song.Id.Length>0 &&
                    candidates.Select(x=>x.Song.Id).Distinct().Count()==1)) return Richest(choices,candidates[0]);
            }
            return null;
        }

        sealed class Response { public Item[] results { get; set; } }
        sealed class Item {
            public long trackId { get; set; }
            public string trackName { get; set; }
            public string artistName { get; set; }
            public string collectionName { get; set; }
            public double trackTimeMillis { get; set; }
        }
        static async Task<Entry> CheckApple(Entry[] choices, Track t, CancellationToken token)
        {
            if(choices.Length == 0 || t.Title.Length > 512) return null;
            bool cn = Regex.IsMatch(t.Title,@"[\u3400-\u9fff]");
            string term = cn ? t.Title : (t.Title + " " + t.Artist);
            string url = "https://itunes.apple.com/search?country=" + (cn ? "hk" : "us") +
                "&entity=song&limit=25&term=" + Uri.EscapeDataString(term);
            using var req = new HttpRequestMessage(HttpMethod.Get,url);
            req.Headers.UserAgent.ParseAdd("AirLyrics/1.0");
            using var data = await client.SendAsync(req,token);
            data.EnsureSuccessStatusCode();
            var json = Encoding.UTF8.GetString(await data.Content.ReadAsByteArrayAsync());
            var records = new JavaScriptSerializer().Deserialize<Response>(json)?.results;
            if (records == null) return null;
            string name = Online.Key(t.Title), singer = Online.Key(t.Artist), album = Online.Key(t.Album);
            var hits = records.Where(x=> Online.Key(x.trackName)==name && Math.Abs(x.trackTimeMillis/1000-t.Duration)<1.6 &&
                ((singer.Length>0 && Online.Key(x.artistName)==singer) || (album.Length>0 && Online.Key(x.collectionName)==album)));
            foreach(var item in hits) {
                var candidate = choices.FirstOrDefault(c=>c.Song.Id==item.trackId.ToString());
                if(candidate != null) return Richest(choices,candidate);
            }
            return null;
        }

        // Check adjacent characters in both transcripts as line splits and punctuation can differ.
        static HashSet<string> Pairs(Lyrics song)
        {
            string s=Online.Key(string.Concat(song.Lines.Select(l=>l.Text))).Replace(" ","");
            var grams=new HashSet<string>();
            for(int i=1;i<s.Length && i<20000;i++)grams.Add(s.Substring(i-1,2));
            return grams;
        }
        internal static MatchResult MergeWords(MatchResult original,Lyrics timed)
        {
            if(original?.Song==null || timed==null || !timed.Lines.Any(l=>l.Words.Count>0))return original;
            var a=Pairs(original.Song);
            var b=Pairs(timed);
            int shorter=Math.Min(a.Count,b.Count);
            a.IntersectWith(b);
            if(shorter<3 || a.Count<shorter*.62)return original;
            if(timed.Lines.Count(l=>l.Words.Count>0)<original.TimedLines)return original;
            var translations=original.Song.Lines.Where(l=>l.Translation.Length>0)
                .GroupBy(l=>Online.Key(l.Text)).ToDictionary(g=>g.Key,g=>g.First().Translation);
            if(translations.Count>0)foreach(var l in timed.Lines)
                if(l.Translation=="" && translations.TryGetValue(Online.Key(l.Text),out var translated))l.Translation=translated;
            return new MatchResult(timed,"网易云音乐");
        }

        public async Task<MatchResult> AddWords(Track track,MatchResult current,bool refresh,CancellationToken token)
        {
            if(current?.Song==null || current.WordSync || current.Source=="本地文件" || current.Source=="网易云音乐")
                return current;
            lock(gate) {
                if(!refresh && known.TryGetValue(track.Key,out var cached) && cached.WordSync)
                    return cached;
            }
            try {
                var extra=await CloudLyrics.FindWordsAsync(track.Title,track.Artist,track.Album,track.Duration,token);
                token.ThrowIfCancellationRequested();
                var better=MergeWords(current,Lyrics.ParseLrc(extra));
                if(better!=current) lock(gate) {
                    if(known.Count>=60)known.Clear();
                    known[track.Key]=better;
                }
                return better;
            }
            catch { token.ThrowIfCancellationRequested();return current; }
        }

        public MatchResult Recheck(Track t,CancellationToken token)
        {
            var found=Local(Current(t,token),t);
            return found==null? null : new MatchResult(found.Song,Apple);
        }
        public async Task<MatchResult> Resolve(Track t, string manual, bool network, bool refresh, CancellationToken token)
        {
            var imported=LoadFile(manual);
            if(imported!=null) return new MatchResult(imported,"本地文件");
            var choices=Current(t,token);
            var best=Local(choices,t);
            if(best!=null) return new MatchResult(best.Song,Apple);
            if (!refresh) lock(gate) if(known.TryGetValue(t.Key, out var saved) && (network || saved.Source==Apple)) return saved;
            token.ThrowIfCancellationRequested();
            if(!network) return new MatchResult(null, "请在 Apple Music 打开歌词，或右键导入 LRC");
            var errors = 0;
            try { best = await CheckApple(choices,t,token); }
            catch { token.ThrowIfCancellationRequested(); }
            MatchResult result = best == null ? null : new MatchResult(best.Song, Apple);
            if(result == null) {
                // Alternate lyric providers run only after the player's own cache misses.
                bool chinese=Regex.IsMatch(t.Title,@"[\u3400-\u9fff]");
                foreach(bool cloud in new[] { chinese,!chinese }) {
                    token.ThrowIfCancellationRequested();
                    try {
                        string lrc = cloud
                            ? await CloudLyrics.FindAsync(t.Title,t.Artist,t.Album,t.Duration,token)
                            : await Online.FindAsync(t.Title,t.Artist,t.Album,t.Duration,token);
                        var song=Lyrics.ParseLrc(lrc);
                        if(song !=null) { result=new MatchResult(song,cloud ? "网易云音乐" : "AMLL"); break; }
                    }
                    catch { token.ThrowIfCancellationRequested(); errors++; }
                }
            }
            if(result == null) return new MatchResult(null,errors==2 ? "联网失败，右键重试或导入 LRC" : "暂无同步歌词，可打开苹果音乐歌词或右键导入 LRC");
            token.ThrowIfCancellationRequested();
            lock(gate) {
                if(known.Count>=60) known.Clear();
                known[t.Key]=result;
            }
            return result;
        }
    }
}
